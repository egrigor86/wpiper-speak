using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace WPiperSpeak;

/// <summary>Turns text into phonemes with espeak-ng, exactly as Piper does (its espeakbridge.c and phonemize_espeak.py).</summary>
internal sealed partial class Phonemizer
{
    private const int Synchronous = 2, DetectEncoding = 0, Ipa = 2;
    private const int SentenceEnd = 0x80000;

    private static bool _started;

    /// <summary>espeak-ng has one language at a time for the whole program, so only the newest Phonemizer may be used.</summary>
    public Phonemizer(string dataFolder, string voice)
    {
        // espeak-ng ends the whole program if its data is missing, without saying why.
        if (!File.Exists(Path.Combine(dataFolder, "phontab"))) throw new FileNotFoundException($"The language data is missing from {dataFolder}.");
        if (!_started && espeak_Initialize(Synchronous, 0, dataFolder, 0) < 0) throw new InvalidOperationException("espeak-ng did not start.");
        _started = true;
        // Voices go by file name, so a language code such as en-gb may need looking up.
        if (espeak_SetVoiceByName(voice) != 0
            && (VoiceForLanguage(dataFolder, voice) is not { } other || espeak_SetVoiceByName(other) != 0))
            throw new NotSupportedException($"espeak-ng has no language called '{voice}'.");
    }

    private static string? VoiceForLanguage(string dataFolder, string code) => (
        from file in Directory.EnumerateFiles(Path.Combine(dataFolder, "lang"), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        from line in File.ReadLines(file)
        let parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        where parts.Length >= 2 && parts[0] == "language" && parts[1].Equals(code, StringComparison.OrdinalIgnoreCase)
        orderby parts.Length > 2 && int.TryParse(parts[2], out var priority) ? priority : 5
        select Path.GetFileName(file)).FirstOrDefault();

    public List<string> Sentences(string text)
    {
        var sentences = new List<string>();
        var sentence = new StringBuilder();
        var start = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            var next = start;
            while (next != 0) // Moved along by espeak-ng, one clause at a time.
            {
                var phonemes = Marshal.PtrToStringUTF8(espeak_TextToPhonemesWithTerminator(ref next, DetectEncoding, Ipa, out var terminator)) ?? "";
                sentence.Append(LanguageSwitch().Replace(phonemes, "").Normalize(NormalizationForm.FormD));
                sentence.Append((terminator & 0xFFFFF) switch
                {
                    0x80028 => ".",
                    0x82028 => "?",
                    0x8302D => "!",
                    0x41014 => ", ",
                    0x4001E => ": ",
                    0x4101E => "; ",
                    _ => "",
                });
                if ((terminator & SentenceEnd) == 0) continue;
                sentences.Add(sentence.ToString());
                sentence.Clear();
            }
        }
        finally { Marshal.FreeCoTaskMem(start); }
        if (sentence.Length > 0) sentences.Add(sentence.ToString());
        return sentences;
    }

    /// <summary>Marks such as (en) around words said in another language.</summary>
    [GeneratedRegex(@"\([^)]+\)")]
    private static partial Regex LanguageSwitch();

    [LibraryImport("espeak-ng", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int espeak_Initialize(int output, int bufferLength, string path, int options);

    [LibraryImport("espeak-ng", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int espeak_SetVoiceByName(string name);

    [LibraryImport("espeak-ng")]
    private static partial nint espeak_TextToPhonemesWithTerminator(ref nint text, int textMode, int phonemeMode, out int terminator);
}
