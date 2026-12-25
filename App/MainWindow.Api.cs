using System.Collections.ObjectModel;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Threading;

namespace WPiperSpeak;

/// <summary>The API page.</summary>
internal sealed partial class MainWindow
{
    private readonly ObservableCollection<string> _requests = [];
    private ApiServer? _api;

    private void SetUpApi()
    {
        ApiModes.SelectedIndex = (int)_settings.ApiMode;
        ApiRoute.Text = _settings.ApiRoute;
        ApiPort.Text = _settings.ApiPort.ToString();
        (_settings.ApiNetwork ? ApiNetwork : ApiLocal).IsChecked = true;
        ApiNeedsKey.IsChecked = _settings.ApiNeedsKey;
        ApiKey.Text = _settings.ApiKey;
        ApiAutoStart.IsChecked = _settings.ApiAutoStart;
        ApiLog.ItemsSource = _requests;
        ShowApi();

        // These two take effect at once; the rest are read when the API starts.
        ApiModes.SelectionChanged += (_, _) => { _settings.ApiMode = (ApiMode)ApiModes.SelectedIndex; ShowApi(); };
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
        ApiCopyAddress.Click += async (_, _) => await CopyAsync(Addresses()[^1]);
        ApiCopyExample.Click += async (_, _) => await CopyAsync(Example());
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
        var route = (ApiRoute.Text ?? "").Trim().Trim('/');
        if (route.Length == 0 || route.Split('/').Any(part => part is "" or "." or "..") || !route.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/'))
            return "The route name can have English letters, numbers, - _ . and / in it, such as speak or my-home/say.";
        if (!int.TryParse(ApiPort.Text, out var port) || port is < 1 or > 65535) return "The port must be a number from 1 to 65535.";
        var key = (ApiKey.Text ?? "").Trim();
        if (ApiNeedsKey.IsChecked == true && (key.Length < 8 || !key.All(c => c is > ' ' and <= '~' and not '"')))
            return "The key must be at least 8 English letters, numbers or symbols, without spaces or quotes.";
        ApiRoute.Text = _settings.ApiRoute = route;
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
        ApiRoute.IsEnabled = ApiPort.IsEnabled = ApiReach.IsEnabled = ApiNeedsKey.IsEnabled = ApiNewKey.IsEnabled = !on;
        ApiKey.IsReadOnly = on; // Still possible to copy.
        ApiAddressPanel.IsVisible = on;
        if (on) ApiAddress.Text = string.Join("\n", Addresses());
        ApiFolderLabel.IsVisible = ApiFolderRow.IsVisible = _settings.ApiMode is ApiMode.Save or ApiMode.PlayAndSave;
        ApiFolderText.Text = _settings.ApiSaveFolder;
        ToolTip.SetTip(ApiFolderText, _settings.ApiSaveFolder);
        ApiStopSound.IsVisible = _settings.ApiMode is ApiMode.Play or ApiMode.PlayAndSave;
        ApiWarning.IsVisible = ApiNetwork.IsChecked == true && ApiNeedsKey.IsChecked != true;
    }

    /// <summary>This computer's own address for the API, then any that other devices can use.</summary>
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
        return [.. hosts.Select(host => $"http://{host}:{_settings.ApiPort}/{_settings.ApiRoute}")];
    }

    private string Example() => $"curl.exe \"{Addresses()[^1]}\" -H \"Content-Type: text/plain\""
        + (_settings.ApiNeedsKey ? $" -H \"Authorization: Bearer {_settings.ApiKey}\"" : "")
        + " -d \"Hello from wpiper-speak.\""
        + (_settings.ApiMode is ApiMode.File or ApiMode.Stream ? " -o speech.wav" : "");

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
