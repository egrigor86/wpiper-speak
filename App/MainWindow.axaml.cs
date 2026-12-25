using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace WPiperSpeak;

internal sealed partial class MainWindow : Window
{
    private readonly Settings _settings;
    private readonly Speaker _speaker = new();
    private CancellationTokenSource? _work;
    private byte[]? _last;
    private WindowState _before;
    private bool _loadingVoices;

    // Replaced in tests.
    internal Func<byte[], CancellationToken, Task> Play = Player.PlayAsync;
    internal Func<string, Task<string?>> AskWhereToSave;

    public MainWindow() : this(new Settings("")) { } // For the XAML compiler.

    public MainWindow(Settings settings)
    {
        _settings = settings;
        AskWhereToSave = ShowSaveDialogAsync;
        InitializeComponent();
        Icon = App.LoadIcon();

        OpenFolderItem.Click += async (_, _) => await ChooseFolderAsync();
        FolderButton.Click += async (_, _) => await ChooseFolderAsync();
        RefreshItem.Click += (_, _) => LoadVoices();
        SaveLastItem.Click += async (_, _) => await SaveLastAsync();
        ExitItem.Click += (_, _) => Close();
        SpeakItem.Click += async (_, _) => await SpeakAsync();
        SpeakButton.Click += async (_, _) => await SpeakAsync();
        StopItem.Click += (_, _) => Stop();
        StopButton.Click += (_, _) => Stop();
        PhonemesButton.Click += async (_, _) => await ShowPhonemesAsync();
        TesterItem.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, Program.TesterProgram + ".exe")) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception ex) { Status.Text = $"The tester could not be opened. {ex.Message}"; }
        };
        AboutItem.Click += async (_, _) => await ShowAboutAsync();

        SidebarItem.Click += (_, _) => ShowSidebar(SidebarItem.IsChecked);
        SidebarButton.Click += (_, _) => ShowSidebar(!Sidebar.IsPaneOpen);
        ShowSidebar(settings.Sidebar);
        TrayItem.IsChecked = settings.MinimizeToTray;
        TrayItem.Click += (_, _) => { settings.MinimizeToTray = TrayItem.IsChecked; };
        Modes.SelectionChanged += (_, _) =>
        {
            SpeakPage.IsVisible = Modes.SelectedIndex == 0;
            PhonemesPage.IsVisible = Modes.SelectedIndex == 1;
            ApiPage.IsVisible = Modes.SelectedIndex == 2;
        };
        foreach (var (choice, action) in new[] { (PlayChoice, SpeechAction.Play), (SaveChoice, SpeechAction.Save), (BothChoice, SpeechAction.PlayAndSave), (SendChoice, SpeechAction.Send) })
        {
            choice.IsChecked = settings.Action == action;
            choice.IsCheckedChanged += (_, _) => { if (choice.IsChecked == true) settings.Action = action; };
        }
        Voices.SelectionChanged += (_, _) => { if (!_loadingVoices && Voices.SelectedItem is string name) settings.Voice = name; };
        AddHandler(KeyDownEvent, OnShortcut, RoutingStrategies.Tunnel);

        var beside = Path.Combine(AppContext.BaseDirectory, "voices");
        if (settings.VoiceFolder is null && Directory.Exists(beside)) settings.VoiceFolder = beside;
        LoadVoices();
        SetUpApi();
    }

    private void OnShortcut(object? sender, KeyEventArgs e)
    {
        Action? act = (e.KeyModifiers, e.Key) switch
        {
            (KeyModifiers.Control, Key.O) => () => _ = ChooseFolderAsync(),
            (KeyModifiers.None, Key.F5) => LoadVoices,
            (KeyModifiers.Control, Key.S) => () => _ = SaveLastAsync(),
            (KeyModifiers.Control, Key.B) => () => ShowSidebar(!Sidebar.IsPaneOpen),
            (KeyModifiers.Control, Key.Enter) when Modes.SelectedIndex < 2 => () => _ = Modes.SelectedIndex == 0 ? SpeakAsync() : ShowPhonemesAsync(),
            (KeyModifiers.None, Key.Escape) when _work is not null => Stop,
            _ => null,
        };
        if (act is null) return;
        e.Handled = true;
        act();
    }

    private void ShowSidebar(bool open)
    {
        Sidebar.IsPaneOpen = SidebarItem.IsChecked = _settings.Sidebar = open;
    }

    // Voices

    private async Task ChooseFolderAsync()
    {
        if (await AskForFolderAsync("Choose the folder your voices are in", _settings.VoiceFolder) is not { } path) return;
        _settings.VoiceFolder = path;
        LoadVoices();
    }

    private async Task<string?> AskForFolderAsync(string title, string? now)
    {
        var start = now is null ? null : await StorageProvider.TryGetFolderFromPathAsync(now);
        var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = start });
        if (chosen.Count == 0) return null;
        var path = chosen[0].TryGetLocalPath();
        if (path is null) Status.Text = "That is not an ordinary folder. Choose one on a drive.";
        return path;
    }

    internal void LoadVoices()
    {
        var folder = _settings.VoiceFolder;
        FolderText.Text = folder ?? "None chosen";
        ToolTip.SetTip(FolderText, folder);
        List<string> names = [];
        try
        {
            names = _settings.Voices();
            Status.Text = folder is null ? "Choose the folder your voices are in to begin."
                : names.Count == 0 ? "There are no voices in this folder. A voice is two files: name.onnx and name.onnx.json."
                : names.Count == 1 ? "Ready. 1 voice found." : $"Ready. {names.Count} voices found.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = $"The voice folder could not be read. {ex.Message}";
        }
        _loadingVoices = true;
        Voices.ItemsSource = names;
        Voices.SelectedItem = _settings.PickVoice(names);
        _loadingVoices = false;
    }

    /// <summary>The chosen voice's file, or null after saying what is missing.</summary>
    private string? Model(string? text)
    {
        if (Voices.SelectedItem is not string name) Status.Text = "Choose a folder with a voice in it first.";
        else if (string.IsNullOrWhiteSpace(text)) Status.Text = "Type something first.";
        else return Path.Combine(_settings.VoiceFolder!, name + ".onnx");
        return null;
    }

    // Work

    internal async Task SpeakAsync()
    {
        if (_work is not null) return;
        var text = Input.Text;
        if (Model(text) is not { } model) return;
        var action = _settings.Action;
        await WorkAsync(async ct =>
        {
            string? path = null;
            var destination = action == SpeechAction.Send ? _settings.FindOutgoing(_settings.SendTo) ?? throw new InvalidOperationException("Choose where to send it.") : null;
            if (action is SpeechAction.Save or SpeechAction.PlayAndSave && (path = await AskWhereToSave(SuggestName(text!))) is null) { Status.Text = "Nothing was saved."; return; }
            ct.ThrowIfCancellationRequested();
            Status.Text = "Making the speech…";
            var wav = await Task.Run(() => _speaker.Speak(model, text!, ct), ct);
            _last = wav;
            if (path is not null) await File.WriteAllBytesAsync(path, wav, ct);
            if (destination is not null)
            {
                Status.Text = $"Sending to {destination.Name}…";
                await Sender.SendAsync(destination, SuggestName(text!), wav, ct);
                Status.Text = $"Sent to {destination.Name}.";
            }
            else if (action != SpeechAction.Save) await PlayAsync(wav, path, ct);
            else Status.Text = $"Saved to {path}";
        });
    }

    private async Task PlayAsync(byte[] wav, string? path, CancellationToken ct)
    {
        var saved = path is null ? "" : $" Saved to {path}";
        Status.Text = "Playing…" + saved;
        try
        {
            await Play(wav, ct);
            Status.Text = "Done." + saved;
        }
        catch (OperationCanceledException) { Status.Text = "Stopped." + saved; }
        catch (Exception ex) { Status.Text = Program.Explain(ex) + saved; }
    }

    internal async Task ShowPhonemesAsync()
    {
        var text = PhonemesInput.Text;
        if (_work is not null || Model(text) is not { } model) return;
        await WorkAsync(async _ =>
        {
            PhonemesOutput.Text = (await Task.Run(() => _speaker.Phonemes(model, text!))).TrimEnd().Replace("|", "\n");
            Status.Text = "Done.";
        });
    }

    internal async Task SaveLastAsync()
    {
        if (_last is not { } wav || _work is not null) return;
        await WorkAsync(async ct =>
        {
            if (await AskWhereToSave(SuggestName(Input.Text ?? "")) is not { } path) return;
            await File.WriteAllBytesAsync(path, wav, ct);
            Status.Text = $"Saved to {path}";
        });
    }

    /// <summary>Runs one job at a time, and shows what went wrong.</summary>
    private async Task WorkAsync(Func<CancellationToken, Task> job)
    {
        using var work = _work = new CancellationTokenSource();
        ShowBusy(true);
        try { await job(work.Token); }
        catch (OperationCanceledException) { Status.Text = "Stopped."; }
        catch (Exception ex) { Status.Text = Program.Explain(ex); }
        finally
        {
            _work = null;
            ShowBusy(false);
        }
    }

    private void ShowBusy(bool busy)
    {
        Busy.IsVisible = StopButton.IsEnabled = StopItem.IsEnabled = busy;
        SpeakButton.IsEnabled = SpeakItem.IsEnabled = PhonemesButton.IsEnabled = !busy;
        SaveLastItem.IsEnabled = !busy && _last is not null;
    }

    private void Stop()
    {
        if (_work is null) return;
        Status.Text = "Stopping…"; // The sentence being made has to finish first.
        _work.Cancel();
    }

    private async Task<string?> ShowSaveDialogAsync(string name)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save speech",
            SuggestedFileName = name,
            DefaultExtension = "wav",
            FileTypeChoices = [new FilePickerFileType("WAV audio") { Patterns = ["*.wav"] }],
        });
        return file is null ? null : file.TryGetLocalPath() ?? throw new IOException("Choose a place on a drive.");
    }

    internal static string SuggestName(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(6)
            .Select(word => string.Concat(word.Where(char.IsLetterOrDigit))).Where(word => word.Length > 0);
        var name = string.Join(" ", words);
        return name.Length == 0 ? "speech" : name.Length > 60 ? name[..60] : name;
    }

    private async Task ShowAboutAsync()
    {
        var version = typeof(MainWindow).Assembly.GetName().Version!.ToString(3);
        await new Window
        {
            Title = "About wpiper-speak",
            Icon = Icon,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new TextBlock
            {
                Margin = new Thickness(24),
                TextWrapping = TextWrapping.Wrap,
                Text = $"wpiper-speak {version}\n\nSpeaks text with Piper and wpiper voices, on this computer.\n\n"
                    + "Free software under the GNU General Public License, version 3 or later, with no warranty. See the LICENSE file beside the program.\n\n"
                    + "Uses espeak-ng, ONNX Runtime and Avalonia.",
            },
        }.ShowDialog(this);
    }

    // Tray

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty || WindowState != WindowState.Minimized) return;
        _before = change.GetOldValue<WindowState>();
        if (_settings?.MinimizeToTray == true) Dispatcher.UIThread.Post(() => { if (WindowState == WindowState.Minimized) Hide(); });
    }

    internal void BringBack()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = _before;
        Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        _work?.Cancel();
        _ = _api?.DisposeAsync().AsTask();
        SaveSettings();
        base.OnClosed(e);
    }

    private void SaveSettings()
    {
        try { _settings.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { } // Only preferences are lost.
    }
}
