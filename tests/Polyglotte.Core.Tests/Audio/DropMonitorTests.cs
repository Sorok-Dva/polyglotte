using NAudio.Wave;
using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class DropMonitorTests
{
    private static readonly WaveFormat Bus = new(48000, 16, 1); // 96 octets par ms

    [Fact]
    public void NothingDropped_ReturnsZero()
    {
        var buffer = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        var monitor = new DropMonitor(buffer);
        buffer.AddSamples(new byte[96 * 500], 0, 96 * 500);
        Assert.Equal(TimeSpan.Zero, monitor.TakeDropped());
    }

    [Fact]
    public void ReportsOnlyNewDrops_InMilliseconds()
    {
        var buffer = new LatencyCappedWaveProvider(Bus, TimeSpan.FromMilliseconds(400));
        var monitor = new DropMonitor(buffer);

        buffer.AddSamples(new byte[96 * 1000], 0, 96 * 1000); // 1 s dans un plafond de 400 ms : 600 ms jetées
        Assert.Equal(TimeSpan.FromMilliseconds(600), monitor.TakeDropped());
        Assert.Equal(TimeSpan.Zero, monitor.TakeDropped()); // déjà signalé

        buffer.AddSamples(new byte[96 * 250], 0, 96 * 250); // tampon plein : 250 ms de plus jetées
        Assert.Equal(TimeSpan.FromMilliseconds(250), monitor.TakeDropped());
    }

    [Fact]
    public void ClearIsNotADrop()
    {
        var buffer = new LatencyCappedWaveProvider(Bus, TimeSpan.FromMilliseconds(400));
        var monitor = new DropMonitor(buffer);
        buffer.AddSamples(new byte[96 * 300], 0, 96 * 300);
        buffer.Clear(); // changement de mode : vidage voulu
        Assert.Equal(TimeSpan.Zero, monitor.TakeDropped());
    }
}
