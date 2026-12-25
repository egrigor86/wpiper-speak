using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace WPiperSpeak;

internal enum SpeechAction { Play, Save, PlayAndSave }

/// <summary>What the API does with the speech it is asked for.</summary>
internal enum ApiMode { File, Stream, Play, Save, PlayAndSave }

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

    public int ApiPort { get; set; } = 8036;
    public bool ApiNetwork { get; set; }
    public string ApiRoute { get; set; } = "speak";
    public ApiMode ApiMode { get; set; }
    /// <summary>What callers must send, if <see cref="ApiNeedsKey"/>.</summary>
    public string ApiKey { get; set; } = NewKey();
    public bool ApiNeedsKey { get; set; }
    public bool ApiAutoStart { get; set; }
    public string ApiSaveFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "wpiper-speak");

    public static string NewKey() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>The names of the voices in the folder that have both of their files.</summary>
    public List<string> Voices() => VoiceFolder is null ? [] : [.. Directory.EnumerateFiles(VoiceFolder, "*.onnx")
        .Where(f => File.Exists(f + ".json")).Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The chosen voice if it is still there, or the first.</summary>
    public string? PickVoice(List<string> names) => names.Find(n => n == Voice) ?? names.FirstOrDefault();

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
            if (json["api"] is { } api)
            {
                settings.ApiPort = (int?)api["port"] ?? settings.ApiPort;
                settings.ApiNetwork = (bool?)api["network"] ?? false;
                settings.ApiRoute = (string?)api["route"] ?? settings.ApiRoute;
                settings.ApiMode = Enum.TryParse<ApiMode>((string?)api["mode"], out var mode) && Enum.IsDefined(mode) ? mode : default;
                settings.ApiKey = (string?)api["key"] ?? settings.ApiKey;
                settings.ApiNeedsKey = (bool?)api["needsKey"] ?? settings.ApiNetwork;
                settings.ApiAutoStart = (bool?)api["autoStart"] ?? false;
                settings.ApiSaveFolder = (string?)api["saveFolder"] ?? settings.ApiSaveFolder;
            }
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
            ["api"] = new JsonObject
            {
                ["port"] = ApiPort,
                ["network"] = ApiNetwork,
                ["route"] = ApiRoute,
                ["mode"] = ApiMode.ToString(),
                ["key"] = ApiKey,
                ["needsKey"] = ApiNeedsKey,
                ["autoStart"] = ApiAutoStart,
                ["saveFolder"] = ApiSaveFolder,
            },
        }.ToJsonString());
    }
}
