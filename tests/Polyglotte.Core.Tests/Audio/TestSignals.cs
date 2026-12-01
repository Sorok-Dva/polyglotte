namespace Polyglotte.Core.Tests.Audio;

internal static class TestSignals
{
    /// <summary>Sinus entrelacé (même valeur sur chaque canal), Float32 ou Int16 little-endian.</summary>
    public static byte[] Sine(int sampleRate, int channels, double freq, double seconds, bool float32 = true)
    {
        var frames = (int)(sampleRate * seconds);
        var bytesPerSample = float32 ? 4 : 2;
        var buf = new byte[frames * channels * bytesPerSample];
        for (var i = 0; i < frames; i++)
        {
            var v = 0.5 * Math.Sin(2 * Math.PI * freq * i / sampleRate);
            for (var c = 0; c < channels; c++)
            {
                var off = (i * channels + c) * bytesPerSample;
                if (float32) BitConverter.TryWriteBytes(buf.AsSpan(off), (float)v);
                else BitConverter.TryWriteBytes(buf.AsSpan(off), (short)(v * 32767));
            }
        }
        return buf;
    }

    public static int ZeroCrossings(byte[] int16Mono)
    {
        var n = 0;
        var prev = BitConverter.ToInt16(int16Mono, 0);
        for (var i = 2; i + 1 < int16Mono.Length; i += 2)
        {
            var cur = BitConverter.ToInt16(int16Mono, i);
            if ((prev < 0) != (cur < 0)) n++;
            prev = cur;
        }
        return n;
    }
}
