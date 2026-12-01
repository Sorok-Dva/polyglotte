using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class SampleConversionTests
{
    private static byte[] Int16(params short[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++) BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), samples[i]);
        return bytes;
    }

    [Fact]
    public void Int16ToFloat_ScalesAndAppliesVolume()
    {
        var dest = new float[4];
        var n = SampleConversion.Int16ToFloat(Int16(0, 16384, -32768, 32767), dest, 0.5f);
        Assert.Equal(4, n);
        Assert.Equal(0f, dest[0]);
        Assert.Equal(0.25f, dest[1], 4);
        Assert.Equal(-0.5f, dest[2], 4);
        Assert.Equal(0.5f, dest[3], 3);
    }

    [Fact]
    public void Int16ToFloat_StopsAtTheShorterBuffer_AndIgnoresAnOddByte()
    {
        var dest = new float[2];
        Assert.Equal(2, SampleConversion.Int16ToFloat(Int16(1, 2, 3), dest, 1f));
        Assert.Equal(1, SampleConversion.Int16ToFloat(new byte[3], new float[8], 1f));
    }

    [Fact]
    public void Float32ToFloat_AppliesVolume()
    {
        var src = new byte[8];
        BitConverter.TryWriteBytes(src.AsSpan(0), 0.5f);
        BitConverter.TryWriteBytes(src.AsSpan(4), -1f);
        var dest = new float[2];
        Assert.Equal(2, SampleConversion.Float32ToFloat(src, dest, 0.5f));
        Assert.Equal(0.25f, dest[0]);
        Assert.Equal(-0.5f, dest[1]);
    }
}
