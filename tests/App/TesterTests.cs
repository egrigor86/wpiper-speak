using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using WPiperSpeak;
using Xunit;

public sealed partial class WindowTests
{
    /// <summary>A different sample rate shows which voice spoke.</summary>
    private void SlowGerman(Settings settings)
    {
        var german = Path.Combine(_folder, "german.onnx.json");
        File.WriteAllText(german, File.ReadAllText(german).Replace("22050", "16000"));
    }

    [AvaloniaTheory]
    [InlineData("File")]
    [InlineData("Stream")]
    public async Task Tester_saves_and_plays_each_line(string mode)
    {
        var (window, address) = await OpenApi(Enum.Parse<ApiMode>(mode), s => { SlowGerman(s); (s.ApiNeedsKey, s.ApiKey) = (true, "correct-key"); });
        var played = new List<byte[]>();
        var tester = new TesterWindow(new Uri(address).Port) { Play = (wav, _) => { played.Add(wav); return Task.CompletedTask; } };
        T In<T>(string name) where T : Control => tester.FindControl<T>(name)!;
        tester.Show();
        var folder = Path.Combine(_folder, "clips");
        In<TextBox>("OutputFolder").Text = folder;
        In<TextBox>("Input").Text = "Hello there. One.\n\nAnd two.";

        await tester.RefreshAsync();
        Assert.Contains("401", In<TextBlock>("Status").Text);
        await tester.SendAsync();
        Assert.Contains("0/2", In<TextBlock>("Status").Text);

        In<TextBox>("Key").Text = "correct-key";
        await tester.RefreshAsync();
        Assert.Equal("Profiles: 2 found", In<TextBlock>("Status").Text);
        Assert.Equal("english", In<ComboBox>("Profile").Text);
        In<ComboBox>("Profile").Text = "german";
        await tester.SendAsync();
        Assert.Equal("Done. Generated 2/2 clip(s).", In<TextBlock>("Status").Text);
        Assert.Equal(2, In<ListBox>("Saved").ItemCount);
        Assert.Equal(2, played.Count);
        foreach (var file in Directory.GetFiles(folder))
        {
            Assert.Contains("_german_", file);
            var wav = File.ReadAllBytes(file);
            Assert.Equal((16000, wav.Length - 44, wav.Length - 8), (BitConverter.ToInt32(wav, 24), BitConverter.ToInt32(wav, 40), BitConverter.ToInt32(wav, 4)));
        }
        if (Environment.GetEnvironmentVariable("WPIPER_SHOTS") is { } shots)
            tester.CaptureRenderedFrame()!.Save(Path.Combine(shots, "tester.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);

        window.SetIncoming(new("speak", Enum.Parse<ApiMode>(mode)), new("speak", ApiMode.Save));
        await tester.SendAsync();
        Assert.Contains("\"saved\"", In<TextBlock>("Status").Text);
        Assert.Equal(2, In<ListBox>("Saved").ItemCount);
        tester.Close();
        window.Close();
    }

    [AvaloniaFact]
    public void Tester_starts_as_the_old_one_did()
    {
        var tester = new TesterWindow(null);
        Assert.Equal("http://127.0.0.1:8035", tester.FindControl<TextBox>("BaseUrl")!.Text);
        Assert.Equal("/speak", tester.FindControl<TextBox>("SpeakRoute")!.Text);
        Assert.Equal("/profiles", tester.FindControl<TextBox>("ProfilesRoute")!.Text);
        Assert.EndsWith("generated_wavs", tester.FindControl<TextBox>("OutputFolder")!.Text);
    }
}
