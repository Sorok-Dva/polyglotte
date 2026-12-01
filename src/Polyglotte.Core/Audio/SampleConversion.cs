namespace Polyglotte.Core.Audio;

/// <summary>
/// Conversions d'échantillons vers float32 avec volume, sans allocation (rappel de rendu temps réel de macOS).
/// </summary>
public static class SampleConversion
{
    /// <summary>PCM 16 bits LE → float × volume ; renvoie le nombre d'échantillons écrits (borné par les deux tampons).</summary>
    public static int Int16ToFloat(ReadOnlySpan<byte> pcm16, Span<float> destination, float volume)
    {
        var n = Math.Min(pcm16.Length / 2, destination.Length);
        var scale = volume / 32768f;
        for (var i = 0; i < n; i++)
            destination[i] = (short)(pcm16[2 * i] | (pcm16[2 * i + 1] << 8)) * scale;
        return n;
    }

    /// <summary>float32 LE → float × volume ; renvoie le nombre d'échantillons écrits.</summary>
    public static int Float32ToFloat(ReadOnlySpan<byte> pcm32, Span<float> destination, float volume)
    {
        var n = Math.Min(pcm32.Length / 4, destination.Length);
        for (var i = 0; i < n; i++)
            destination[i] = BitConverter.ToSingle(pcm32.Slice(4 * i, 4)) * volume;
        return n;
    }
}
