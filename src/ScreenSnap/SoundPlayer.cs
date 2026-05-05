namespace ScreenSnap;

public class SoundPlayer
{
    private string? _wavPath;

    public void PlayShutter()
    {
        try
        {
            var path = GetWavFilePath();
            // Play from file — much more reliable than SND_MEMORY
            NativeMethods.PlaySound(path, IntPtr.Zero,
                NativeMethods.SND_ASYNC | NativeMethods.SND_FILENAME);
        }
        catch { /* best-effort */ }
    }

    private string GetWavFilePath()
    {
        if (_wavPath is not null && File.Exists(_wavPath))
            return _wavPath;

        _wavPath = Path.Combine(Path.GetTempPath(), "screensnap_shutter.wav");
        File.WriteAllBytes(_wavPath, GenerateClickSound());
        return _wavPath;
    }

    private static byte[] GenerateClickSound()
    {
        const int sampleRate = 44100;
        const int durationMs = 120;
        const int numSamples = sampleRate * durationMs / 1000;
        var rand = new Random(42);

        var dataSize = numSamples * 2;
        var wav = new byte[44 + dataSize];

        // RIFF header
        wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
        var fileSize = 36 + dataSize;
        BitConverter.TryWriteBytes(wav.AsSpan(4), fileSize);
        wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';

        // fmt chunk
        wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);
        BitConverter.TryWriteBytes(wav.AsSpan(24), sampleRate);
        BitConverter.TryWriteBytes(wav.AsSpan(28), sampleRate * 2);
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)2);
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16);

        // data chunk
        wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
        BitConverter.TryWriteBytes(wav.AsSpan(40), dataSize);

        for (int i = 0; i < numSamples; i++)
        {
            var t = (double)i / numSamples;
            var envelope = t < 0.02 ? t / 0.02 : Math.Exp(-t * 20.0);
            var sample = (rand.NextDouble() * 2 - 1) * 0.3
                         + Math.Sin(2 * Math.PI * 2000 * t) * 0.5
                         + Math.Sin(2 * Math.PI * 400 * t) * 0.2;
            var value = (short)(sample * envelope * 16000);
            var offset = 44 + i * 2;
            BitConverter.TryWriteBytes(wav.AsSpan(offset), value);
        }

        return wav;
    }
}
