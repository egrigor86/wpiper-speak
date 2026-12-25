using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace WPiperSpeak;

internal sealed partial class App : Application
{
    private static EventWaitHandle? _showRequest;
    private static bool _tester;

    /// <summary>Opens the window, or brings forward the one that is already open or in the tray.</summary>
    public static int Run(string[] args)
    {
        if (OperatingSystem.IsWindows())
        {
            _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\wpiper-speak-show", out var first);
            if (!first)
            {
                AllowSetForegroundWindow(-1); // Lets the other one come to the front.
                _showRequest.Set();
                return 0;
            }
        }
        return Start(args);
    }

    public static int RunTester(string[] args)
    {
        _tester = true;
        return Start(args);
    }

    private static int Start(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args, ShutdownMode.OnMainWindowClose);

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (_tester && ApplicationLifetime is IClassicDesktopStyleApplicationLifetime alone)
            alone.MainWindow = new TesterWindow(File.Exists(Settings.DefaultPath) ? Settings.Load(Settings.DefaultPath).ApiPort : null);
        else if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(Settings.Load(Settings.DefaultPath));
            desktop.MainWindow = window;
            AddTrayIcon(window);
            if (_showRequest is not null)
                ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => Dispatcher.UIThread.Post(window.BringBack), null, Timeout.Infinite, false);
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void AddTrayIcon(MainWindow window)
    {
        var open = new NativeMenuItem("Open wpiper-speak");
        open.Click += (_, _) => window.BringBack();
        var exit = new NativeMenuItem("Exit");
        exit.Click += (_, _) => window.Close();
        var icon = new TrayIcon
        {
            Icon = LoadIcon(),
            ToolTipText = "wpiper-speak",
            Menu = new NativeMenu { Items = { open, new NativeMenuItemSeparator(), exit } },
        };
        icon.Clicked += (_, _) => window.BringBack();
        TrayIcon.SetIcons(this, [icon]);
        window.Closed += (_, _) => icon.Dispose(); // Otherwise Windows shows it until the mouse passes over.
    }

    public static WindowIcon LoadIcon()
    {
        using var file = AssetLoader.Open(new Uri("avares://wpiper-speak/App/icon.ico"));
        return new WindowIcon(file);
    }

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(int process);
}
