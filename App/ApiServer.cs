using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace WPiperSpeak;

/// <summary>Speaks for other programs over HTTP. docs/API.md describes it for them.</summary>
/// <param name="log">Told about each request, from any thread.</param>
internal sealed class ApiServer(Settings settings, Speaker speaker, Func<byte[], CancellationToken, Task> play, Action<string> log) : IAsyncDisposable
{
    private const int MostText = 1_000_000;

    private sealed class Refusal(int status, string message) : Exception(message)
    {
        public int Status => status;
    }

    private readonly SemaphoreSlim _turn = new(1); // Speaker does one thing at a time; this waits without holding a thread.
    private CancellationTokenSource _sound = new();
    private WebApplication? _app;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = MostText;
            if (settings.ApiNetwork) kestrel.ListenAnyIP(settings.ApiPort);
            else kestrel.ListenLocalhost(settings.ApiPort);
        });
        var app = builder.Build();
        app.Run(HandleAsync);
        try { await app.StartAsync(); }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
        _app = app;
    }

    public void StopSound() => Interlocked.Exchange(ref _sound, new()).Cancel();

    public async ValueTask DisposeAsync()
    {
        StopSound();
        if (_app is null) return;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2)); // Then cuts off whoever is still connected.
        await _app.StopAsync(limit.Token);
        await _app.DisposeAsync();
    }

    private async Task HandleAsync(HttpContext context)
    {
        var from = context.Connection.RemoteIpAddress is { } address
            ? IPAddress.IsLoopback(address) ? "this computer" : (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString() : "?";
        try
        {
            var path = context.Request.Path.Value?.Trim('/');
            var route = settings.Incoming.FirstOrDefault(r => Settings.SameName(r.Name, path));
            var list = route is null && settings.VoiceLists.Any(name => Settings.SameName(name, path));
            if (route is null && !list) throw new Refusal(404, "There is nothing at this address.");
            Check(context.Request);
            if (route is null)
            {
                if (!HttpMethods.IsGet(context.Request.Method)) throw new Refusal(405, "Use GET.");
                await ReplyAsync(context, 200, ListVoices());
                log($"Listed the voices for {from}");
                return;
            }
            var (text, voice) = await ReadAsync(context.Request);
            if (string.IsNullOrWhiteSpace(text)) throw new Refusal(400, "Send the text to say.");
            var model = FindModel(route.Voice, voice);
            var mode = route.Mode;
            var name = MainWindow.SuggestName(text);
            if (mode == ApiMode.Stream) await StreamAsync(context, model, text);
            else
            {
                byte[] wav;
                await _turn.WaitAsync(context.RequestAborted);
                try { wav = await Task.Run(() => speaker.Speak(model, text, context.RequestAborted)); }
                finally { _turn.Release(); }
                if (mode == ApiMode.File)
                {
                    context.Response.ContentType = "audio/wav";
                    context.Response.ContentLength = wav.Length;
                    await context.Response.Body.WriteAsync(wav, context.RequestAborted);
                }
                else await UseHereAsync(context, route, name, wav);
            }
            log($"{Done(mode)} “{name}” for {from}");
        }
        catch (Refusal ex)
        {
            log($"Refused {from}: {ex.Message}");
            await ReplyAsync(context, ex.Status, new() { ["error"] = ex.Message });
        }
        catch (BadHttpRequestException ex)
        {
            log($"Refused {from}: {ex.Message}");
            await ReplyAsync(context, ex.StatusCode, new() { ["error"] = ex.Message });
        }
        catch (NothingToSayException ex)
        {
            log($"Refused {from}: {ex.Message}");
            await ReplyAsync(context, 400, new() { ["error"] = ex.Message });
        }
        catch (OperationCanceledException) { log($"{from} hung up before the end"); }
        catch (Exception ex)
        {
            log($"Failed for {from}: {Program.Explain(ex)}");
            // The details can name folders on this computer, so they stay in the window.
            if (context.Response.HasStarted) context.Abort();
            else await ReplyAsync(context, 500, new() { ["error"] = "The speech failed. The API page in wpiper-speak says why." });
        }
    }

    private static string Done(ApiMode mode) => mode switch
    {
        ApiMode.Stream => "Streamed",
        ApiMode.Play => "Playing",
        ApiMode.Save => "Saved",
        ApiMode.Send => "Sent on",
        ApiMode.PlayAndSave => "Saved and playing",
        _ => "Sent",
    };

    private void Check(HttpRequest request)
    {
        if (settings.ApiNeedsKey)
        {
            var sent = request.Headers.Authorization.ToString() is var header && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
                ? header[7..].Trim() : request.Headers["X-Api-Key"].ToString();
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(settings.ApiKey))) throw new Refusal(401, "Send the right key.");
        }
        else
        {
            // Otherwise any web page open in a browser here could make this computer talk or fill its disk.
            var origin = request.Headers.Origin.ToString();
            var otherSite = origin.Length > 0 && !(Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.IsLoopback);
            if (otherSite || request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site") throw new Refusal(403, "Web pages need a key.");
        }
        // A web page can also give its own name this computer's address.
        if (!settings.ApiNetwork && request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]")) throw new Refusal(403, "Use localhost in the address.");
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsPost(request.Method)) throw new Refusal(405, "Use GET or POST.");
    }

    private static async Task<(string? Text, string? Voice)> ReadAsync(HttpRequest request)
    {
        string? text = request.Query["text"], voice = request.Query["voice"];
        if (HttpMethods.IsGet(request.Method)) return (text, voice);
        if (request.HasFormContentType)
        {
            try
            {
                var form = await request.ReadFormAsync();
                return ((string?)form["text"] ?? text, (string?)form["voice"] ?? voice);
            }
            catch (InvalidDataException) { throw new Refusal(400, "The form could not be read."); }
        }
        if (request.ContentType?.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) == true) throw new Refusal(415, "Send text, not audio.");
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(request.HttpContext.RequestAborted);
        if (request.ContentType?.Contains("json", StringComparison.OrdinalIgnoreCase) != true) return (body.Length > 0 ? body : text, voice);
        try
        {
            using var json = JsonDocument.Parse(body);
            string? Get(string name) => json.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            return (Get("text") ?? Get("input") ?? text, Get("voice") ?? voice); // OpenAI's name for the text is input.
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { throw new Refusal(400, "The JSON could not be read. Send {\"text\": \"Hello\"}."); }
    }

    /// <summary>Has the names that wpiper's /voices, /profiles and /v1/audio/voices use, so programs made for any of them work.</summary>
    private JsonObject ListVoices()
    {
        var names = settings.Voices();
        JsonArray List() => new([.. names.Select(name => (JsonNode)name)]);
        var usual = settings.PickVoice(names);
        return new()
        {
            ["voices"] = List(),
            ["available_profiles"] = List(),
            ["default"] = usual,
            ["default_profile"] = usual,
            ["supported_response_formats"] = new JsonArray("wav"),
        };
    }

    /// <param name="always">The route's own voice. If it has one, what the caller asked for does not matter.</param>
    private string FindModel(string? always, string? voice)
    {
        var names = settings.Voices();
        if (always is not null)
        {
            if (!names.Contains(always)) throw new Refusal(500, $"This route's voice, {always}, is missing.");
            voice = always;
        }
        // Only ever a name from the list, so a request cannot reach other files.
        var name = string.IsNullOrEmpty(voice) ? settings.PickVoice(names) : names.Find(n => n.Equals(voice, StringComparison.OrdinalIgnoreCase));
        if (name is null) throw new Refusal(400, names.Count == 0 ? "wpiper-speak has no voices yet." : $"There is no such voice. There is: {string.Join(", ", names)}.");
        return Path.Combine(settings.VoiceFolder!, name + ".onnx");
    }

    private async Task StreamAsync(HttpContext context, string model, string text)
    {
        var ct = context.RequestAborted;
        // Making speech never waits for a slow listener, and others get their turn as soon as it is made.
        var parts = Channel.CreateUnbounded<byte[]>();
        await _turn.WaitAsync(ct);
        _ = Task.Run(() =>
        {
            Exception? problem = null;
            try { speaker.Stream(model, text, part => parts.Writer.TryWrite(part), ct); }
            catch (Exception ex) { problem = ex; }
            _turn.Release();
            parts.Writer.Complete(problem);
        });
        await foreach (var part in parts.Reader.ReadAllAsync(ct))
        {
            if (!context.Response.HasStarted) context.Response.ContentType = "audio/wav"; // Not before: there may be an error to send instead.
            await context.Response.Body.WriteAsync(part, ct);
            await context.Response.Body.FlushAsync(ct);
        }
    }

    private async Task UseHereAsync(HttpContext context, IncomingRoute route, string name, byte[] wav)
    {
        var mode = route.Mode;
        var reply = new JsonObject { ["seconds"] = Math.Round((wav.Length - 44.0) / BitConverter.ToInt32(wav, 28), 2) };
        if (mode == ApiMode.Send)
        {
            var destination = settings.FindOutgoing(route.SendTo) ?? throw new Refusal(500, "The outgoing route for this is missing.");
            await Sender.SendAsync(destination, name, wav, context.RequestAborted);
            reply["sent"] = destination.Name;
        }
        if (mode is ApiMode.Save or ApiMode.PlayAndSave) reply["saved"] = await SaveAsync(name, wav);
        if (mode is ApiMode.Play or ApiMode.PlayAndSave)
        {
            // Plays after any sound that is already going. The caller does not wait for it.
            var playing = play(wav, _sound.Token);
            if (playing.IsFaulted) await playing;
            _ = playing.ContinueWith(p => log($"Could not play “{name}”: {Program.Explain(p.Exception!.InnerException!)}"), TaskContinuationOptions.OnlyOnFaulted);
            reply["playing"] = true;
        }
        await ReplyAsync(context, 200, reply);
    }

    private async Task<string> SaveAsync(string name, byte[] wav)
    {
        Directory.CreateDirectory(settings.ApiSaveFolder);
        var start = $"{DateTime.Now:yyyy-MM-dd HHmmss} {name}";
        for (var i = 1; ; i++)
        {
            var file = i == 1 ? $"{start}.wav" : $"{start} ({i}).wav";
            var path = Path.Combine(settings.ApiSaveFolder, file);
            try
            {
                await using var stream = new FileStream(path, FileMode.CreateNew);
                await stream.WriteAsync(wav);
                return file;
            }
            catch (IOException) when (File.Exists(path) && i < 1000) { }
        }
    }

    private static async Task ReplyAsync(HttpContext context, int status, JsonObject reply)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(reply.ToJsonString());
    }
}
