using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class PcmConverterTests
{
    [Fact]
    public void Convert_48kStereoFloat_To16kMono_LengthIsOneThird()
    {
        var c = new PcmConverter(new PcmFormat(48000, 2, PcmEncoding.Float32), 16000);
        var input = TestSignals.Sine(48000, 2, 1000, seconds: 1.0);
        var total = c.Convert(input).Length + c.Convert(input).Length;
        Assert.InRange(total, 2 * 32000 - 400, 2 * 32000 + 400);
    }

    [Fact]
    public void Convert_PreservesToneFrequency()
    {
        var c = new PcmConverter(new PcmFormat(48000, 2, PcmEncoding.Float32), 16000);
        var input = TestSignals.Sine(48000, 2, 1000, seconds: 1.0);
        var output = c.Convert(input).Concat(c.Convert(input)).Concat(c.Convert(input)).ToArray();
        var seconds = output.Length / 2 / 16000.0;
        var rate = TestSignals.ZeroCrossings(output) / seconds; // 1 kHz => 2000 passages/s
        Assert.InRange(rate, 2000 * 0.98, 2000 * 1.02);
    }

    [Fact]
    public void Convert_Int16_24kMono_To48k_DoublesLength()
    {
        var c = new PcmConverter(new PcmFormat(24000, 1, PcmEncoding.Int16), 48000);
        var input = TestSignals.Sine(24000, 1, 440, seconds: 1.0, float32: false);
        var total = 0;
        for (var i = 0; i < 4; i++) total += c.Convert(input).Length;
        Assert.InRange(total, 4 * input.Length * 2 * 0.99, 4 * input.Length * 2 * 1.01);
    }

    [Fact]
    public void Convert_SameRateInt16Mono_IsPassThrough()
    {
        var c = new PcmConverter(new PcmFormat(16000, 1, PcmEncoding.Int16), 16000);
        var input = TestSignals.Sine(16000, 1, 440, seconds: 0.1, float32: false);
        Assert.Equal(input, c.Convert(input));
    }

    [Fact]
    public void Convert_ClipsOutOfRangeFloat()
    {
        var c = new PcmConverter(new PcmFormat(16000, 1, PcmEncoding.Float32), 16000);
        var input = new byte[8];
        BitConverter.TryWriteBytes(input.AsSpan(0), 2.0f);
        BitConverter.TryWriteBytes(input.AsSpan(4), -2.0f);
        var output = c.Convert(input);
        Assert.Equal(short.MaxValue, BitConverter.ToInt16(output, 0));
        Assert.Equal(short.MinValue, BitConverter.ToInt16(output, 2));
    }

    private static byte[] ConvertChunked(PcmConverter c, byte[] input, int[] sizes)
    {
        var output = new List<byte>();
        var pos = 0;
        for (var k = 0; pos < input.Length; k++)
        {
            var n = Math.Min(sizes[k % sizes.Length], input.Length - pos);
            output.AddRange(c.Convert(input.AsSpan(pos, n)));
            pos += n;
        }
        return output.ToArray();
    }

    [Fact]
    public void Convert_ChunkedWithOddByteCounts_MatchesOneShot_Float32Stereo()
    {
        var fmt = new PcmFormat(48000, 2, PcmEncoding.Float32);
        var input = TestSignals.Sine(48000, 2, 1000, seconds: 0.5);
        var expected = new PcmConverter(fmt, 16000).Convert(input);
        var actual = ConvertChunked(new PcmConverter(fmt, 16000), input, [7, 1, 1000, 13, 4096, 3]);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Convert_Int16_OddByteSplit_MatchesOneShot()
    {
        var fmt = new PcmFormat(24000, 1, PcmEncoding.Int16);
        var input = TestSignals.Sine(24000, 1, 440, seconds: 0.3, float32: false);
        var expected = new PcmConverter(fmt, 48000).Convert(input);
        var actual = ConvertChunked(new PcmConverter(fmt, 48000), input, [1, 3, 5, 999]);
        Assert.Equal(expected, actual);
    }

    /// <summary>Fréquences courantes de Core Audio (macOS) : ni voix accélérée ni ralentie.</summary>
    [Theory]
    [InlineData(44100, 2, 16000)]
    [InlineData(96000, 1, 16000)]
    [InlineData(44100, 1, 48000)]
    [InlineData(96000, 2, 48000)]
    public void Convert_MacRates_PreserveDurationAndTone(int rate, int channels, int target)
    {
        var c = new PcmConverter(new PcmFormat(rate, channels, PcmEncoding.Float32), target);
        var input = TestSignals.Sine(rate, channels, 1000, seconds: 1.0);
        var output = c.Convert(input).Concat(c.Convert(input)).Concat(c.Convert(input)).ToArray();
        var seconds = output.Length / 2 / (double)target;
        Assert.InRange(seconds, 3 - 0.02, 3 + 0.001);
        var crossings = TestSignals.ZeroCrossings(output) / seconds;
        Assert.InRange(crossings, 2000 * 0.98, 2000 * 1.02);
    }
}
