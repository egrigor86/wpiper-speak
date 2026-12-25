namespace WPiperSpeak;

/// <summary>Text in, a WAV file or phonemes out. Keeps the last voice loaded. Does one thing at a time, as espeak-ng must.</summary>
internal sealed class Speaker : IDisposable
{
    private readonly Lock _lock = new();
    private Voice? _voice;
    private (string Model, DateTime Changed) _loaded;

    public byte[] Speak(string model, string text, CancellationToken ct = default)
    {
        lock (_lock)
        {
            var settings = VoiceSettings.Load(model + ".json");
            var sentences = PhonemizerFor(settings).Sentences(text);
            ct.ThrowIfCancellationRequested();
            var wanted = (model, File.GetLastWriteTimeUtc(model));
            if (_voice is null || _loaded != wanted)
            {
                _voice?.Dispose();
                _voice = null;
                _voice = new Voice(model);
                _loaded = wanted;
            }
            return Wav.From(_voice.Speak(sentences, settings, ct), settings.SampleRate);
        }
    }

    /// <summary>One line for each line of text that is not empty, with | between sentences.</summary>
    public string Phonemes(string model, string text)
    {
        lock (_lock)
        {
            var phonemizer = PhonemizerFor(VoiceSettings.Load(model + ".json"));
            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(line => string.Join("|", phonemizer.Sentences(line)));
            return string.Join("\n", lines) + "\n";
        }
    }

    private static Phonemizer PhonemizerFor(VoiceSettings settings) =>
        new(Path.Combine(AppContext.BaseDirectory, "espeak-ng-data"), settings.EspeakVoice);

    public void Dispose() => _voice?.Dispose();
}
