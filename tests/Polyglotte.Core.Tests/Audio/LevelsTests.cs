using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class LevelsTests
{
    [Fact]
    public void RmsDbfs_FullScaleSquare_IsZero()
    {
        var buf = new byte[2000];
        for (var i = 0; i < buf.Length; i += 2)
            BitConverter.TryWriteBytes(buf.AsSpan(i), (short)((i / 2) % 2 == 0 ? 32767 : -32767));
        Assert.InRange(Levels.RmsDbfs(buf), -0.1, 0.1);
    }

    [Fact]
    public void RmsDbfs_Silence_IsNegativeInfinity() =>
        Assert.Equal(double.NegativeInfinity, Levels.RmsDbfs(new byte[640]));
}
