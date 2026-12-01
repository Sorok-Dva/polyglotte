using System.Runtime.InteropServices;

namespace Polyglotte.Core.Audio;

public static class Levels
{
    /// <summary>Niveau RMS en dBFS d'un buffer Int16 LE mono ; -∞ sur du silence pur.</summary>
    public static double RmsDbfs(ReadOnlySpan<byte> int16Mono)
    {
        var samples = MemoryMarshal.Cast<byte, short>(int16Mono[..(int16Mono.Length & ~1)]);
        if (samples.IsEmpty) return double.NegativeInfinity;
        double sum = 0;
        foreach (var s in samples) sum += (double)s * s;
        if (sum == 0) return double.NegativeInfinity;
        return 20 * Math.Log10(Math.Sqrt(sum / samples.Length) / 32768.0);
    }
}
