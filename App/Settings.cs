using System.Text.Json.Nodes;

namespace WPiperSpeak;

internal enum SpeechAction { Play, Save, PlayAndSave }

/// <summary>What the window remembers between runs. The text is not kept.</summary>
internal sealed class Settings(string path)
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "wpiper-speak", "settings.json");

    public string? VoiceFolder { get; set; }
    public string? Voice { get; set; }
    public SpeechAction Action { get; set; }
    public bool Sidebar { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;

    public static Settings Load(string path)
    {
        var settings = new Settings(path);
        try
        {
            if (!File.Exists(path)) return settings;
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            settings.VoiceFolder = (string?)json["voiceFolder"];
            settings.Voice = (string?)json["voice"];
            settings.Action = Enum.TryParse<SpeechAction>((string?)json["action"], out var action) && Enum.IsDefined(action) ? action : default;
            settings.Sidebar = (bool?)json["sidebar"] ?? true;
            settings.MinimizeToTray = (bool?)json["minimizeToTray"] ?? true;
            return settings;
        }
        catch (Exception) { return new Settings(path); } // A damaged file must not stop the window opening.
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, new JsonObject
        {
            ["voiceFolder"] = VoiceFolder,
            ["voice"] = Voice,
            ["action"] = Action.ToString(),
            ["sidebar"] = Sidebar,
            ["minimizeToTray"] = MinimizeToTray,
        }.ToJsonString());
    }
}
