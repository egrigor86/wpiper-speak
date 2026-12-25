using System.Buffers.Binary;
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
    private readonly InferenceSession _session;

    public Voice(string model)
    {
        // Windows has an older onnxruntime.dll of its own; once this one is loaded, it is the one used.
        if (OperatingSystem.IsWindows()) NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll"));
        OrtEnv.Instance().DisableTelemetryEvents();
        _session = new InferenceSession(model);
    }

    /// <summary>One sentence at a time, as voices are trained. All but the first begin with a short pause.</summary>
    public IEnumerable<float[]> Speak(IEnumerable<string> sentences, VoiceSettings settings, CancellationToken ct)
    {
        var pause = 0;
        foreach (var sentence in sentences.Where(s => !string.IsNullOrWhiteSpace(s)))
        {
            ct.ThrowIfCancellationRequested();
            var ids = settings.Encode(sentence);
            List<NamedOnnxValue> inputs =
            [
                NamedOnnxValue.CreateFromTensor("input", new DenseTensor<long>(ids, [1, ids.Length])),
                NamedOnnxValue.CreateFromTensor("input_lengths", new DenseTensor<long>(new long[] { ids.Length }, [1])),
                NamedOnnxValue.CreateFromTensor("scales", new DenseTensor<float>(new[] { settings.Noise, settings.Length, settings.NoiseW }, [3])),
            ];
            if (settings.Speakers > 1) inputs.Add(NamedOnnxValue.CreateFromTensor("sid", new DenseTensor<long>(new long[] { 0 }, [1])));
            float[] audio;
            using (var results = _session.Run(inputs)) audio = [.. new float[pause], .. results[0].AsEnumerable<float>()];
            yield return audio;
            pause = settings.SampleRate / 5;
        }
        if (pause == 0) throw new NothingToSayException();
    }

    public void Dispose() => _session.Dispose();
}

internal sealed class NothingToSayException() : Exception("There is nothing to say.");

internal static class Wav
{
    /// <summary>16-bit mono, as loud as it can be without distortion.</summary>
    public static byte[] From(float[] audio, int rate) => [.. Header(rate, (uint)audio.Length * 2), .. Samples(audio, Gain(audio))];

    public static bool Is(ReadOnlySpan<byte> file) => file.Length > 44 && file.StartsWith("RIFF"u8) && file[8..].StartsWith("WAVE"u8);

    /// <summary>Corrects the lengths in a WAV file that was streamed, which said the most there could be.</summary>
    public static void FixLengths(byte[] wav)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), (uint)wav.Length - 8);
        for (long at = 12; at + 8 <= wav.Length;)
        {
            var chunk = wav.AsSpan((int)at);
            long length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]), room = wav.Length - at - 8;
            if (length > room) BinaryPrimitives.WriteUInt32LittleEndian(chunk[4..], (uint)(length = room));
            at += 8 + length + length % 2;
        }
    }

    public static float Gain(float[] audio) => short.MaxValue / Math.Max(0.01f, audio.Max(Math.Abs));

    public static byte[] Samples(float[] audio, float gain)
    {
        var bytes = new byte[audio.Length * 2];
        for (var i = 0; i < audio.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)(audio[i] * gain));
        return bytes;
    }

    /// <param name="length">Bytes of sound, or null if not known yet: then it says the most there can be, as other streaming programs do.</param>
    public static byte[] Header(int rate, uint? length)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write("RIFF"u8);
        writer.Write(length + 36 ?? uint.MaxValue);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1); // PCM
        writer.Write((short)1); // Mono
        writer.Write(rate);
        writer.Write(rate * 2);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(length ?? uint.MaxValue - 36);
        writer.Flush();
        return file.ToArray();
    }
}
