using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;

namespace WPiperSpeak;

/// <summary>The API page.</summary>
internal sealed partial class MainWindow
{
    private readonly ObservableCollection<string> _requests = [];
    private ApiServer? _api;

    private void SetUpApi()
    {
        ApiPort.Text = _settings.ApiPort.ToString();
        (_settings.ApiNetwork ? ApiNetwork : ApiLocal).IsChecked = true;
        ApiNeedsKey.IsChecked = _settings.ApiNeedsKey;
        ApiKey.Text = _settings.ApiKey;
        ApiAutoStart.IsChecked = _settings.ApiAutoStart;
        ApiLog.ItemsSource = _requests;
        ApiVoiceLists.Text = string.Join(", ", _settings.VoiceLists);
        ShowRoutes();

        // Routes and the folder take effect at once; the rest are read when the API starts.
        AddIncoming.Click += async (_, _) => await EditIncomingAsync(null);
        AddOutgoing.Click += async (_, _) => await EditOutgoingAsync(null);
        SendTo.SelectionChanged += (_, _) => { if (SendTo.SelectedItem is string name) _settings.SendTo = name; };
        ApiFolderButton.Click += async (_, _) =>
        {
            if (await AskForFolderAsync("Choose where the API saves speech", _settings.ApiSaveFolder) is { } path) _settings.ApiSaveFolder = path;
            ShowApi();
        };
        ApiAutoStart.IsCheckedChanged += (_, _) => _settings.ApiAutoStart = ApiAutoStart.IsChecked == true;
        ApiNetwork.IsCheckedChanged += (_, _) => { if (ApiNetwork.IsChecked == true) ApiNeedsKey.IsChecked = true; ShowApi(); };
        ApiNeedsKey.IsCheckedChanged += (_, _) => ShowApi();
        ApiNewKey.Click += (_, _) => ApiKey.Text = Settings.NewKey();
        ApiButton.Click += async (_, _) => await ToggleApiAsync();
        ApiStopSound.Click += (_, _) => _api?.StopSound();
        if (_settings.ApiAutoStart) Dispatcher.UIThread.Post(async () => await ToggleApiAsync());
    }

    internal async Task ToggleApiAsync()
    {
        ApiButton.IsEnabled = false;
        try
        {
            if (_api is { } running)
            {
                _api = null;
                await running.DisposeAsync();
                Status.Text = "The API is off.";
            }
            else if (ReadApiSettings() is { } problem) Status.Text = problem;
            else
            {
                var api = new ApiServer(_settings, _speaker, (wav, ct) => Play(wav, ct), LogRequest);
                await api.StartAsync();
                _api = api;
                Status.Text = "The API is on.";
                SaveSettings(); // The tester reads the port.
            }
        }
        catch (IOException ex) { Status.Text = $"The API could not use port {_settings.ApiPort}. Another program may have it; try a different number. ({ex.Message})"; }
        catch (Exception ex) { Status.Text = $"The API could not start. {ex.Message}"; }
        finally
        {
            ApiButton.IsEnabled = true;
            ShowApi();
        }
    }

    /// <summary>Takes what is on the page, or says what is wrong with it.</summary>
    private string? ReadApiSettings()
    {
        List<string> lists = [.. (ApiVoiceLists.Text ?? "").Split(',').Select(name => name.Trim().Trim('/')).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        foreach (var name in lists)
        {
            if (Settings.CheckRouteName(name) is { } problem) return problem;
            if (_settings.Incoming.Any(route => Settings.SameName(route.Name, name))) return $"/{name} cannot both make speech and list voices. Change one of them.";
        }
        if (!int.TryParse(ApiPort.Text, out var port) || port is < 1 or > 65535) return "The port must be a number from 1 to 65535.";
        var key = (ApiKey.Text ?? "").Trim();
        if (ApiNeedsKey.IsChecked == true && (key.Length < 8 || !key.All(c => c is > ' ' and <= '~' and not '"')))
            return "The key must be at least 8 English letters, numbers or symbols, without spaces or quotes.";
        _settings.VoiceLists = lists;
        ApiVoiceLists.Text = string.Join(", ", lists);
        _settings.ApiPort = port;
        ApiKey.Text = _settings.ApiKey = key;
        _settings.ApiNeedsKey = ApiNeedsKey.IsChecked == true;
        _settings.ApiNetwork = ApiNetwork.IsChecked == true;
        return null;
    }

    private void ShowApi()
    {
        var on = _api is not null;
        ApiButton.Content = on ? "Stop" : "Start";
        ApiLocked.IsVisible = on;
        ApiVoiceLists.IsEnabled = ApiPort.IsEnabled = ApiReach.IsEnabled = ApiNeedsKey.IsEnabled = ApiNewKey.IsEnabled = !on;
        ApiKey.IsReadOnly = on; // Still possible to copy.
        ApiAddressPanel.IsVisible = on;
        if (on) ApiAddress.Text = string.Join("\n", Addresses());
        ApiFolderRow.IsVisible = _settings.Incoming.Any(route => route.Mode is ApiMode.Save or ApiMode.PlayAndSave);
        ApiFolderText.Text = _settings.ApiSaveFolder;
        ToolTip.SetTip(ApiFolderText, _settings.ApiSaveFolder);
        ApiStopSound.IsVisible = _settings.Incoming.Any(route => route.Mode is ApiMode.Play or ApiMode.PlayAndSave);
        ApiWarning.IsVisible = ApiNetwork.IsChecked == true && ApiNeedsKey.IsChecked != true;
    }

    /// <summary>This computer's own address, then any that other devices can use.</summary>
    private List<string> Addresses()
    {
        List<string> hosts = ["localhost"];
        if (_settings.ApiNetwork)
        {
            hosts.AddRange(from network in NetworkInterface.GetAllNetworkInterfaces()
                           where network.OperationalStatus == OperationalStatus.Up
                           let properties = network.GetIPProperties()
                           where properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)
                           from address in properties.UnicastAddresses
                           where address.Address.AddressFamily == AddressFamily.InterNetwork
                           select address.Address.ToString());
        }
        return [.. hosts.Select(host => $"http://{host}:{_settings.ApiPort}")];
    }

