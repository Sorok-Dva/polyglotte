using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Tests.Audio;

public class SpeechTailTests
{
    private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(AudioConstants.FrameMs);

    private sealed class Harness
    {
        public FakeTimeProvider Time { get; } = new();
        public List<byte[]> Sent { get; } = new();
        public SpeechTail Tail { get; }

        public Harness(int silenceMs = 500, int stallMs = 300) =>
            Tail = new SpeechTail(
                new SpeechTailOptions(TimeSpan.FromMilliseconds(silenceMs), TimeSpan.FromMilliseconds(stallMs)),
                Time, Sent.Add);
    }

    [Fact]
    public void AfterSpeech_SendsZeroFramesInRealTime_ThenStops()
    {
        var h = new Harness(silenceMs: 500);
        h.Tail.Speech();
        h.Tail.SpeechEnded();

        Assert.Single(h.Sent); // la première trame part tout de suite
        Assert.True(h.Tail.IsFlushing);
        for (var i = 2; i <= 5; i++)
        {
            h.Time.Advance(Frame);
            Assert.Equal(i, h.Sent.Count);
        }
        Assert.False(h.Tail.IsFlushing);

        h.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(5, h.Sent.Count);
        Assert.All(h.Sent, f =>
        {
            Assert.Equal(AudioConstants.InputFrameBytes, f.Length);
            Assert.All(f, b => Assert.Equal(0, b));
        });
        Assert.Equal(5, h.Sent.Distinct().Count()); // un tableau par trame : la voie en prend possession
    }

    [Fact]
    public void SpeechResuming_CancelsTheTail()
    {
        var h = new Harness(silenceMs: 1000);
        h.Tail.Speech();
        h.Tail.SpeechEnded();
        h.Time.Advance(Frame);
        Assert.Equal(2, h.Sent.Count);

        h.Tail.Speech();
        Assert.False(h.Tail.IsFlushing);
        h.Time.Advance(Frame * 2); // < délai d'arrêt du flux : rien
        Assert.Equal(2, h.Sent.Count);

        // La nouvelle phrase a sa propre queue, complète.
        h.Tail.SpeechEnded();
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(12, h.Sent.Count);
    }

    [Fact]
    public void NoSpeechSinceTheLastTail_SendsNothing()
    {
        var h = new Harness();
        h.Tail.SpeechEnded();
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Empty(h.Sent);

        h.Tail.Speech();
        h.Tail.SpeechEnded();
        h.Time.Advance(TimeSpan.FromSeconds(2));
        h.Tail.SpeechEnded(); // la porte ne se referme pas deux fois pour la même parole
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(5, h.Sent.Count);
    }

    [Fact]
    public void SourceStopsDelivering_TailStartsAfterTheStallDelay()
    {
        // Discord ne livre aucune trame quand il se tait : la porte ne voit jamais la fin de la parole.
        var h = new Harness(silenceMs: 300, stallMs: 300);
        h.Tail.Speech();
        h.Time.Advance(TimeSpan.FromMilliseconds(299));
        Assert.Empty(h.Sent);
        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Single(h.Sent);
        h.Time.Advance(Frame * 5);
        Assert.Equal(3, h.Sent.Count);

        h.Tail.SpeechEnded(); // fermeture tardive de la porte : déjà vidé
        h.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(3, h.Sent.Count);
    }

    [Fact]
    public void RegularSpeechFrames_KeepTheStallWatchQuiet()
    {
        var h = new Harness(stallMs: 300);
        for (var i = 0; i < 20; i++)
        {
            h.Tail.Speech();
            h.Time.Advance(Frame * 2);
        }
        Assert.Empty(h.Sent);
        Assert.False(h.Tail.IsFlushing);
    }

    [Fact]
    public void ZeroSilence_SendsNothing()
    {
        var h = new Harness(silenceMs: 0);
        h.Tail.Speech();
        h.Tail.SpeechEnded();
        Assert.Empty(h.Sent);
    }

    [Fact]
    public void Cancel_StopsTheTailAndForgetsTheSpeech()
    {
        var h = new Harness(silenceMs: 1000);
        h.Tail.Speech();
        h.Tail.SpeechEnded();
        h.Tail.Cancel();
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Single(h.Sent);

        h.Tail.Speech();
        h.Tail.Cancel();
        h.Time.Advance(TimeSpan.FromSeconds(2)); // ni queue sur arrêt du flux, ni à la fermeture de la porte
        h.Tail.SpeechEnded();
        Assert.Single(h.Sent);
    }

