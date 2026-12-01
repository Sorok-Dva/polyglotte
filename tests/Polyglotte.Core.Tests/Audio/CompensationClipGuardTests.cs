using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

/// <summary>
/// Garde-fou de la compensation : si plus de 1 % des échantillons d'une seconde sont écrêtés (la capture ne suivait
/// sans doute pas le volume de Discord), le gain est divisé par deux, jusqu'à 1, avec un seul avertissement.
/// </summary>
public class CompensationClipGuardTests
{
    private const int PerSecond = 1000;
    private readonly List<string> _warnings = new();

    private CompensationClipGuard Guard() => new(PerSecond, _warnings.Add);

    private static float[] Block(int length, float value) => Enumerable.Repeat(value, length).ToArray();

    [Fact]
    public void GainOne_LeavesSamplesUntouched()
    {
        var g = Guard();
        var s = Block(PerSecond, 0.9f);
        g.Process(s, 1f);
        Assert.All(s, x => Assert.Equal(0.9f, x));
        Assert.Equal(0, g.BackOffs);
    }

    [Fact]
    public void QuietSignal_KeepsTheFullGain()
    {
        var g = Guard();
        for (var i = 0; i < 5; i++)
        {
            var s = Block(PerSecond, 0.01f);
            g.Process(s, 20f);
            Assert.Equal(0.2f, s[0], 4);
        }
        Assert.Equal(0, g.BackOffs);
        Assert.Empty(_warnings);
    }

    [Fact]
    public void OnePercentOrLess_IsTolerated()
    {
        var g = Guard();
        var s = Block(PerSecond, 0.01f);
        for (var i = 0; i < 10; i++) s[i] = 0.5f; // 1 % écrêté
        g.Process(s, 4f);
        Assert.Equal(0, g.BackOffs);
    }

    [Fact]
    public void HeavyClipping_HalvesTheGainPerSecond_DownToOne_WarnsOnce()
    {
        var g = Guard();
        Assert.Equal(20f, g.Effective(20f));
        g.Process(Block(PerSecond, 0.5f), 20f); // tout écrête
        Assert.Equal(1, g.BackOffs);
        Assert.Equal(10f, g.Effective(20f));
        Assert.Single(_warnings);
        Assert.Contains("--selftest --discord-volume", _warnings[0]);

        for (var i = 0; i < 10; i++) g.Process(Block(PerSecond, 0.99f), 20f); // écrête jusqu'à ×1,25 compris
        Assert.Equal(1f, g.Effective(20f)); // plancher
        Assert.Single(_warnings);

        var s = Block(4, 0.5f);
        g.Process(s, 20f);
        Assert.All(s, x => Assert.Equal(0.5f, x)); // plus de gain : plus rien à écrêter
    }

    [Fact]
    public void BackOff_StopsOnceTheSignalNoLongerClips()
    {
        var g = Guard();
        for (var i = 0; i < 10; i++) g.Process(Block(PerSecond, 0.5f), 20f);
        Assert.Equal(1.25f, g.Effective(20f)); // 0,5 × 1,25 n'écrête plus
    }

    [Fact]
    public void Clipping_IsMeasuredOverAWholeSecond_AcrossBlocks()
    {
        var g = Guard();
        g.Process(Block(PerSecond / 2, 0.5f), 4f); // une demi-seconde écrêtée
        Assert.Equal(0, g.BackOffs);
        g.Process(Block(PerSecond / 2, 0.01f), 4f);
        Assert.Equal(1, g.BackOffs);
    }
}
