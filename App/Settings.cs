using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace WPiperSpeak;

internal enum SpeechAction { Play, Save, PlayAndSave, Send }

/// <summary>What the API does with the speech it is asked for.</summary>
internal enum ApiMode { File, Stream, Play, Save, PlayAndSave, Send }

/// <summary>An address other programs can ask for speech at.</summary>
/// <param name="Voice">Always this voice, or null to let the caller choose.</param>
/// <param name="SendTo">The name of an outgoing route, for <see cref="ApiMode.Send"/>.</param>
internal sealed record IncomingRoute(string Name, ApiMode Mode = ApiMode.File, string? Voice = null, string? SendTo = null);

/// <summary>Somewhere else that speech can be sent.</summary>
internal sealed record OutgoingRoute(string Name, string Url, string? Key = null);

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
    // Replaced, never changed, because the API reads them from other threads.
    public IReadOnlyList<IncomingRoute> Incoming { get; set; } = [new("speak")];
    public IReadOnlyList<OutgoingRoute> Outgoing { get; set; } = [];
    /// <summary>Addresses that list the voices.</summary>
    public IReadOnlyList<string> VoiceLists { get; set; } = ["voices", "profiles"];
    /// <summary>The outgoing route chosen on the Speak page.</summary>
    public string? SendTo { get; set; }
    /// <summary>What callers must send, if <see cref="ApiNeedsKey"/>.</summary>
    public string ApiKey { get; set; } = NewKey();
    public bool ApiNeedsKey { get; set; }
    public bool ApiAutoStart { get; set; }
    public string ApiSaveFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "wpiper-speak");

    public static bool SameName(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public OutgoingRoute? FindOutgoing(string? name) => Outgoing.FirstOrDefault(route => SameName(route.Name, name));

    /// <summary>What is wrong with a route name, or null.</summary>
    public static string? CheckRouteName(string name) =>
        name.Length is 0 or > 100 || name.Split('/').Any(part => part is "" or "." or "..") || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/')
            ? "A route name can have English letters, numbers, - _ . and / in it, such as speak or my-home/say." : null;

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
            settings.SendTo = (string?)json["sendTo"];
            settings.Sidebar = (bool?)json["sidebar"] ?? true;
            settings.MinimizeToTray = (bool?)json["minimizeToTray"] ?? true;
            if (json["api"] is { } api)
            {
                settings.ApiPort = (int?)api["port"] ?? settings.ApiPort;
                settings.ApiNetwork = (bool?)api["network"] ?? false;
                if (api["incoming"] is JsonArray incoming)
                    settings.Incoming = [.. incoming.Select(r => new IncomingRoute((string)r!["name"]!, Mode(r["mode"]), (string?)r["voice"], (string?)r["sendTo"]))];
                else if ((string?)api["route"] is { } only) settings.Incoming = [new(only, Mode(api["mode"]))]; // From version 0.3, which had one.
                if (api["outgoing"] is JsonArray outgoing)
                    settings.Outgoing = [.. outgoing.Select(r => new OutgoingRoute((string)r!["name"]!, (string)r["url"]!, (string?)r["key"]))];
                if (api["voiceLists"] is JsonArray lists) settings.VoiceLists = [.. lists.Select(name => (string)name!)];
                settings.ApiKey = (string?)api["key"] ?? settings.ApiKey;
                settings.ApiNeedsKey = (bool?)api["needsKey"] ?? settings.ApiNetwork;
                settings.ApiAutoStart = (bool?)api["autoStart"] ?? false;
                settings.ApiSaveFolder = (string?)api["saveFolder"] ?? settings.ApiSaveFolder;
            }
            return settings;
        }
        catch (Exception) { return new Settings(path); } // A damaged file must not stop the window opening.
    }

    private static ApiMode Mode(JsonNode? json) => Enum.TryParse<ApiMode>((string?)json, out var mode) && Enum.IsDefined(mode) ? mode : default;

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, new JsonObject
        {
            ["voiceFolder"] = VoiceFolder,
            ["voice"] = Voice,
            ["action"] = Action.ToString(),
            ["sendTo"] = SendTo,
            ["sidebar"] = Sidebar,
            ["minimizeToTray"] = MinimizeToTray,
            ["api"] = new JsonObject
            {
                ["port"] = ApiPort,
                ["network"] = ApiNetwork,
                ["incoming"] = new JsonArray([.. Incoming.Select(r => new JsonObject { ["name"] = r.Name, ["mode"] = r.Mode.ToString(), ["voice"] = r.Voice, ["sendTo"] = r.SendTo })]),
                ["outgoing"] = new JsonArray([.. Outgoing.Select(r => new JsonObject { ["name"] = r.Name, ["url"] = r.Url, ["key"] = r.Key })]),
                ["voiceLists"] = new JsonArray([.. VoiceLists.Select(name => (JsonNode)name)]),
                ["key"] = ApiKey,
                ["needsKey"] = ApiNeedsKey,
                ["autoStart"] = ApiAutoStart,
                ["saveFolder"] = ApiSaveFolder,
            },
        }.ToJsonString());
    }
}