    [Fact]
    public void Dispose_StopsEverything()
    {
        var h = new Harness(silenceMs: 1000);
        h.Tail.Speech();
        h.Tail.SpeechEnded();
        h.Tail.Dispose();
        h.Time.Advance(TimeSpan.FromSeconds(2));
        h.Tail.Speech();
        h.Tail.SpeechEnded();
        h.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.Single(h.Sent);
    }

    [Fact]
    public void Options_RejectNegativeSilenceAndNonPositiveStall()
    {
        var time = new FakeTimeProvider();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SpeechTail(new SpeechTailOptions(TimeSpan.FromMilliseconds(-1), TimeSpan.FromMilliseconds(300)), time, _ => { }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SpeechTail(new SpeechTailOptions(TimeSpan.FromSeconds(1), TimeSpan.Zero), time, _ => { }));
    }

    /// <summary>Horloge factice qui garde chaque minuterie créée, pour rejouer un rappel déjà parti (course réelle).</summary>
    private sealed class RecordingTimeProvider(FakeTimeProvider inner) : TimeProvider
    {
        public List<(TimerCallback Callback, object? State, TimeSpan Due)> Created { get; } = new();
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();
        public override long GetTimestamp() => inner.GetTimestamp();
        public override long TimestampFrequency => inner.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Created.Add((callback, state, dueTime));
            return inner.CreateTimer(callback, state, dueTime, period);
        }
    }

    [Fact]
    public void StaleStallCallback_AfterNewSpeech_DoesNotStartATail()
    {
        // Le rappel d'arrêt du flux est parti (thread du pool) juste avant une nouvelle trame de parole qui l'a réarmé.
        var fake = new FakeTimeProvider();
        var time = new RecordingTimeProvider(fake);
        var sent = new List<byte[]>();
        using var tail = new SpeechTail(new SpeechTailOptions(TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(300)), time, sent.Add);
        var stale = Assert.Single(time.Created); // minuterie d'arrêt du flux, réarmée à chaque trame de parole
        tail.Speech();
        fake.Advance(Frame);
        tail.Speech();

        stale.Callback(stale.State);
        Assert.Empty(sent);
        Assert.False(tail.IsFlushing);
    }

    [Fact]
    public void StaleFrameCallback_FromACancelledTail_DoesNotSendIntoTheNextOne()
    {
        var fake = new FakeTimeProvider();
        var time = new RecordingTimeProvider(fake);
        var sent = new List<byte[]>();
        using var tail = new SpeechTail(new SpeechTailOptions(TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(300)), time, sent.Add);
        tail.Speech();
        tail.SpeechEnded(); // 1 trame
        var stale = time.Created.Last(t => t.Due == Frame);
        tail.Speech();       // annulée
        tail.SpeechEnded();  // nouvelle queue : 1 trame
        Assert.Equal(2, sent.Count);

        stale.Callback(stale.State);
        Assert.Equal(2, sent.Count);
        fake.Advance(Frame * 10);
        Assert.Equal(6, sent.Count); // 1 + 5 : la nouvelle queue reste complète, sans trame de trop
    }

    /// <summary>Minuteries en avance sur les horodatages (Windows : ~15,6 ms face au Stopwatch). Échéances ≤ 2 × avance intactes.</summary>
    private sealed class EarlyTimerTimeProvider(FakeTimeProvider inner, TimeSpan early) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();
        public override long GetTimestamp() => inner.GetTimestamp();
        public override long TimestampFrequency => inner.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new EarlyTimer(inner.CreateTimer(callback, state, Shorten(dueTime), period), Shorten);

        private TimeSpan Shorten(TimeSpan due) => due > early * 2 && due != Timeout.InfiniteTimeSpan ? due - early : due;

        private sealed class EarlyTimer(ITimer timer, Func<TimeSpan, TimeSpan> shorten) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(shorten(dueTime), period);
            public void Dispose() => timer.Dispose();
            public ValueTask DisposeAsync() => timer.DisposeAsync();
        }
    }

    [Fact]
    public void StallTimerFiringEarly_StillStartsTheTail()
    {
        // Voie entrante : Discord se tait, plus aucune trame ; seule la minuterie d'arrêt du flux lance la queue.
        var fake = new FakeTimeProvider();
        var sent = new List<byte[]>();
        using var tail = new SpeechTail(new SpeechTailOptions(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(300)),
            new EarlyTimerTimeProvider(fake, TimeSpan.FromMilliseconds(16)), sent.Add);
        tail.Speech();
        fake.Advance(TimeSpan.FromMilliseconds(284)); // la minuterie part à 284 ms, 16 ms trop tôt
        Assert.Empty(sent);
        fake.Advance(TimeSpan.FromMilliseconds(16)); // réarmée pour le reste
        Assert.Single(sent);
        Assert.True(tail.IsFlushing);
    }
}
