using Avalonia.Controls;

namespace WPiperSpeak;

/// <summary>Adds or changes an outgoing route. Closes with it, or with null.</summary>
internal sealed partial class OutgoingWindow : Window
{
    public OutgoingWindow() : this(new Settings(""), null) { } // For the XAML compiler.

    public OutgoingWindow(Settings settings, OutgoingRoute? old)
    {
        InitializeComponent();
        Icon = App.LoadIcon();
        (RouteName.Text, Url.Text, Key.Text) = (old?.Name, old?.Url, old?.Key);
        Cancel.Click += (_, _) => Close(null);
        Ok.Click += (_, _) =>
        {
            string name = (RouteName.Text ?? "").Trim(), url = (Url.Text ?? "").Trim(), key = (Key.Text ?? "").Trim();
            var problem = name.Length == 0 ? "Give it a name."
                : settings.Outgoing.Any(route => route != old && Settings.SameName(route.Name, name)) ? $"There is already a route called {name}."
                : !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ? "The address must start with http:// or https://."
                : !key.All(c => c is > ' ' and <= '~') ? "The key can only have English letters, numbers and symbols, without spaces." : null;
            Problem.Text = problem;
            Problem.IsVisible = problem is not null;
            if (problem is null) Close(new OutgoingRoute(name, url, key.Length > 0 ? key : null));
        };
    }
}
