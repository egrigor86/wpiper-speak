using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using WPiperSpeak;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>Drives the real window, without a screen, with the voice that only makes noise.</summary>
public sealed partial class WindowTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("wpiper speak").FullName;
    private string SettingsPath => Path.Combine(_folder, "settings.json");

    public WindowTests()
    {
        AddVoice("english", "en-us");
        AddVoice("german", "de");
        File.WriteAllText(Path.Combine(_folder, "half a voice.onnx"), "");
    }

    public void Dispose() => Directory.Delete(_folder, true);

    private void AddVoice(string name, string language)
    {
        var source = Path.Combine(AppContext.BaseDirectory, "test_voice.onnx");
        File.Copy(source, Path.Combine(_folder, name + ".onnx"));
        var json = JsonNode.Parse(File.ReadAllText(source + ".json"))!;
        json["espeak"]!["voice"] = language;
        File.WriteAllText(Path.Combine(_folder, name + ".onnx.json"), json.ToJsonString());
    }

    private MainWindow Open(Action<Settings>? change = null)
    {
        var settings = Settings.Load(SettingsPath);
        settings.VoiceFolder = _folder;
        change?.Invoke(settings);
        var window = new MainWindow(settings);
        window.Show();
        return window;
    }

    private static T Find<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;
    private static string? Status(MainWindow window) => Find<TextBlock>(window, "Status").Text;

    [AvaloniaTheory]
    [InlineData("Play", true, false)]
    [InlineData("Save", false, true)]
    [InlineData("PlayAndSave", true, true)]
    public async Task Plays_saves_or_both(string action, bool plays, bool saves)
    {
        var window = Open(s => s.Action = Enum.Parse<SpeechAction>(action));
        byte[]? played = null;
        var path = Path.Combine(_folder, "out.wav");
        window.Play = (wav, _) => { played = wav; return Task.CompletedTask; };
        window.AskWhereToSave = _ => Task.FromResult<string?>(path);
        Find<TextBox>(window, "Input").Text = "Hello there. The washing is done.";
        await window.SpeakAsync();
        Assert.Equal(plays, played is not null);
        Assert.Equal(saves, File.Exists(path));
        var wav = played ?? File.ReadAllBytes(path);
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.True(wav.Length > 1000);
        if (saves) Assert.Contains(path, Status(window));
        Assert.True(Find<Button>(window, "SpeakButton").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Stops_playing()
    {
        var window = Open();
        var playing = new TaskCompletionSource();
        window.Play = (_, ct) => { playing.SetResult(); return Task.Delay(Timeout.Infinite, ct); };
        Find<TextBox>(window, "Input").Text = "Hello";
        var speaking = window.SpeakAsync();
        await playing.Task;
        Assert.False(Find<Button>(window, "SpeakButton").IsEnabled);
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await speaking;
        Assert.Equal("Stopped.", Status(window));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Changing_voice_changes_language_and_back()
    {
        var window = Open();
        var voices = Find<ComboBox>(window, "Voices");
        Assert.Equal(["english", "german"], voices.ItemsSource!.Cast<string>());
        Find<ListBox>(window, "Modes").SelectedIndex = 1;
        Assert.True(Find<Grid>(window, "PhonemesPage").IsVisible);
        Find<TextBox>(window, "PhonemesInput").Text = "Station";
        var heard = new List<string?>();
        foreach (var voice in new[] { "english", "german", "english" })
        {
            voices.SelectedItem = voice;
            await window.ShowPhonemesAsync();
            heard.Add(Find<TextBox>(window, "PhonemesOutput").Text);
        }
        Assert.Equal("stˈeɪʃən", heard[0]);
        Assert.NotEqual(heard[0], heard[1]);
        Assert.Equal(heard[0], heard[2]);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Says_what_is_wrong()
    {
        var window = Open();
        await window.SpeakAsync();
        Assert.Equal("Type something first.", Status(window));
        Find<TextBox>(window, "Input").Text = "Hello";
        Find<TextBox>(window, "Input").Text = "...";
        await window.SpeakAsync();
        Assert.Equal("There is nothing to say.", Status(window));
        Find<TextBox>(window, "Input").Text = "Hello";
        window.Play = (_, _) => throw new InvalidOperationException("No speakers.");
        await window.SpeakAsync();
        Assert.Equal("No speakers.", Status(window));
        File.WriteAllText(Path.Combine(_folder, "english.onnx.json"), "{}");
        await window.SpeakAsync();
        Assert.Contains("not a Piper voice", Status(window));
        window.Close();

        window = Open(s => s.VoiceFolder = Path.Combine(_folder, "gone"));
        Assert.Contains("could not be read", Status(window));
        await window.SpeakAsync();
        window.Close();
    }

    [AvaloniaFact]
    public void Remembers_choices_and_minimizes_to_the_tray()
    {
        var window = Open();
        Find<ComboBox>(window, "Voices").SelectedItem = "german";
        Find<RadioButton>(window, "BothChoice").IsChecked = true;
        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        Assert.False(Find<SplitView>(window, "Sidebar").IsPaneOpen);
        window.WindowState = WindowState.Minimized;
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.False(window.IsVisible);
        window.BringBack();
        Assert.True(window.IsVisible);
        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();

        var settings = Settings.Load(SettingsPath);
        Assert.Equal(("german", SpeechAction.PlayAndSave, false), (settings.Voice, settings.Action, settings.Sidebar));
        File.WriteAllText(SettingsPath, "damaged");
        Assert.Null(Settings.Load(SettingsPath).Voice);
    }

    [AvaloniaFact]
    public void Suggests_a_file_name()
    {
        Assert.Equal("Is it done", MainWindow.SuggestName("Is it: done?"));
        Assert.Equal("speech", MainWindow.SuggestName("..."));
    }

    /// <summary>Set WPIPER_SHOTS to a folder to keep pictures of the window.</summary>
    [AvaloniaFact]
    public async Task Draws()
    {
        var window = Open();
        Find<TextBox>(window, "Input").Text = "The washing is done, and dinner is nearly ready.";
        window.Play = (_, _) => Task.CompletedTask;
        await window.SpeakAsync();
        Shoot(window, "speak");
        window.KeyPressQwerty(PhysicalKey.B, RawInputModifiers.Control);
        Find<ListBox>(window, "Modes").SelectedIndex = 1;
        Find<TextBox>(window, "PhonemesInput").Text = "The washing is done.";
        await window.ShowPhonemesAsync();
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Shoot(window, "pronunciation");
        window.Close();
    }

    private static void Shoot(MainWindow window, string name)
    {
        var picture = window.CaptureRenderedFrame();
        Assert.NotNull(picture);
        if (Environment.GetEnvironmentVariable("WPIPER_SHOTS") is { } folder) picture.Save(Path.Combine(folder, name + ".png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
