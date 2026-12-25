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
        var name = "";
        var window = Open(s =>
        {
            (s.ApiPort, s.Incoming, s.ApiSaveFolder) = (port, [new("speak", mode)], Path.Combine(_folder, "saved"));
            change?.Invoke(s);
            name = s.Incoming[0].Name;
        });
        await window.ToggleApiAsync();
        Assert.Equal("The API is on.", Status(window));
        return (window, $"http://localhost:{port}/{name}");
    }

    private static StringContent Text(string text) => new(text, Encoding.UTF8, "text/plain");

    [AvaloniaFact]
    public async Task Api_sends_a_file_however_it_is_asked()
    {
        var (window, address) = await OpenApi(ApiMode.File, s => s.Incoming = [new("my-home/say")]);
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

        window.SetIncoming(new("speak", ApiMode.PlayAndSave), new("speak", ApiMode.Play)); // Takes effect while on.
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
        var lists = Find<TextBox>(window, "ApiVoiceLists");
        lists.Text = "a b";
        await window.ToggleApiAsync();
        Assert.Contains("route name", Status(window));
        lists.Text = "voices, speak";
        await window.ToggleApiAsync();
        Assert.Contains("cannot both", Status(window));
        lists.Text = "/voices/, v1/audio/voices, Voices";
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
        Assert.Equal(["voices", "v1/audio/voices"], settings.VoiceLists);
        Assert.Equal((port, false, true), (settings.ApiPort, settings.ApiNetwork, settings.ApiNeedsKey));
    }

    [AvaloniaFact]
    public async Task Api_lists_voices_and_uses_the_right_one()
    {
        var (window, address) = await OpenApi(ApiMode.File, s =>
        {
            // Different sample rates show which voice spoke.
            var german = Path.Combine(_folder, "german.onnx.json");
            File.WriteAllText(german, File.ReadAllText(german).Replace("22050", "16000"));
            s.Incoming = [new("speak"), new("always-german", ApiMode.File, "german")];
        });
        var root = address[..^"speak".Length];
        foreach (var name in new[] { "voices", "profiles" })
        {
            var list = JsonNode.Parse(await Http.GetStringAsync(root + name))!;
            Assert.Equal(["english", "german"], list["voices"]!.AsArray().Select(v => (string)v!));
            Assert.Equal("english", (string)list["default_profile"]!);
        }
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await Http.PostAsync(root + "voices", Text("Hello"))).StatusCode);

        async Task<int> Rate(string route, string voice) =>
            BitConverter.ToInt32(await Http.GetByteArrayAsync($"{root}{route}?text=Hello&voice={voice}"), 24);
        Assert.Equal(22050, await Rate("speak", ""));
        Assert.Equal(16000, await Rate("speak", "german"));
        Assert.Equal(22050, await Rate("speak", "english"));
        Assert.Equal(16000, await Rate("always-german", ""));
        Assert.Equal(16000, await Rate("always-german", "english"));

        File.Delete(Path.Combine(_folder, "german.onnx"));
        Assert.Equal(HttpStatusCode.InternalServerError, (await Http.GetAsync(root + "always-german?text=Hello")).StatusCode);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Sends_speech_to_an_outgoing_route()
    {
        // The other program: another wpiper-speak would refuse audio, so a small server stands in.
        var port = FreePort();
        using var other = new HttpListener();
        other.Prefixes.Add($"http://localhost:{port}/");
        other.Start();
        async Task<(string? Key, byte[] Body)> Receive(int status)
        {
            var context = await other.GetContextAsync();
            using var body = new MemoryStream();
            await context.Request.InputStream.CopyToAsync(body);
            context.Response.StatusCode = status;
            context.Response.Close();
            return (context.Request.Headers["Authorization"], body.ToArray());
        }
        var (window, address) = await OpenApi(ApiMode.File, s =>
        {
            s.Outgoing = [new("Kitchen", $"http://localhost:{port}/play", "its-key")];
            s.Incoming = [new("speak", ApiMode.Send, null, "Kitchen")];
        });
        var receiving = Receive(200);
        var reply = await Http.PostAsync(address, Text("Café is open"));
        Assert.Equal("Kitchen", (string)JsonNode.Parse(await reply.Content.ReadAsStringAsync())!["sent"]!);
        var (key, wav) = await receiving;
        Assert.Equal("Bearer its-key", key);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);

        receiving = Receive(503);
        Assert.Equal(HttpStatusCode.InternalServerError, (await Http.PostAsync(address, Text("Hello"))).StatusCode);
        await receiving;

        // The Speak page can use it too.
        Find<RadioButton>(window, "SendChoice").IsChecked = true;
        Find<TextBox>(window, "Input").Text = "Hello";
        receiving = Receive(200);
        await window.SpeakAsync();
        await receiving;
        Assert.Equal("Sent to Kitchen.", Status(window));
        other.Stop();
        await window.SpeakAsync();
        Assert.Contains("Sending to Kitchen failed", Status(window));

        using var audio = new ByteArrayContent(wav) { Headers = { ContentType = new("audio/wav") } };
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await Http.PostAsync(address, audio)).StatusCode);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Routes_can_be_added_changed_and_removed()
    {
        static T In<T>(Window dialog, string name) where T : Control => dialog.FindControl<T>(name)!;
        static void Press(Window dialog) => In<Button>(dialog, "Ok").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var window = Open();
        var settings = Settings.Load(SettingsPath);
        settings.VoiceFolder = _folder;

        var dialog = new RouteWindow(settings, null, settings.Voices());
        var closing = dialog.ShowDialog<IncomingRoute?>(window);
        foreach (var (name, problem) in new[] { ("a b", "can have"), ("Speak", "already"), ("voices", "lists the voices") })
        {
            In<TextBox>(dialog, "RouteName").Text = name;
            Press(dialog);
            Assert.Contains(problem, In<TextBlock>(dialog, "Problem").Text);
        }
        In<TextBox>(dialog, "RouteName").Text = "/bell/";
        In<ComboBox>(dialog, "Mode").SelectedIndex = (int)ApiMode.Send;
        Press(dialog);
        Assert.Contains("outgoing route first", In<TextBlock>(dialog, "Problem").Text);
        In<ComboBox>(dialog, "Mode").SelectedIndex = (int)ApiMode.Play;
        In<ComboBox>(dialog, "Voice").SelectedItem = "german";
        Press(dialog);
        var bell = await closing;
        Assert.Equal(new IncomingRoute("bell", ApiMode.Play, "german"), bell);

        var outgoing = new OutgoingWindow(settings, null);
        var closingOutgoing = outgoing.ShowDialog<OutgoingRoute?>(window);
        In<TextBox>(outgoing, "RouteName").Text = "Kitchen";
        In<TextBox>(outgoing, "Url").Text = "file:///etc/passwd";
        Press(outgoing);
        Assert.Contains("http://", In<TextBlock>(outgoing, "Problem").Text);
        In<TextBox>(outgoing, "Url").Text = "http://kitchen/play";
        Press(outgoing);
        var kitchen = (await closingOutgoing)!;

        window.SetOutgoing(null, kitchen);
        window.SetIncoming(null, bell! with { Mode = ApiMode.Send, SendTo = "Kitchen" });
        window.SetOutgoing(kitchen, kitchen with { Name = "Lounge" });
        window.RemoveOutgoing(new("Lounge", "http://kitchen/play"));
        Assert.Contains("/bell sends to Lounge", Status(window));
        Find<ListBox>(window, "Modes").SelectedIndex = 2;
        window.Height = 900;
        await Task.Delay(100);
        Shoot(window, "routes");
        window.Close();
        settings = Settings.Load(SettingsPath);
        Assert.Equal([new("speak"), new("bell", ApiMode.Send, "german", "Lounge")], settings.Incoming);
        Assert.Equal([new("Lounge", "http://kitchen/play")], settings.Outgoing);
    }

    [AvaloniaFact]
    public void Keeps_the_route_from_the_version_before()
    {
        File.WriteAllText(SettingsPath, """{"voiceFolder":"x","api":{"port":9000,"route":"my-home/say","mode":"Stream","key":"abcdefgh","needsKey":true}}""");
        var settings = Settings.Load(SettingsPath);
        Assert.Equal([new("my-home/say", ApiMode.Stream)], settings.Incoming);
        Assert.Equal((9000, "abcdefgh", true), (settings.ApiPort, settings.ApiKey, settings.ApiNeedsKey));
    }
}
