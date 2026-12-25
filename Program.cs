// Speaks text with a Piper voice. Copyright (C) 2026 the wpiper-speak authors.
// This program is free software under the GNU General Public License, version 3 or later; see LICENSE.
using System.Diagnostics;
using System.Text;

namespace WPiperSpeak;

internal static class Program
{
    private const string WindowProgram = "wpiper-speak-gui";
    public const string TesterProgram = "wpiper-speak-tester";

    private const string Usage = "Usage: wpiper-speak --model voice.onnx [--out file.wav] [--phonemes]\n"
        + "Reads UTF-8 text from standard input and writes a WAV file to --out, or to standard output.\n"
        + "--phonemes writes each line's phonemes instead, for checking pronunciation.\n"
        + "Without any options, opens the window.";

    [STAThread]
    private static int Main(string[] args)
    {
        var program = Path.GetFileNameWithoutExtension(Environment.ProcessPath);
        if (program == WindowProgram) return App.Run(args);
        if (program == TesterProgram) return App.RunTester(args);
        // Started by hand, not by another program that is about to send text.
        if (args.Length == 0 && !Console.IsInputRedirected)
        {
            var window = Path.Combine(AppContext.BaseDirectory, WindowProgram + ".exe");
            if (!File.Exists(window)) return Fail(Usage, 2);
            Process.Start(new ProcessStartInfo(window) { UseShellExecute = true })?.Dispose();
            return 0;
        }
        return CommandLine(args);
    }

    private static int CommandLine(string[] args)
    {
        string? model = null, output = null;
        var phonemesOnly = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--model" && i + 1 < args.Length) model = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) output = args[++i];
            else if (args[i] == "--phonemes") phonemesOnly = true;
            else return Fail(Usage, 2);
        }
        if (model is null) return Fail(Usage, 2);

        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            var text = input.ReadToEnd();
            using var speaker = new Speaker();
            var result = phonemesOnly ? Encoding.UTF8.GetBytes(speaker.Phonemes(model, text)) : speaker.Speak(model, text);
            if (output is not null) File.WriteAllBytes(output, result);
            else
            {
                using var stdout = Console.OpenStandardOutput();
                stdout.Write(result);
            }
            return 0;
        }
        catch (Exception ex)
        {
            return Fail(Explain(ex), 1);
        }
    }

    public static string Explain(Exception ex) => ex is DllNotFoundException
        ? "A Windows component is missing. Install it with: winget install Microsoft.VCRedist.2015+.x64\n" + ex.Message
        : ex.Message;

    private static int Fail(string message, int code)
    {
        Console.Error.WriteLine(message);
        return code;
    }
}
