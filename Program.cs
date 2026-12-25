// Speaks text with a Piper voice. Copyright (C) 2026 the wpiper-speak authors.
// This program is free software under the GNU General Public License, version 3 or later; see LICENSE.
using System.Text;
using WPiperSpeak;

const string usage = "Usage: wpiper-speak --model voice.onnx [--out file.wav] [--phonemes]\n"
    + "Reads UTF-8 text from standard input and writes a WAV file to --out, or to standard output.\n"
    + "--phonemes writes each line's phonemes instead, for checking pronunciation.";

string? model = null, output = null;
var phonemesOnly = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--model" && i + 1 < args.Length) model = args[++i];
    else if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
    else if (args[i] == "--phonemes") phonemesOnly = true;
    else return Fail(usage, 2);
}
if (model is null) return Fail(usage, 2);

try
{
    using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
    var text = input.ReadToEnd();
    var settings = VoiceSettings.Load(model + ".json");
    var phonemizer = new Phonemizer(Path.Combine(AppContext.BaseDirectory, "espeak-ng-data"), settings.EspeakVoice);
    byte[] result;
    if (phonemesOnly)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => string.Join("|", phonemizer.Sentences(line)));
        result = Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n");
    }
    else
    {
        using var voice = new Voice(model, settings);
        result = Wav.From(voice.Speak(phonemizer.Sentences(text)), settings.SampleRate);
    }
    if (output is not null) File.WriteAllBytes(output, result);
    else
    {
        using var stdout = Console.OpenStandardOutput();
        stdout.Write(result);
    }
    return 0;
}
catch (DllNotFoundException ex)
{
    return Fail("A Windows component is missing. Install it with: winget install Microsoft.VCRedist.2015+.x64\n" + ex.Message, 1);
}
catch (Exception ex)
{
    return Fail(ex.Message, 1);
}

static int Fail(string message, int code)
{
    Console.Error.WriteLine(message);
    return code;
}