    private string Example(IncomingRoute route) => $"curl.exe \"{Addresses()[^1]}/{route.Name}\" -H \"Content-Type: text/plain\""
        + (_settings.ApiNeedsKey ? $" -H \"Authorization: Bearer {_settings.ApiKey}\"" : "")
        + " -d \"Hello from wpiper-speak.\""
        + (route.Mode is ApiMode.File or ApiMode.Stream ? " -o speech.wav" : "");

    // Routes

    private void ShowRoutes()
    {
        IncomingList.Children.Clear();
        foreach (var route in _settings.Incoming)
        {
            var voice = route.Voice is null ? "The caller can choose the voice" : $"Always {route.Voice}";
            var what = route.Mode == ApiMode.Send ? $"Send it to {route.SendTo}" : RouteWindow.ModeNames[(int)route.Mode];
            IncomingList.Children.Add(Card("/" + route.Name, $"{what}. {voice}.",
                ("Copy address", () => CopyAsync($"{Addresses()[^1]}/{route.Name}")),
                ("Copy example", () => CopyAsync(Example(route))),
                ("Edit…", () => EditIncomingAsync(route)),
                ("Remove", () => { RemoveIncoming(route); return Task.CompletedTask; })));
        }
        OutgoingList.Children.Clear();
        foreach (var route in _settings.Outgoing)
        {
            OutgoingList.Children.Add(Card(route.Name, route.Url,
                ("Edit…", () => EditOutgoingAsync(route)),
                ("Remove", () => { RemoveOutgoing(route); return Task.CompletedTask; })));
        }
        List<string> names = [.. _settings.Outgoing.Select(route => route.Name)];
        SendChoice.IsVisible = SendTo.IsVisible = names.Count > 0;
        if (names.Count == 0 && SendChoice.IsChecked == true) PlayChoice.IsChecked = true;
        var chosen = _settings.FindOutgoing(_settings.SendTo)?.Name ?? names.FirstOrDefault();
        SendTo.ItemsSource = names;
        SendTo.SelectedItem = chosen;
        _settings.SendTo = chosen;
        ShowApi();
    }

    private static Border Card(string title, string detail, params (string Text, Func<Task> Act)[] actions)
    {
        var buttons = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var (text, act) in actions)
        {
            var button = new Button { Content = text };
            AutomationProperties.SetName(button, $"{text.TrimEnd('…')} {title}");
            button.Click += async (_, _) => await act();
            buttons.Children.Add(button);
        }
        var card = new Border
        {
            Padding = new(12),
            CornerRadius = new(4),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = detail, TextWrapping = TextWrapping.Wrap },
                    buttons,
                },
            },
        };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("SystemControlBackgroundListLowBrush"));
        return card;
    }

    private async Task EditIncomingAsync(IncomingRoute? old)
    {
        List<string> voices = [];
        try { voices = _settings.Voices(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // The top of the window says so.
        if (await new RouteWindow(_settings, old, voices).ShowDialog<IncomingRoute?>(this) is { } route) SetIncoming(old, route);
    }

    internal void SetIncoming(IncomingRoute? old, IncomingRoute route)
    {
        _settings.Incoming = old is null ? [.. _settings.Incoming, route] : [.. _settings.Incoming.Select(r => r == old ? route : r)];
        ShowRoutes();
    }

    private void RemoveIncoming(IncomingRoute route)
    {
        _settings.Incoming = [.. _settings.Incoming.Where(r => r != route)];
        ShowRoutes();
        Status.Text = $"Removed /{route.Name}.";
    }

    private async Task EditOutgoingAsync(OutgoingRoute? old)
    {
        if (await new OutgoingWindow(_settings, old).ShowDialog<OutgoingRoute?>(this) is { } route) SetOutgoing(old, route);
    }

    internal void SetOutgoing(OutgoingRoute? old, OutgoingRoute route)
    {
        _settings.Outgoing = old is null ? [.. _settings.Outgoing, route] : [.. _settings.Outgoing.Select(r => r == old ? route : r)];
        if (old is not null) // Whatever used the old name uses the new one.
        {
            _settings.Incoming = [.. _settings.Incoming.Select(r => Settings.SameName(r.SendTo, old.Name) ? r with { SendTo = route.Name } : r)];
            if (Settings.SameName(_settings.SendTo, old.Name)) _settings.SendTo = route.Name;
        }
        ShowRoutes();
    }

    internal void RemoveOutgoing(OutgoingRoute route)
    {
        if (_settings.Incoming.FirstOrDefault(r => r.Mode == ApiMode.Send && Settings.SameName(r.SendTo, route.Name)) is { } user)
        {
            Status.Text = $"/{user.Name} sends to {route.Name}. Change that first.";
            return;
        }
        _settings.Outgoing = [.. _settings.Outgoing.Where(r => r != route)];
        ShowRoutes();
        Status.Text = $"Removed {route.Name}.";
    }

    private async Task CopyAsync(string text)
    {
        if (Clipboard is null) return;
        await Clipboard.SetTextAsync(text);
        Status.Text = "Copied.";
    }

    private void LogRequest(string line) => Dispatcher.UIThread.Post(() =>
    {
        _requests.Insert(0, $"{DateTime.Now:HH:mm:ss}  {line}");
        if (_requests.Count > 30) _requests.RemoveAt(30);
    });
}
