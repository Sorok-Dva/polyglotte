using NAudio.Wave;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Modes;

namespace Polyglotte.Core.Tests.Audio;

public class ModeSwitchProviderTests
{
    private static readonly WaveFormat Bus = new(AudioConstants.BusSampleRate, 16, 1);

    private static (LatencyCappedWaveProvider tr, LatencyCappedWaveProvider di, ModeSwitchProvider sw) Make()
    {
        var tr = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        var di = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        return (tr, di, new ModeSwitchProvider(tr, di));
    }

    private static void Fill(LatencyCappedWaveProvider p, byte v, int n = 100) =>
        p.AddSamples(Enumerable.Repeat(v, n).ToArray(), 0, n);

    [Fact]
    public void Translate_NeverOutputsDirectBytes()
    {
        var (tr, di, sw) = Make();
        Fill(di, 0x7F, 200);
        Fill(tr, 0x01, 100);
        sw.Mode = VoiceMode.Translate;
        // Le changement de mode vide les deux tampons : on remplit après.
        Fill(di, 0x7F, 200);
        Fill(tr, 0x01, 100);

        var buf = new byte[300];
        Assert.Equal(300, sw.Read(buf, 0, 300));
        Assert.All(buf.Take(100), x => Assert.Equal(0x01, x));
        Assert.All(buf.Skip(100), x => Assert.Equal(0, x));
    }

    [Fact]
    public void Direct_ReadsDirectOnly()
    {
        var (tr, di, sw) = Make();
        sw.Mode = VoiceMode.Direct;
        Fill(di, 0x7F, 100);
        Fill(tr, 0x01, 100);
        var buf = new byte[100];
        sw.Read(buf, 0, 100);
        Assert.All(buf, x => Assert.Equal(0x7F, x));
        Assert.Equal(TimeSpan.FromSeconds(100.0 / Bus.AverageBytesPerSecond), tr.Buffered); // translated intact
    }

    [Fact]
    public void Mute_OutputsZeros_EvenWithData()
    {
        var (tr, di, sw) = Make();
        sw.Mode = VoiceMode.Mute;
        Fill(di, 0x7F);
        Fill(tr, 0x01);
        var buf = Enumerable.Repeat((byte)0xAA, 100).ToArray();
        Assert.Equal(100, sw.Read(buf, 0, 100));
        Assert.All(buf, x => Assert.Equal(0, x));
        Assert.True(tr.Buffered > TimeSpan.Zero); // Mute ne vide rien
    }

    [Fact]
    public void SwitchToTranslate_ClearsDirect()
    {
        var (tr, di, sw) = Make();
        sw.Mode = VoiceMode.Direct;
        Fill(di, 0x7F);
        sw.Mode = VoiceMode.Translate;
        Assert.Equal(TimeSpan.Zero, di.Buffered);
    }

    [Fact]
    public void SwitchFromDirect_DiscardsStaleTranslated()
    {
        var (tr, di, sw) = Make();
        sw.Mode = VoiceMode.Direct;
        Fill(tr, 0x01);
        sw.Mode = VoiceMode.Translate;
        var buf = new byte[100];
        sw.Read(buf, 0, 100);
        Assert.All(buf, x => Assert.Equal(0, x));
    }

    [Fact]
    public void ModeSwitch_RejectsMismatchedFormats()
    {
        var a = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        var b = new LatencyCappedWaveProvider(new WaveFormat(24000, 16, 1), TimeSpan.FromSeconds(1));
        Assert.Throws<ArgumentException>(() => new ModeSwitchProvider(a, b));
    }
}
