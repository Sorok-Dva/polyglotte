using System.Collections.Concurrent;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Tests;

public class SerialPosterTests
{
    [Fact]
    public void Actions_RunInPostingOrder_OneAtATime()
    {
        var poster = new SerialPoster();
        var order = new ConcurrentQueue<int>();
        var running = 0;
        var overlap = false;
        using var done = new CountdownEvent(200);
        for (var i = 0; i < 200; i++)
        {
            var n = i;
            poster.Post(() =>
            {
                if (Interlocked.Increment(ref running) != 1) overlap = true;
                order.Enqueue(n);
                Interlocked.Decrement(ref running);
                done.Signal();
            });
        }
        Assert.True(done.Wait(TimeSpan.FromSeconds(5)));
        Assert.Equal(Enumerable.Range(0, 200), order);
        Assert.False(overlap);
    }

    [Fact]
    public void Post_NeverRunsTheActionOnTheCallerThread()
    {
        var poster = new SerialPoster();
        using var ran = new ManualResetEventSlim(false);
        var thread = 0;
        poster.Post(() => { thread = Environment.CurrentManagedThreadId; ran.Set(); });
        Assert.True(ran.Wait(TimeSpan.FromSeconds(5)));
        Assert.NotEqual(Environment.CurrentManagedThreadId, thread);
    }

    [Fact]
    public void AFailingAction_DoesNotStopTheNextOnes()
    {
        var poster = new SerialPoster();
        using var ran = new ManualResetEventSlim(false);
        poster.Post(() => throw new InvalidOperationException("boom"));
        poster.Post(ran.Set);
        Assert.True(ran.Wait(TimeSpan.FromSeconds(5)));
    }
}
