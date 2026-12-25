using Avalonia.Controls;

namespace WPiperSpeak;

/// <summary>Adds or changes an incoming route. Closes with it, or with null.</summary>
internal sealed partial class RouteWindow : Window
{
    /// <summary>In the order of <see cref="ApiMode"/>.</summary>
    public static readonly string[] ModeNames =
    [
        "Send back the finished audio file", "Stream the audio as it is made", "Play it on this computer",
        "Save it on this computer", "Play and save it on this computer", "Send it to an outgoing route",
    ];

    private const string AnyVoice = "Let the caller choose";

    public RouteWindow() : this(new Settings(""), null, []) { } // For the XAML compiler.

    public RouteWindow(Settings settings, IncomingRoute? old, List<string> voices)
    {
        InitializeComponent();
        Icon = App.LoadIcon();
        RouteName.Text = old?.Name;
        Mode.ItemsSource = ModeNames;
        Mode.SelectionChanged += (_, _) => SendTo.IsVisible = SendToLabel.IsVisible = Mode.SelectedIndex == (int)ApiMode.Send;
        Mode.SelectedIndex = (int)(old?.Mode ?? ApiMode.File);
        List<string> outgoing = [.. settings.Outgoing.Select(route => route.Name)];
        SendTo.ItemsSource = outgoing;
        SendTo.SelectedItem = settings.FindOutgoing(old?.SendTo)?.Name ?? outgoing.FirstOrDefault();
        SendTo.IsVisible = SendToLabel.IsVisible = Mode.SelectedIndex == (int)ApiMode.Send;
        if (old?.Voice is { } gone && !voices.Contains(gone)) voices = [.. voices, gone]; // Kept until another is picked.
        Voice.ItemsSource = new[] { AnyVoice }.Concat(voices).ToList();
        Voice.SelectedIndex = old?.Voice is { } voice ? voices.IndexOf(voice) + 1 : 0;
        Cancel.Click += (_, _) => Close(null);
        Ok.Click += (_, _) =>
        {
            var name = (RouteName.Text ?? "").Trim().Trim('/');
            var mode = (ApiMode)Mode.SelectedIndex;
            var problem = Settings.CheckRouteName(name)
                ?? (settings.Incoming.Any(route => route != old && Settings.SameName(route.Name, name)) ? $"There is already a route called {name}."
                    : settings.VoiceLists.Any(list => Settings.SameName(list, name)) ? $"/{name} lists the voices. Pick another name, or change that under Connection."
                    : mode == ApiMode.Send && SendTo.SelectedItem is null ? "Add an outgoing route first, so there is somewhere to send it." : null);
            Problem.Text = problem;
            Problem.IsVisible = problem is not null;
            if (problem is null) Close(new IncomingRoute(name, mode, Voice.SelectedIndex > 0 ? (string)Voice.SelectedItem! : null, mode == ApiMode.Send ? (string)SendTo.SelectedItem! : null));
        };
    }
}
