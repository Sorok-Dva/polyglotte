using System.Collections.Concurrent;
using Polyglotte.Platform.Mac.Audio;

namespace Polyglotte.Platform.Mac.Tests;

public class CaptureQueueTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static unsafe void Push(CaptureQueue queue, float[] samples, int channels, double rate)
    {
        fixed (float* p = samples) queue.Push(p, samples.Length / channels, channels, rate);
    }

    [Fact]
    public void Blocks_AreDeliveredInOrder_WithTheirFormat_OnTheQueueThread()
    {
        var received = new BlockingCollection<(float[] Samples, int Channels, double Rate, int Thread)>();
        using var queue = new CaptureQueue("test", (s, c, r) => received.Add((s.ToArray(), c, r, Environment.CurrentManagedThreadId)));

        Push(queue, [1f, 2f, 3f, 4f], 2, 48000);
        Push(queue, [5f], 1, 44100);

        Assert.True(received.TryTake(out var first, Timeout));
        Assert.True(received.TryTake(out var second, Timeout));
        Assert.Equal([1f, 2f, 3f, 4f], first.Samples);
        Assert.Equal(2, first.Channels);
        Assert.Equal(48000, first.Rate);
        Assert.Equal([5f], second.Samples);
        Assert.Equal(1, second.Channels);
        Assert.Equal(44100, second.Rate);
        Assert.NotEqual(Environment.CurrentManagedThreadId, first.Thread);
    }

    [Fact]
    public void SourceBuffer_CanBeReusedRightAfterPush()
    {
        var received = new BlockingCollection<float[]>();
        using var queue = new CaptureQueue("test", (s, _, _) => received.Add(s.ToArray()));
        var buffer = new[] { 1f, 2f };
        Push(queue, buffer, 1, 16000);
        buffer[0] = 99f; // le rappel natif ne garde jamais le tampon : la file a copié
        Assert.True(received.TryTake(out var block, Timeout));
        Assert.Equal([1f, 2f], block);
    }

    [Fact]
    public unsafe void InvalidBlocks_AreIgnored()
    {
        var count = 0;
        using var queue = new CaptureQueue("test", (_, _, _) => Interlocked.Increment(ref count));
        var samples = new[] { 1f, 2f };
        fixed (float* p = samples)
        {
            queue.Push(null, 1, 1, 48000);
            queue.Push(p, 0, 1, 48000);
            queue.Push(p, 1, 0, 48000);
            queue.Push(p, 1, 1, 0);
            queue.Push(p, 1, 1, double.NaN);
        }
        Thread.Sleep(100);
        Assert.Equal(0, Volatile.Read(ref count));
    }

    [Fact]
    public void FullQueue_DropsAndCounts_InsteadOfGrowing()
    {
        using var release = new ManualResetEventSlim(false);
        using var queue = new CaptureQueue("test", (_, _, _) => release.Wait(Timeout));
        for (var i = 0; i < 1000; i++) Push(queue, [0f], 1, 48000);
        Assert.InRange(queue.Dropped, 1000 - 401, 1000 - 399); // 400 en file, au plus un en cours de traitement
        release.Set();
    }

    [Fact]
    public void ConsumerException_DoesNotStopTheQueue()
    {
        var received = new BlockingCollection<float>();
        using var queue = new CaptureQueue("test", (s, _, _) =>
        {
            if (s.Span[0] < 0) throw new InvalidOperationException("boom");
            received.Add(s.Span[0]);
        });
        Push(queue, [-1f], 1, 48000);
        Push(queue, [7f], 1, 48000);
        Assert.True(received.TryTake(out var value, Timeout));
        Assert.Equal(7f, value);
    }

    [Fact]
    public void AfterDispose_NothingIsDeliveredAnyMore()
    {
        var count = 0;
        var queue = new CaptureQueue("test", (_, _, _) => Interlocked.Increment(ref count));
        queue.Dispose();
        Push(queue, [1f], 1, 48000);
        Thread.Sleep(100);
        Assert.Equal(0, Volatile.Read(ref count));
    }
}
