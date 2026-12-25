using System.Runtime.InteropServices;

namespace WPiperSpeak;

/// <summary>Plays a WAV file made by <see cref="Wav"/> through Windows' default speakers.</summary>
internal static partial class Player
{
    private const uint Async = 1, NoDefault = 2, Memory = 4;

    /// <summary>Finishes when the sound does. Cancelling stops it.</summary>
    public static async Task PlayAsync(byte[] wav, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Playing sound needs Windows.");
        if (waveOutGetNumDevs() == 0) throw new InvalidOperationException("Windows has no speakers or headphones to play through.");
        var length = TimeSpan.FromSeconds((wav.Length - 44.0) / BitConverter.ToInt32(wav, 28));
        var sound = Marshal.AllocHGlobal(wav.Length); // Must stay put until the sound ends.
        try
        {
            Marshal.Copy(wav, 0, sound, wav.Length);
            if (!PlaySound(sound, 0, Async | NoDefault | Memory)) throw new InvalidOperationException("Windows could not play the sound.");
            await Task.Delay(length + TimeSpan.FromMilliseconds(300), ct);
        }
        finally
        {
            PlaySound(0, 0, 0);
            Marshal.FreeHGlobal(sound);
        }
    }

    [LibraryImport("winmm", EntryPoint = "PlaySoundW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);

    [LibraryImport("winmm")]
    private static partial uint waveOutGetNumDevs();
}
