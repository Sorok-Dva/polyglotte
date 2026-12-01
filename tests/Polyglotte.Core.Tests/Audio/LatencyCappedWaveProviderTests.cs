using NAudio.Wave;
using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class LatencyCappedWaveProviderTests
{
    private static readonly WaveFormat Bus = new(AudioConstants.BusSampleRate, 16, 1);

    // Rampe d'échantillons Int16 : l'échantillon i vaut i (modulo 65536).
    private static byte[] Ramp(int startSample, int samples)
    {
        var b = new byte[samples * 2];
        for (var i = 0; i < samples; i++) BitConverter.TryWriteBytes(b.AsSpan(i * 2), (short)(startSample + i));
        return b;
    }

    [Fact]
    public void Overflow_DropsOldest_KeepsCap()
    {
        var p = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        var all = Ramp(0, 3 * 48000);
        p.AddSamples(all, 0, all.Length);

        Assert.Equal(TimeSpan.FromSeconds(1), p.Buffered);
        Assert.Equal(2 * 48000 * 2, p.DroppedBytes);
        var buf = new byte[4];
        p.Read(buf, 0, 4);
        Assert.Equal(unchecked((short)(2 * 48000)), BitConverter.ToInt16(buf, 0));
    }

    [Fact]
    public void OddReadCount_NeverSplitsASample_RingStaysAligned()
    {
        var p = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        var data = Ramp(0, 100);
        p.AddSamples(data, 0, data.Length);

        // 7 octets demandés : 3 échantillons entiers, puis un octet de silence (jamais la moitié d'un échantillon).
        var odd = new byte[7];
        Assert.Equal(7, p.Read(odd, 0, 7));
        for (var i = 0; i < 3; i++) Assert.Equal((short)i, BitConverter.ToInt16(odd, i * 2));
        Assert.Equal(0, odd[6]);
        Assert.Equal(TimeSpan.FromSeconds(97.0 / 48000), p.Buffered);

        // La lecture suivante repart sur une frontière d'échantillon.
        var next = new byte[8];
        p.Read(next, 0, 8);
        for (var i = 0; i < 4; i++) Assert.Equal((short)(3 + i), BitConverter.ToInt16(next, i * 2));
    }

    [Fact]
    public void Overflow_AcrossSeveralAdds_KeepsNewestInOrder()
    {
        var p = new LatencyCappedWaveProvider(Bus, TimeSpan.FromMilliseconds(10)); // 480 échantillons
        for (var i = 0; i < 10; i++) { var c = Ramp(i * 200, 200); p.AddSamples(c, 0, c.Length); }
        var buf = new byte[480 * 2];
        Assert.Equal(buf.Length, p.Read(buf, 0, buf.Length));
        for (var i = 0; i < 480; i++) Assert.Equal((short)(2000 - 480 + i), BitConverter.ToInt16(buf, i * 2));
    }

    [Fact]
    public void EmptyRead_ReturnsSilenceOfRequestedLength()
    {
        var p = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        var buf = Enumerable.Repeat((byte)0xAA, 100).ToArray();
        Assert.Equal(100, p.Read(buf, 0, 100));
        Assert.All(buf, x => Assert.Equal(0, x));
    }

    [Fact]
    public void PartialData_ThenSilence_AndNeverMoreThanRequested()
    {
        var p = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        p.AddSamples(new byte[] { 1, 1, 1, 1 }, 0, 4);
        var buf = Enumerable.Repeat((byte)0xAA, 10).ToArray();
        Assert.Equal(8, p.Read(buf, 1, 8));
        Assert.Equal(0xAA, buf[0]);
        Assert.Equal(0xAA, buf[9]);
        Assert.Equal(new byte[] { 1, 1, 1, 1, 0, 0, 0, 0 }, buf.Skip(1).Take(8).ToArray());
        Assert.Equal(TimeSpan.Zero, p.Buffered);
    }

    [Fact]
    public void Clear_EmptiesBuffer()
    {
        var p = new LatencyCappedWaveProvider(Bus, TimeSpan.FromSeconds(1));
        p.AddSamples(new byte[100], 0, 100);
        p.Clear();
        Assert.Equal(TimeSpan.Zero, p.Buffered);
    }

    [Fact]
    public void Overflow_PreservesBlockAlignment()
    {
        // 16000 o/s ; 4375 ticks = 437,5 µs = 7 octets : capacité impaire vs BlockAlign 2.
        var fmt = new WaveFormat(8000, 16, 1);
        var p = new LatencyCappedWaveProvider(fmt, TimeSpan.FromTicks(4375));
        var data = Ramp(0, 50);
        p.AddSamples(data, 0, data.Length);
        p.AddSamples(Ramp(50, 3), 0, 6);

        var buf = new byte[20];
        p.Read(buf, 0, 20);
        // Capacité arrondie à 6 octets (3 échantillons) : les 3 derniers, alignés.
        Assert.Equal((short)50, BitConverter.ToInt16(buf, 0));
        Assert.Equal((short)52, BitConverter.ToInt16(buf, 4));
        Assert.Equal(0, buf[6]);
        Assert.Equal(0, p.DroppedBytes % 2);
    }

    [Fact]
    public void ConcurrentAddAndRead_NoExceptionsAndCapHolds()
    {
        var cap = TimeSpan.FromMilliseconds(100);
        var p = new LatencyCappedWaveProvider(Bus, cap);
        using var stop = new CancellationTokenSource();
        var errors = new List<Exception>();
        void Run(Action a) => new Thread(() => { try { a(); } catch (Exception e) { lock (errors) errors.Add(e); } }) { IsBackground = true }.Start();

        var writers = 0;
        for (var t = 0; t < 2; t++)
        {
            Interlocked.Increment(ref writers);
            Run(() =>
            {
                try
                {
                    var chunk = Ramp(0, 777);
                    while (!stop.IsCancellationRequested) p.AddSamples(chunk, 0, chunk.Length);
                }
                finally { Interlocked.Decrement(ref writers); }
            });
        }
        var readerDone = new ManualResetEventSlim();
        Run(() =>
        {
            try
            {
                var buf = new byte[960];
                while (!stop.IsCancellationRequested)
                {
                    Assert.Equal(960, p.Read(buf, 0, 960));
                    Assert.True(p.Buffered <= cap);
                }
            }
            finally { readerDone.Set(); }
        });

        Thread.Sleep(300);
        stop.Cancel();
        Assert.True(readerDone.Wait(5000));
        SpinWait.SpinUntil(() => Volatile.Read(ref writers) == 0, 5000);
        Assert.Empty(errors);
        Assert.True(p.Buffered <= cap);
    }
}
