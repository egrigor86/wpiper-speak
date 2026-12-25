using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace WPiperSpeak;

/// <summary>What the .onnx.json file beside a Piper voice says about it.</summary>
internal sealed record VoiceSettings(string EspeakVoice, int SampleRate, int Speakers, float Noise, float Length, float NoiseW, Dictionary<string, long[]> Ids)
{
    public static VoiceSettings Load(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"{path} is missing. A Piper voice is two files: .onnx and .onnx.json.");
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        if ((string?)json["phoneme_type"] is { } type and not "espeak") throw new NotSupportedException($"This voice uses '{type}' phonemes; only espeak is supported.");
        if (json["phoneme_id_map"] is not JsonObject map || (string?)json["espeak"]?["voice"] is not { } espeak || (int?)json["audio"]?["sample_rate"] is not { } rate)
            throw new FormatException($"{path} is not a Piper voice's settings file.");
        var inference = json["inference"];
        return new(espeak, rate, (int?)json["num_speakers"] ?? 1,
            (float?)inference?["noise_scale"] ?? 0.667f, (float?)inference?["length_scale"] ?? 1f, (float?)inference?["noise_w"] ?? 0.8f,
            map.ToDictionary(p => p.Key, p => p.Value!.AsArray().Select(n => (long)n!).ToArray()));
    }

    /// <summary>Piper's encoding: start, padding, each phoneme followed by padding, end.</summary>
    public long[] Encode(string phonemes)
    {
        var pad = Ids["_"];
        List<long> ids = [.. Ids["^"], .. pad];
        foreach (var rune in phonemes.EnumerateRunes())
        {
            if (Ids.TryGetValue(rune.ToString(), out var id)) ids.AddRange([.. id, .. pad]);
        }
        ids.AddRange(Ids["$"]);
        return [.. ids];
    }
}

internal sealed class Voice : IDisposable
{
    private readonly VoiceSettings _settings;
    private readonly InferenceSession _session;

    public Voice(string model, VoiceSettings settings)
    {
        _settings = settings;
        // Windows has an older onnxruntime.dll of its own; once this one is loaded, it is the one used.
        if (OperatingSystem.IsWindows()) NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll"));
        OrtEnv.Instance().DisableTelemetryEvents();
        _session = new InferenceSession(model);
    }

    /// <summary>One sentence at a time, as voices are trained, with a short pause between.</summary>
    public float[] Speak(IEnumerable<string> sentences)
    {
        var audio = new List<float>();
        foreach (var sentence in sentences.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            if (audio.Count > 0) audio.AddRange(new float[_settings.SampleRate / 5]);
            var ids = _settings.Encode(sentence);
            List<NamedOnnxValue> inputs =
            [
                NamedOnnxValue.CreateFromTensor("input", new DenseTensor<long>(ids, [1, ids.Length])),
                NamedOnnxValue.CreateFromTensor("input_lengths", new DenseTensor<long>(new long[] { ids.Length }, [1])),
                NamedOnnxValue.CreateFromTensor("scales", new DenseTensor<float>(new[] { _settings.Noise, _settings.Length, _settings.NoiseW }, [3])),
            ];
            if (_settings.Speakers > 1) inputs.Add(NamedOnnxValue.CreateFromTensor("sid", new DenseTensor<long>(new long[] { 0 }, [1])));
            using var results = _session.Run(inputs);
            audio.AddRange(results[0].AsEnumerable<float>());
        }
        return audio.Count > 0 ? [.. audio] : throw new ArgumentException("There is nothing to say.");
    }

    public void Dispose() => _session.Dispose();
}

internal static class Wav
{
    /// <summary>16-bit mono, as loud as it can be without distortion.</summary>
    public static byte[] From(float[] audio, int rate)
    {
        var scale = short.MaxValue / Math.Max(0.01f, audio.Max(Math.Abs));
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(36 + audio.Length * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // Mono
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(audio.Length * 2);
        foreach (var sample in audio) writer.Write((short)(sample * scale));
        writer.Flush();
        return file.ToArray();
    }
}
