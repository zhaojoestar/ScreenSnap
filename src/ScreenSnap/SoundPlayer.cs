namespace ScreenSnap;

public class SoundPlayer
{
    private string? _wavPath;

    public void PlayShutter()
    {
        try
        {
            var path = GetWavFilePath();
            NativeMethods.PlaySound(path, IntPtr.Zero,
                NativeMethods.SND_ASYNC | NativeMethods.SND_FILENAME);
        }
        catch { /* best-effort, sound is non-critical */ }
    }

    private string GetWavFilePath()
    {
        // Always regenerate to pick up changes during development
        _wavPath = Path.Combine(Path.GetTempPath(), "screensnap_shutter.wav");
        File.WriteAllBytes(_wavPath, GenerateClickSound());
        return _wavPath;
    }

    private static byte[] GenerateClickSound()
    {
        const int sampleRate = 44100;
        const int durationMs = 400;
        const int numSamples = sampleRate * durationMs / 1000;

        var dataSize = numSamples * 2;
        var wav = new byte[44 + dataSize];

        // RIFF header
        wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
        var fileSize = 36 + dataSize;
        BitConverter.TryWriteBytes(wav.AsSpan(4), fileSize);
        wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';

        // fmt chunk — PCM 44100 Hz 16-bit mono
        wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);  // PCM
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);  // mono
        BitConverter.TryWriteBytes(wav.AsSpan(24), sampleRate);
        BitConverter.TryWriteBytes(wav.AsSpan(28), sampleRate * 2);
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)2);  // block align
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16); // bits per sample

        // data chunk
        wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
        BitConverter.TryWriteBytes(wav.AsSpan(40), dataSize);

        // Dual-tone "click" — 1200Hz + 600Hz, 80% volume, fast decay
        for (int i = 0; i < numSamples; i++)
        {
            var t = (double)i / numSamples;
            var envelope = Math.Exp(-t * 12.0); // exponential decay, still audible at end
            var sample = Math.Sin(2 * Math.PI * 1200 * t) * 0.6
                       + Math.Sin(2 * Math.PI * 600 * t) * 0.4;
            var value = (short)(sample * envelope * 26000);
            var offset = 44 + i * 2;
            BitConverter.TryWriteBytes(wav.AsSpan(offset), value);
        }

        return wav;
    }
}
