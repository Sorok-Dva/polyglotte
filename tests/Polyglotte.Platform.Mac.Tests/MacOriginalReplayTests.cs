using System.Runtime.InteropServices;
using Polyglotte.Platform.Mac.Audio;

namespace Polyglotte.Platform.Mac.Tests;

/// <summary>Relecture des voix originales (macOS) : format des échantillons envoyés au casque (sans bibliothèque native).</summary>
public class MacOriginalReplayTests
{
    private static float[] Floats(byte[] bytes) => MemoryMarshal.Cast<byte, float>(bytes).ToArray();

    [Fact]
    public void StereoAndMono_AreKeptAsIs()
    {
        float[] stereo = [0.1f, -0.2f, 0.3f, -0.4f];
        Assert.Equal(stereo, Floats(MacOriginalReplay.ToReplayBytes(stereo, 2)));
        float[] mono = [0.5f, -0.5f];
        Assert.Equal(mono, Floats(MacOriginalReplay.ToReplayBytes(mono, 1)));
    }

    [Fact]
    public void MoreThanTwoChannels_KeepsTheFirstTwo()
    {
        float[] quad = [1f, 2f, 3f, 4f, 5f, 6f, 7f, 8f];
        Assert.Equal([1f, 2f, 5f, 6f], Floats(MacOriginalReplay.ToReplayBytes(quad, 4)));
    }
}
