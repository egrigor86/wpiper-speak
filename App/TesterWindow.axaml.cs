using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace WPiperSpeak;

/// <summary>Tries an API as another program would. Only talks to it over HTTP, so it also works with wpiper's own server.</summary>
internal sealed partial class TesterWindow : Window
{
    private const int UsualPort = 8035; // wpiper's.

    private sealed record SavedClip(string Path)
    {
        public override string ToString() => System.IO.Path.GetFileName(Path);
    }

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly ObservableCollection<SavedClip> _clips = [];
    private readonly CancellationTokenSource _closing = new();

    internal Func<byte[], CancellationToken, Task> Play = Player.PlayAsync; // Replaced in tests.

    public TesterWindow() : this(null) { } // For the XAML compiler.

    /// <param name="port">The port wpiper-speak is set to, if it has been used here.</param>
    public TesterWindow(int? port)
    {
        InitializeComponent();
        Icon = App.LoadIcon();
        BaseUrl.Text = $"http://127.0.0.1:{port ?? UsualPort}";
        OutputFolder.Text = Path.Combine(Environment.CurrentDirectory, "generated_wavs");
        Saved.ItemsSource = _clips;
        RefreshButton.Click += async (_, _) => await RefreshAsync();
        SendButton.Click += async (_, _) => await SendAsync();
        ClearButton.Click += (_, _) => { Profile.SelectedItem = null; Profile.Text = ""; };
        BrowseButton.Click += async (_, _) => await BrowseAsync();
        PlayButton.Click += async (_, _) => await PlaySelectedAsync();
        Saved.DoubleTapped += async (_, _) => await PlaySelectedAsync();
        RemoveButton.Click += (_, _) => { if (Saved.SelectedItem is SavedClip clip) _clips.Remove(clip); };
        OpenFolderButton.Click += (_, _) => OpenFolder();
        Closed += (_, _) => { _closing.Cancel(); _http.Dispose(); };
    }

    private async Task<HttpResponseMessage> AskAsync(HttpMethod method, string? route, JsonObject? body = null)
    {
        var address = (BaseUrl.Text ?? "").Trim().TrimEnd('/') + "/" + (route ?? "").Trim().TrimStart('/');
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new FormatException("The base URL must start with http:// or https://.");
        using var request = new HttpRequestMessage(method, uri);
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        if (Key.Text?.Trim() is { Length: > 0 } key) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return await _http.SendAsync(request, _closing.Token);
    }

    internal async Task RefreshAsync()
    {
        RefreshButton.IsEnabled = false;
        Status.Text = "Refreshing profiles…";
        try
        {
            var reply = await AskAsync(HttpMethod.Get, Or(ProfilesRoute.Text, "/profiles"));
            if (!reply.IsSuccessStatusCode)
            {
                // Some older servers list them here instead.
                var ping = await AskAsync(HttpMethod.Get, "/ping");
                if (!ping.IsSuccessStatusCode) { Status.Text = "Profile refresh failed. " + await ProblemAsync(reply); return; }
                reply = ping;
            }
            var json = JsonNode.Parse(await reply.Content.ReadAsStringAsync(_closing.Token)) as JsonObject;
            var found = json?["available_profiles"] as JsonArray ?? json?["voices"] as JsonArray ?? [];
            List<string> names = [.. found.Select(name => name?.ToString() ?? "").Where(name => name.Length > 0).Distinct().Order(StringComparer.Ordinal)];
            var now = Profile.Text;
            Profile.ItemsSource = names;
            Profile.Text = string.IsNullOrWhiteSpace(now) ? names.FirstOrDefault() ?? "" : now;
            Status.Text = $"Profiles: {names.Count} found";
        }
        catch (Exception ex) { ShowProblem("Profile refresh failed.", ex); }
        finally { RefreshButton.IsEnabled = true; }
    }

    internal async Task SendAsync()
    {
        var lines = (Input.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) { Status.Text = "Please enter at least one line of text."; return; }
        var profile = Profile.Text?.Trim();
        var folder = OutputFolder.Text ?? "";
        SendButton.IsEnabled = false;
        var done = 0;
        var note = "";
        try
        {
            for (var i = 0; i < lines.Length; i++)
            {
                Status.Text = $"Generating {i + 1} of {lines.Length}…";
                try
                {
                    var body = new JsonObject { ["text"] = lines[i] };
                    if (!string.IsNullOrEmpty(profile)) body["voice"] = profile;
                    using var reply = await AskAsync(HttpMethod.Post, Or(SpeakRoute.Text, "/speak"), body);
                    if (!reply.IsSuccessStatusCode) { note = await ProblemAsync(reply); continue; }
                    var audio = await reply.Content.ReadAsByteArrayAsync(_closing.Token);
                    if (!Wav.Is(audio))
                    {
                        // The route plays, saves or sends the speech itself, and only says so.
                        note = "It answered: " + Shorten(Encoding.UTF8.GetString(audio));
                        done++;
                        continue;
                    }
                    Wav.FixLengths(audio);
                    Directory.CreateDirectory(folder);
                    var clip = new SavedClip(Path.Combine(folder, $"{DateTime.Now:yyyyMMdd_HHmmss_ffffff}_{Slug(profile, "default")}_{Slug(lines[i], "clip")}.wav"));
                    await File.WriteAllBytesAsync(clip.Path, audio, _closing.Token);
                    _clips.Add(clip);
                    done++;
                    await Play(audio, _closing.Token);
                }
                catch (Exception ex) when (!_closing.IsCancellationRequested) { note = Program.Explain(ex); }
            }
            Status.Text = $"Done. Generated {done}/{lines.Length} clip(s). {note}".TrimEnd();
        }
        catch (Exception) when (_closing.IsCancellationRequested) { }
        finally { SendButton.IsEnabled = true; }
    }

    private async Task PlaySelectedAsync()
    {
        if (Saved.SelectedItem is not SavedClip clip) return;
        try
        {
            var audio = await File.ReadAllBytesAsync(clip.Path, _closing.Token);
            if (!Wav.Is(audio)) throw new FormatException("That is no longer a WAV file.");
            Wav.FixLengths(audio);
            await Play(audio, _closing.Token);
        }
        catch (Exception ex) { ShowProblem("Playback error.", ex); }
    }

    private async Task BrowseAsync()
    {
        var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose where to save clips" });
        if (chosen.Count > 0 && chosen[0].TryGetLocalPath() is { } path) OutputFolder.Text = path;
    }

    private void OpenFolder()
    {
        try
        {
            var folder = Directory.CreateDirectory(OutputFolder.Text ?? "").FullName;
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) { ShowProblem("Could not open the folder.", ex); }
    }

    private void ShowProblem(string what, Exception ex)
    {
        if (!_closing.IsCancellationRequested) Status.Text = $"{what} {Program.Explain(ex)}";
    }

    private static string Or(string? text, string usual) => string.IsNullOrWhiteSpace(text) ? usual : text;

    private async Task<string> ProblemAsync(HttpResponseMessage reply) =>
        $"API error {(int)reply.StatusCode}: {Shorten(await reply.Content.ReadAsStringAsync(_closing.Token))}";

    private static string Shorten(string text) => text.Length > 300 ? text[..300] + "…" : text;

    private static string Slug(string? text, string usual)
    {
        var plain = string.Concat((text ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c == '-' || char.IsWhiteSpace(c)));
        var slug = string.Join("_", plain.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(8)).ToLowerInvariant();
        return slug.Length == 0 ? usual : slug.Length > 80 ? slug[..80] : slug;
    }
}
