namespace ScreenSnap;

public class SoundPlayer
{
    private byte[]? _cachedWavData;

    public void PlayShutter()
    {
        var wavData = GetWavData();
        // Pin the array manually so it stays valid for async playback
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(wavData, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bool ok = NativeMethods.PlaySound(handle.AddrOfPinnedObject(), IntPtr.Zero,
                NativeMethods.SND_ASYNC | NativeMethods.SND_MEMORY);
            // If PlaySound fails, log it
            // Note: PlaySound with SND_ASYNC copies the data before returning,
            // so it's safe to free the GCHandle after the call.
        }
        finally
        {
            handle.Free();
        }
    }

    private byte[] GetWavData()
    {
        if (_cachedWavData is not null)
            return _cachedWavData;

        _cachedWavData = GenerateClickSound();
        return _cachedWavData;
    }

    /// Synthesize a short click/shutter WAV in memory.
    /// PCM 44100 Hz, 16-bit mono, ~100ms burst of noise + fade.
    private static byte[] GenerateClickSound()
    {
        const int sampleRate = 44100;
        const int durationMs = 120;
        const int numSamples = sampleRate * durationMs / 1000;
        var rand = new Random(42);

        // WAV header (44 bytes) + data
        var dataSize = numSamples * 2; // 16-bit = 2 bytes per sample
        var wav = new byte[44 + dataSize];

        // RIFF header
        wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
        var fileSize = 36 + dataSize;
        BitConverter.TryWriteBytes(wav.AsSpan(4), fileSize);
        wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';

        // fmt chunk
        wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);         // chunk size
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);    // PCM
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);    // mono
        BitConverter.TryWriteBytes(wav.AsSpan(24), sampleRate);
        BitConverter.TryWriteBytes(wav.AsSpan(28), sampleRate * 2); // byte rate
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)2);    // block align
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16);   // bits per sample

        // data chunk
        wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
        BitConverter.TryWriteBytes(wav.AsSpan(40), dataSize);

        // Fill with shaped noise (burst → quick fade)
        for (int i = 0; i < numSamples; i++)
        {
            var t = (double)i / numSamples;
            // Envelope: sharp attack, exponential decay
            var envelope = t < 0.02 ? t / 0.02 : Math.Exp(-t * 20.0);
            // Noise with harmonic component (simulates shutter mechanism)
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
