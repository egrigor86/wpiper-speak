using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using WPiperSpeak;
using Xunit;

public sealed partial class WindowTests
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private async Task<(MainWindow Window, string Address)> OpenApi(ApiMode mode, Action<Settings>? change = null)
    {
        var port = FreePort();
        var window = Open(s =>
        {
            (s.ApiPort, s.ApiMode, s.ApiSaveFolder) = (port, mode, Path.Combine(_folder, "saved"));
            change?.Invoke(s);
        });
        await window.ToggleApiAsync();
        Assert.Equal("The API is on.", Status(window));
        return (window, $"http://localhost:{port}/{Find<TextBox>(window, "ApiRoute").Text}");
    }

    private static StringContent Text(string text) => new(text, Encoding.UTF8, "text/plain");

    [AvaloniaFact]
    public async Task Api_sends_a_file_however_it_is_asked()
    {
        var (window, address) = await OpenApi(ApiMode.File, s => s.ApiRoute = "my-home/say");
        Assert.EndsWith("/my-home/say", address);
        foreach (var reply in new[]
        {
            await Http.PostAsync(address, Text("Hello there.")),
            await Http.PostAsync(address, JsonContent.Create(new { text = "Hello there.", voice = "German" })),
            await Http.PostAsync(address, JsonContent.Create(new { input = "Hello there." })),
            await Http.PostAsync(address, new FormUrlEncodedContent([new("text", "Hello there.")])),
            await Http.GetAsync(address + "?text=Hello%20there."),
        })
        {
            Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
            Assert.Equal("audio/wav", reply.Content.Headers.ContentType!.ToString());
            var wav = await reply.Content.ReadAsByteArrayAsync();
            Assert.Equal(wav.Length - 44, BitConverter.ToInt32(wav, 40));
        }
        await window.ToggleApiAsync();
        await Assert.ThrowsAsync<HttpRequestException>(() => Http.GetAsync(address));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Api_streams_each_sentence_when_it_is_made()
    {
        var (window, address) = await OpenApi(ApiMode.Stream);
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = Text(string.Concat(Enumerable.Repeat("The washing is done. ", 40))) };
        using var reply = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
        Assert.Null(reply.Content.Headers.ContentLength);
        var wav = await reply.Content.ReadAsByteArrayAsync();
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.True(wav.Length > 100_000);
        var parts = new List<byte[]>();
        using (var speaker = new Speaker()) speaker.Stream(Path.Combine(_folder, "english.onnx"), "One. Two. Three.", parts.Add, default);
        Assert.Equal(4, parts.Count); // The start of the file, then three sentences.
        // A problem before any sound is still an ordinary error.
        Assert.Equal(HttpStatusCode.BadRequest, (await Http.PostAsync(address, Text("..."))).StatusCode);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Api_plays_and_saves_here()
    {
        var (window, address) = await OpenApi(ApiMode.PlayAndSave);
        var played = 0;
        window.Play = (_, _) => { played++; return Task.CompletedTask; };
        for (var i = 0; i < 2; i++)
        {
            var reply = JsonNode.Parse(await (await Http.PostAsync(address, Text("../../Dinner: now"))).Content.ReadAsStringAsync())!;
            Assert.True((bool)reply["playing"]!);
            Assert.True(File.Exists(Path.Combine(_folder, "saved", (string)reply["saved"]!)));
        }
        Assert.Equal(2, played);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_folder, "saved")).Length);

        Find<ComboBox>(window, "ApiModes").SelectedIndex = (int)ApiMode.Play; // Takes effect while on.
        window.Play = (_, _) => Task.FromException(new InvalidOperationException("No speakers."));
        var failed = await Http.PostAsync(address, Text("Hello"));
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        Assert.DoesNotContain("speakers", await failed.Content.ReadAsStringAsync());
        await Task.Delay(50);
        Assert.Contains("No speakers.", (string)Find<ItemsControl>(window, "ApiLog").Items[0]!);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Api_refuses_what_it_should()
    {
        async Task Expect(HttpStatusCode status, HttpMethod method, string address, string? body = null, params (string Name, string Value)[] headers)
        {
            using var request = new HttpRequestMessage(method, address) { Content = body is null ? null : Text(body) };
            foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
            Assert.Equal(status, (await Http.SendAsync(request)).StatusCode);
        }
        var (window, address) = await OpenApi(ApiMode.File);
        await Expect(HttpStatusCode.NotFound, HttpMethod.Post, address + "er", "Hello");
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Post, address, " ");
        await Expect(HttpStatusCode.BadRequest, HttpMethod.Get, address + "?text=Hello&voice=../english");
        await Expect(HttpStatusCode.MethodNotAllowed, HttpMethod.Delete, address);
        await Expect(HttpStatusCode.RequestEntityTooLarge, HttpMethod.Post, address, new string('a', 1_000_001));
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Post, address, "Hello", ("Origin", "https://example.com"));
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Post, address, "Hello", ("Origin", "null"));
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, address + "?text=Hello", null, ("Sec-Fetch-Site", "cross-site"));
        await Expect(HttpStatusCode.Forbidden, HttpMethod.Get, address + "?text=Hello", null, ("Host", "example.com"));
        await Expect(HttpStatusCode.OK, HttpMethod.Get, address + "?text=Hello", null, ("Sec-Fetch-Site", "none"));
        using (var bad = new StringContent("{", Encoding.UTF8, "application/json")) Assert.Equal(HttpStatusCode.BadRequest, (await Http.PostAsync(address, bad)).StatusCode);
        window.Close();

        (window, address) = await OpenApi(ApiMode.File, s => (s.ApiNetwork, s.ApiNeedsKey, s.ApiKey) = (true, true, "correct-key"));
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Post, address, "Hello");
        await Expect(HttpStatusCode.Unauthorized, HttpMethod.Post, address, "Hello", ("Authorization", "Bearer wrong-key"));
        await Expect(HttpStatusCode.OK, HttpMethod.Post, address, "Hello", ("Authorization", "Bearer correct-key"));
        await Expect(HttpStatusCode.OK, HttpMethod.Post, address, "Hello", ("X-Api-Key", "correct-key"));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Api_page_checks_and_remembers_settings()
    {
        using var taken = new TcpListener(IPAddress.Loopback, 0);
        taken.Start();
        var window = Open();
        Find<ListBox>(window, "Modes").SelectedIndex = 2;
        Find<RadioButton>(window, "ApiNetwork").IsChecked = true;
        Assert.True(Find<CheckBox>(window, "ApiNeedsKey").IsChecked);
        Find<RadioButton>(window, "ApiLocal").IsChecked = true;
        Find<TextBox>(window, "ApiRoute").Text = "a b";
        await window.ToggleApiAsync();
        Assert.Contains("route name", Status(window));
        Find<TextBox>(window, "ApiRoute").Text = "/kitchen/";
        Find<TextBox>(window, "ApiPort").Text = "99999";
        await window.ToggleApiAsync();
        Assert.Contains("1 to 65535", Status(window));
        Find<TextBox>(window, "ApiPort").Text = ((IPEndPoint)taken.LocalEndpoint).Port.ToString();
        await window.ToggleApiAsync();
        Assert.Contains("could not use port", Status(window));
        var port = FreePort();
        Find<TextBox>(window, "ApiPort").Text = port.ToString();
        await window.ToggleApiAsync();
        Assert.Equal("The API is on.", Status(window));
        await Task.Delay(300);
        Shoot(window, "api");
        window.Close();
        var settings = Settings.Load(SettingsPath);
        Assert.Equal(("kitchen", port, false, true), (settings.ApiRoute, settings.ApiPort, settings.ApiNetwork, settings.ApiNeedsKey));
    }
}
