using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Gemini;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Tests.Fakes;

namespace Polyglotte.Core.Tests.Lanes;

public class TranslationLaneTests
{
    private static readonly GeminiSetup Setup = new("model", "en", true, "glossaire");
    private static readonly TimeSpan SafetyTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Ms = TimeSpan.FromMilliseconds(1);

    /// <summary>Trame de 100 ms (16 kHz Int16 mono) dont tous les octets valent <paramref name="id"/>.</summary>
    private static byte[] Frame(byte id) => Enumerable.Repeat(id, 3200).ToArray();

    private static byte[] Ids(FakeLiveSession s) => s.Sent.Select(f => f[0]).ToArray();

    private static async Task Safe(Task task) => await task.WaitAsync(SafetyTimeout);

    private sealed class Harness
    {
        public FakeTimeProvider Time { get; } = new();
        public FakeSessionFactory Factory { get; } = new();
        public TranslationLane Lane { get; }
        public ConcurrentQueue<LaneState> States { get; } = new();
        public ConcurrentQueue<byte[]> Audio { get; } = new();
        public ConcurrentQueue<TimeSpan> SentDurations { get; } = new();
        public ConcurrentQueue<TimeSpan> ReceivedDurations { get; } = new();
        public ConcurrentQueue<(string Text, string? Lang)> Inputs { get; } = new();
        public ConcurrentQueue<string> Outputs { get; } = new();
        public ConcurrentQueue<(long In, long Out)> Usages { get; } = new();
        public int TurnCompletes;
        public int TailSents;

        public Harness(LaneOptions? options = null, Func<FakeTimeProvider, TimeProvider>? wrapTime = null)
        {
            var time = wrapTime is null ? (TimeProvider)Time : wrapTime(Time);
            Lane = new TranslationLane(LaneId.Outbound, options ?? LaneOptions.Default(Setup), Factory.Create, time);
            Lane.StateChanged += States.Enqueue;
            Lane.AudioReceived += Audio.Enqueue;
            Lane.AudioSentDuration += SentDurations.Enqueue;
            Lane.AudioReceivedDuration += ReceivedDurations.Enqueue;
            Lane.InputTranscript += (t, l) => Inputs.Enqueue((t, l));
            Lane.OutputTranscript += Outputs.Enqueue;
            Lane.UsageReported += (i, o) => Usages.Enqueue((i, o));
            Lane.TurnComplete += () => Interlocked.Increment(ref TurnCompletes);
            Lane.TailSent += () => Interlocked.Increment(ref TailSents);
        }

        public Task Quiet() => Safe(Lane.WhenIdleForTestsAsync());

        public async Task Advance(TimeSpan d)
        {
            Time.Advance(d);
            await Quiet();
        }

        public async Task Speak(byte id)
        {
            Lane.SubmitSpeech(Frame(id));
            await Quiet();
        }

        public async Task Tail(byte id)
        {
            Lane.SubmitTail(Frame(id));
            await Quiet();
        }

        public async Task<FakeLiveSession> GoLive(byte id = 1)
        {
            await Safe(Lane.EnableAsync());
            await Speak(id);
            var s = Factory.Last;
            s.SucceedConnect();
            await Quiet();
            Assert.Equal(LaneState.Live, Lane.State);
            return s;
        }
    }

    /// <summary>
    /// Horloge dont les minuteries se déclenchent un peu en avance sur ses horodatages, comme les minuteries
    /// Windows (~15,6 ms) face au Stopwatch. Les échéances courtes (≤ 2 × avance) ne sont pas raccourcies.
    /// </summary>
    private sealed class EarlyTimerTimeProvider(FakeTimeProvider inner, TimeSpan early) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();
        public override long GetTimestamp() => inner.GetTimestamp();
        public override long TimestampFrequency => inner.TimestampFrequency;
        public override TimeZoneInfo LocalTimeZone => inner.LocalTimeZone;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            new EarlyTimer(inner.CreateTimer(callback, state, Shorten(dueTime), period), Shorten);

        private TimeSpan Shorten(TimeSpan due) => due > early * 2 ? due - early : due;

        private sealed class EarlyTimer(ITimer timer, Func<TimeSpan, TimeSpan> shorten) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(shorten(dueTime), period);
            public void Dispose() => timer.Dispose();
            public ValueTask DisposeAsync() => timer.DisposeAsync();
        }
    }

    [Fact]
    public async Task Enabled_NoSpeech_StaysIdle_NoSessionCreated()
    {
        var h = new Harness();
        Assert.Equal(LaneState.Off, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);

        await Safe(h.Lane.EnableAsync());
        await h.Advance(TimeSpan.FromMinutes(10));

        Assert.Equal(LaneState.Idle, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.Equal(0, h.Factory.Count);
        Assert.Equal(new[] { LaneState.Idle }, h.States);
    }

    [Fact]
    public async Task FirstSpeech_Connects_ThenFlushesPendingInOrder()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());

        await h.Speak(1);
        Assert.Equal(LaneState.Connecting, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.Equal(1, h.Factory.Count);
        var s = h.Factory.Last;
        Assert.Equal(Setup, s.Setup); // pas de handle pour une première session

        await h.Speak(2);
        await h.Speak(3);
        Assert.Empty(s.Sent);
        Assert.Equal(1, h.Factory.Count);

        s.SucceedConnect();
        await h.Quiet();
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.Equal(new byte[] { 1, 2, 3 }, Ids(s));

        await h.Speak(4);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Ids(s));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 4), h.SentDurations);
        Assert.Equal(new[] { LaneState.Idle, LaneState.Connecting, LaneState.Live }, h.States);
    }

    [Fact]
    public async Task IdleClose_IsHealthy()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        s1.Raise(new ResumptionUpdate("h1", true));

        await h.Advance(TimeSpan.FromMinutes(2));
        await h.Speak(2); // relance le délai d'inactivité
        Assert.Equal(new byte[] { 1, 2 }, Ids(s1));

        await h.Advance(TimeSpan.FromMinutes(5) - Ms);
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s1.IsDisposed);

        await h.Advance(Ms);
        Assert.Equal(LaneState.Idle, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.True(s1.IsDisposed);
        Assert.DoesNotContain(LaneState.Reconnecting, h.States);
        Assert.DoesNotContain(LaneState.Failed, h.States);

        // Rien ne se rouvre tout seul ; la parole suivante rouvre une session neuve.
        await h.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(1, h.Factory.Count);
        await h.Speak(3);
        Assert.Equal(2, h.Factory.Count);
        Assert.Null(h.Factory.Last.Setup!.ResumptionHandle);
        Assert.Equal(LaneState.Connecting, h.Lane.State);
    }

    [Fact]
    public async Task IdleClose_TimerFiringEarly_StillReachesIdle()
    {
        var early = TimeSpan.FromMilliseconds(2);
        var h = new Harness(wrapTime: t => new EarlyTimerTimeProvider(t, early));
        var s1 = await h.GoLive();

        await h.Advance(TimeSpan.FromMinutes(5) - early); // la minuterie part 2 ms trop tôt
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s1.IsDisposed);

        await h.Advance(early); // réarmée pour le reste
        Assert.Equal(LaneState.Idle, h.Lane.State);
        Assert.True(s1.IsDisposed);
        Assert.True(h.Lane.IsHealthy);
    }

    [Fact]
    public async Task UnexpectedClose_Reconnecting_Unhealthy_ThenLive()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        s1.Raise(new ResumptionUpdate("h1", true));
        await h.Advance(TimeSpan.FromSeconds(2));
        await h.Speak(2); // parole récente

        s1.Close("coupure réseau");
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.False(h.Lane.IsHealthy);
        Assert.Equal("coupure réseau", h.Lane.LastError);
        Assert.True(s1.IsDisposed);

        await h.Speak(3); // mise en tampon, pas de tentative supplémentaire
        Assert.Equal(1, h.Factory.Count);
        await h.Advance(TimeSpan.FromSeconds(1) - Ms);
        Assert.Equal(1, h.Factory.Count);
        await h.Advance(Ms);
        Assert.Equal(2, h.Factory.Count);
        var s2 = h.Factory.Last;
        Assert.Equal("h1", s2.Setup!.ResumptionHandle);
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.False(h.Lane.IsHealthy);

        s2.SucceedConnect();
        await h.Quiet();
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.Null(h.Lane.LastError);
        Assert.Equal(new byte[] { 3 }, Ids(s2));
        Assert.Equal(new byte[] { 1, 2 }, Ids(s1));
        Assert.Equal(
            new[] { LaneState.Idle, LaneState.Connecting, LaneState.Live, LaneState.Reconnecting, LaneState.Live },
            h.States);
    }

    [Fact]
    public async Task UnexpectedCloseWhileSilent_GoesIdle_Healthy()
    {
        var h = new Harness();
        var s1 = await h.GoLive();
        s1.Raise(new ResumptionUpdate("h1", true));
        await h.Advance(TimeSpan.FromSeconds(30));

        s1.Close();
        await h.Quiet();
        Assert.Equal(LaneState.Idle, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.True(s1.IsDisposed);

        await h.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, h.Factory.Count);

        await h.Speak(2);
        Assert.Equal(2, h.Factory.Count);
        Assert.Null(h.Factory.Last.Setup!.ResumptionHandle); // la reprise peut venir des heures plus tard
        Assert.Equal(LaneState.Connecting, h.Lane.State);
        Assert.DoesNotContain(LaneState.Reconnecting, h.States);
    }

    [Fact]
    public async Task Reconnect_UsesBackoffSchedule()
    {
        var h = new Harness();
        var s1 = await h.GoLive();
        h.Factory.DefaultMode = FakeConnect.Fail;

        s1.Close(); // t = 0, juste après la parole
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);

        double t = 0;
        var count = 1;
        foreach (var at in new[] { 1.0, 3, 8, 18, 28 })
        {
            h.Lane.SubmitSpeech(Frame(9)); // la parole ne déclenche pas de tentative en plus
            await h.Advance(TimeSpan.FromSeconds(at - t) - Ms);
            Assert.Equal(count, h.Factory.Count);
            await h.Advance(Ms);
            Assert.Equal(++count, h.Factory.Count);
            Assert.Equal(LaneState.Reconnecting, h.Lane.State);
            Assert.False(h.Lane.IsHealthy);
            t = at;
        }
        Assert.All(h.Factory.Created.Skip(1), s => Assert.True(s.IsDisposed));

        // Une reconnexion réussie remet le backoff au premier palier.
        h.Factory.DefaultMode = FakeConnect.Succeed;
        await h.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(LaneState.Live, h.Lane.State);
        await h.Speak(2);
        h.Factory.Last.Close();
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        var before = h.Factory.Count;
        await h.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(before + 1, h.Factory.Count);
    }

    [Fact]
    public async Task IdleDeadline_RacingWithSpeech_DoesNotClose()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        using var entered = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        h.Lane.OutputTranscript += _ => { entered.Set(); gate.Wait(SafetyTimeout); };

        await h.Advance(TimeSpan.FromMinutes(5) - Ms);
        s1.Raise(new OutputTranscript("bloque la boucle"));
        Assert.True(entered.Wait(SafetyTimeout));
        h.Lane.SubmitSpeech(Frame(2));  // en file derrière la commande bloquée
        h.Time.Advance(Ms);             // l'échéance d'inactivité passe derrière la parole
        gate.Set();
        await h.Quiet();

        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s1.IsDisposed);
        Assert.Equal(new byte[] { 1, 2 }, Ids(s1));
        await h.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(LaneState.Idle, h.Lane.State);
    }

    [Fact]
    public async Task GoAway_ReconnectsWithResumptionHandle()
    {
        var h = new Harness();
        var s1 = await h.GoLive();
        s1.Raise(new ResumptionUpdate("h1", true));
        s1.Raise(new ResumptionUpdate("h2", false)); // non résumable : ignoré
        s1.Raise(new ResumptionUpdate(null, true));  // sans handle : ignoré

        s1.Raise(new GoAway(TimeSpan.FromSeconds(50)));
        await h.Quiet();

        Assert.Equal(2, h.Factory.Count);
        Assert.Equal(Setup with { ResumptionHandle = "h1" }, h.Factory.Last.Setup);
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
    }

    [Fact]
    public async Task GoAway_HandoverIsMakeBeforeBreak()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        s1.Raise(new ResumptionUpdate("h1", true));
        s1.Raise(new GoAway(TimeSpan.FromSeconds(50)));
        await h.Quiet();
        var s2 = h.Factory.Last;
        Assert.NotSame(s1, s2);
        Assert.Equal("h1", s2.Setup!.ResumptionHandle);

        // Tant que la nouvelle n'est pas prête, on parle à l'ancienne.
        await h.Speak(2);
        Assert.Equal(new byte[] { 1, 2 }, Ids(s1));
        Assert.Empty(s2.Sent);

        s2.SucceedConnect();
        await h.Quiet();
        await h.Speak(3);
        Assert.Equal(new byte[] { 1, 2 }, Ids(s1));
        Assert.Equal(new byte[] { 3 }, Ids(s2));

        // L'ancienne reste relayée pendant la période de grâce, puis est fermée.
        s1.Raise(new AudioOut(new byte[12000]));
        s1.Raise(new OutputTranscript("fin de phrase"));
        await h.Quiet();
        Assert.Single(h.Audio);
        Assert.Equal(new[] { "fin de phrase" }, h.Outputs);
        Assert.False(s1.IsDisposed);

        await h.Advance(TimeSpan.FromSeconds(3));
        Assert.True(s1.IsDisposed);
        Assert.False(s2.IsDisposed);
        s1.Raise(new AudioOut(new byte[12000]));
        s1.Close();
        await h.Quiet();
        Assert.Single(h.Audio);

        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.Equal(new[] { LaneState.Idle, LaneState.Connecting, LaneState.Live }, h.States);
        Assert.Equal(2, h.Factory.Count);
    }

    [Fact]
    public async Task GoAway_HandoverFails_KeepsOldSession_RetriesFreshPerBackoff()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        s1.Raise(new ResumptionUpdate("h1", true));
        s1.Raise(new GoAway(TimeSpan.FromSeconds(50)));
        await h.Quiet();
        var s2 = h.Factory.Last;
        Assert.Equal("h1", s2.Setup!.ResumptionHandle);

        s2.FailConnect();
        await h.Quiet();
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.False(s1.IsDisposed);
        await h.Speak(2);
        Assert.Equal(new byte[] { 1, 2 }, Ids(s1));

        await h.Advance(TimeSpan.FromSeconds(1) - Ms);
        Assert.Equal(2, h.Factory.Count);
        await h.Advance(Ms);
        Assert.Equal(3, h.Factory.Count);
        var s3 = h.Factory.Last;
        Assert.Null(s3.Setup!.ResumptionHandle); // le handle a échoué : session neuve

        s3.SucceedConnect();
        await h.Quiet();
        await h.Speak(3);
        Assert.Equal(new byte[] { 3 }, Ids(s3));
        await h.Advance(TimeSpan.FromSeconds(3));
        Assert.True(s1.IsDisposed);
        Assert.Equal(new[] { LaneState.Idle, LaneState.Connecting, LaneState.Live }, h.States);
    }

    [Fact]
    public async Task GoAway_OldClosesBeforeHandover_ReconnectsNormally()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        s1.Raise(new GoAway(TimeSpan.FromSeconds(50)));
        await h.Quiet();
        h.Factory.Last.FailConnect();
        await h.Quiet();
        await h.Speak(2);

        s1.Close();
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.False(h.Lane.IsHealthy);
        await h.Speak(3); // en tampon

        await h.Advance(TimeSpan.FromSeconds(1)); // la tentative déjà planifiée
        Assert.Equal(3, h.Factory.Count);
        var s3 = h.Factory.Last;
        s3.SucceedConnect();
        await h.Quiet();
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.Equal(new byte[] { 3 }, Ids(s3));
    }

    [Fact]
    public async Task DeadLink_NoServerTrafficWhileSending_Reconnects()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        var half = TimeSpan.FromMilliseconds(500);

        // Le serveur répond jusqu'à t = 2 s, puis plus rien alors qu'on parle toutes les 0,5 s.
        for (var t = 1; t <= 9; t++)
        {
            await h.Advance(half);
            if (t <= 4) s1.Raise(new AudioOut(new byte[12000]));
            await h.Speak((byte)(t + 1));
        }
        // Dernier événement et premier envoi sans réponse à t = 2 s ; on est à t = 4,5 s.
        await h.Advance(half - Ms);
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s1.IsDisposed);

        await h.Advance(Ms); // t = 5 s : 3 s d'envois sans réponse
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.False(h.Lane.IsHealthy);
        Assert.True(s1.IsDisposed);
        // Cause journalisée : depuis quand le serveur se tait, et depuis quand on envoie sans réponse.
        Assert.Equal("le serveur ne répond plus (aucun message du serveur depuis 3,0 s, envois sans réponse depuis 3,0 s)", h.Lane.LastError);

        await h.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, h.Factory.Count);
    }

    [Fact]
    public async Task DeadLink_SilenceWithoutSending_StaysLive()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1); // une seule trame, jamais de réponse

        await h.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s1.IsDisposed);

        // Reprise de la parole après une longue période sans événement : pas de verdict immédiat.
        await h.Speak(2);
        Assert.Equal(LaneState.Live, h.Lane.State);
        await h.Advance(TimeSpan.FromSeconds(1));
        s1.Raise(new OutputTranscript("ok"));
        await h.Speak(3);
        await h.Advance(TimeSpan.FromSeconds(1));
        s1.Raise(new OutputTranscript("ok"));
        await h.Speak(4);
        await h.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s1.IsDisposed);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Ids(s1));
    }

    [Fact]
    public async Task DeadLink_AfterLongSilence_DetectedFromNewBurst()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1); // trame sans réponse, puis silence
        await h.Advance(TimeSpan.FromMinutes(1));

        // Le lien est mort : on reparle en continu, rien ne revient. Verdict 3 s après la reprise, pas avant.
        for (var t = 0; t < 6; t++) // envois à reprise + 0 ; 0,5 ; … ; 2,5 s
        {
            if (t > 0) await h.Advance(TimeSpan.FromMilliseconds(500));
            await h.Speak((byte)(t + 2));
        }
        await h.Advance(TimeSpan.FromMilliseconds(500) - Ms);
        Assert.Equal(LaneState.Live, h.Lane.State);
        await h.Advance(Ms); // reprise + 3 s
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        // Aucun événement depuis l'ouverture de la session (il y a 63 s) ; rafale commencée il y a 3 s.
        Assert.Equal("le serveur ne répond plus (aucun message du serveur depuis 63,0 s, envois sans réponse depuis 3,0 s)", h.Lane.LastError);
        Assert.StartsWith(TranslationLane.DeadLinkMessage, h.Lane.LastError);
        Assert.True(s1.IsDisposed);
    }

    [Fact]
    public async Task SendHang_TreatedAsLinkLost()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        s1.HangSends = true;

        h.Lane.SubmitSpeech(Frame(2));
        await Safe(s1.SendHung);
        h.Time.Advance(TimeSpan.FromSeconds(2) - Ms);
        Assert.Equal(LaneState.Live, h.Lane.State);

        h.Time.Advance(Ms); // délai d'envoi écoulé : la boucle se libère
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.False(h.Lane.IsHealthy);
        Assert.True(s1.IsDisposed);
        Assert.Equal(TranslationLane.SendStalledMessage, h.Lane.LastError);

        await h.Speak(3); // la boucle n'est pas bloquée : la parole passe en tampon
        await h.Advance(TimeSpan.FromSeconds(1));
        var s2 = h.Factory.Last;
        Assert.NotSame(s1, s2);
        s2.SucceedConnect();
        await h.Quiet();
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.Equal(new byte[] { 3 }, Ids(s2));
    }

    [Fact]
    public async Task AuthError_GoesFailed_NoRetry()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Speak(1);
        var s1 = h.Factory.Last;

        s1.FailConnect(auth: true);
        await h.Quiet();
        Assert.Equal(LaneState.Failed, h.Lane.State);
        Assert.Equal(LaneFailureKind.AuthRejected, h.Lane.FailureKind);
        Assert.Equal("clé refusée", h.Lane.LastError);
        Assert.False(h.Lane.IsHealthy);
        Assert.True(s1.IsDisposed);

        await h.Advance(TimeSpan.FromMinutes(1));
        await h.Speak(2);
        Assert.Equal(1, h.Factory.Count);
        Assert.Equal(LaneState.Failed, h.Lane.State);

        await Safe(h.Lane.DisableAsync());
        Assert.Equal(LaneState.Off, h.Lane.State);
        await Safe(h.Lane.EnableAsync());
        Assert.Equal(LaneState.Idle, h.Lane.State);
        Assert.Null(h.Lane.LastError);
        await h.Speak(3);
        Assert.Equal(2, h.Factory.Count);
    }

    [Fact]
    public async Task PendingAudio_CappedAtMax_DropsOldest()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        for (byte i = 0; i < 60; i++) h.Lane.SubmitSpeech(Frame(i)); // 6 s pour 5 s de tampon
        await h.Quiet();
        var s = h.Factory.Last;
        Assert.Equal(1, h.Factory.Count);

        s.SucceedConnect();
        await h.Quiet();
        Assert.Equal(Enumerable.Range(10, 50).Select(i => (byte)i).ToArray(), Ids(s));
    }

    [Fact]
    public async Task Connecting_HealthyUntilConnectTimeout_ThenReconnecting()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Speak(1); // la session ne répond jamais
        var s1 = h.Factory.Last;

        await h.Advance(TimeSpan.FromSeconds(10) - Ms);
        Assert.Equal(LaneState.Connecting, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);

        await h.Advance(Ms);
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.False(h.Lane.IsHealthy);
        Assert.NotNull(h.Lane.LastError);
        Assert.True(s1.IsDisposed);

        await h.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, h.Factory.Count);
        h.Factory.Last.SucceedConnect();
        await h.Quiet();
        Assert.Equal(new byte[] { 1 }, Ids(h.Factory.Last));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConnectThrowsAndClosedBothFire_SingleFailure(bool closedFirst)
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Speak(1);
        var s1 = h.Factory.Last;

        if (closedFirst) { s1.Close(); s1.FailConnect(); }
        else { s1.FailConnect(); s1.Close(); }
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);

        // Un seul échec compté : 1 s puis 2 s, pas 2 s puis 5 s, et une seule tentative à la fois.
        await h.Advance(TimeSpan.FromSeconds(1) - Ms);
        Assert.Equal(1, h.Factory.Count);
        await h.Advance(Ms);
        Assert.Equal(2, h.Factory.Count);
        h.Factory.Last.FailConnect();
        await h.Quiet();
        await h.Advance(TimeSpan.FromSeconds(2) - Ms);
        Assert.Equal(2, h.Factory.Count);
        await h.Advance(Ms);
        Assert.Equal(3, h.Factory.Count);
        Assert.Equal(1, h.States.Count(s => s == LaneState.Reconnecting));
    }

    [Fact]
    public async Task StaleSessionEvents_Ignored()
    {
        var h = new Harness();
        var s1 = await h.GoLive();
        await h.Advance(TimeSpan.FromSeconds(30));
        s1.Close();
        await h.Quiet();
        Assert.Equal(LaneState.Idle, h.Lane.State);

        s1.Raise(new AudioOut(new byte[12000]));
        s1.Raise(new ResumptionUpdate("périmé", true));
        s1.Raise(new GoAway(TimeSpan.FromSeconds(50)));
        s1.Close();
        await h.Quiet();
        Assert.Empty(h.Audio);
        Assert.Equal(1, h.Factory.Count);
        Assert.Equal(LaneState.Idle, h.Lane.State);

        await h.Speak(2);
        var s2 = h.Factory.Last;
        Assert.Null(s2.Setup!.ResumptionHandle);
        s2.SucceedConnect();
        await h.Quiet();

        s1.Raise(new AudioOut(new byte[12000]));
        s1.Close();
        await h.Quiet();
        Assert.Empty(h.Audio);
        Assert.Equal(LaneState.Live, h.Lane.State);
        Assert.False(s2.IsDisposed);
    }

    [Fact]
    public async Task DisableAsync_DisposesSession_StateOff()
    {
        var h = new Harness();
        var s1 = await h.GoLive();

        await Safe(h.Lane.DisableAsync());
        Assert.Equal(LaneState.Off, h.Lane.State);
        Assert.True(h.Lane.IsHealthy);
        Assert.True(s1.IsDisposed);

        await h.Speak(2);
        s1.Raise(new AudioOut(new byte[12000]));
        await h.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(1, h.Factory.Count);
        Assert.Empty(h.Audio);
        Assert.Equal(LaneState.Off, h.Lane.State);

        // Désactivation pendant une connexion : la session en cours est fermée et sa fin ignorée.
        await Safe(h.Lane.EnableAsync());
        await h.Speak(3);
        var s2 = h.Factory.Last;
        await Safe(h.Lane.DisableAsync());
        Assert.True(s2.IsDisposed);
        s2.SucceedConnect();
        await h.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(LaneState.Off, h.Lane.State);
        Assert.Equal(2, h.Factory.Count);
        Assert.Empty(s2.Sent);
    }

    [Fact]
    public async Task Live_RelaysServerEvents_AndCostDurations()
    {
        var h = new Harness();
        var s1 = await h.GoLive();

        s1.Raise(new AudioOut(new byte[12000]));
        s1.Raise(new InputTranscript("Hallo", "de"));
        s1.Raise(new OutputTranscript("Hello"));
        s1.Raise(new TurnComplete());
        s1.Raise(new Usage(10, 20));
        h.Lane.SpeechEnded();
        await h.Quiet();

        Assert.Equal(12000, Assert.Single(h.Audio).Length);
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(250) }, h.ReceivedDurations);
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(100) }, h.SentDurations);
        Assert.Equal(new[] { ("Hallo", (string?)"de") }, h.Inputs);
        Assert.Equal(new[] { "Hello" }, h.Outputs);
        Assert.Equal(1, h.TurnCompletes);
        Assert.Equal(new[] { (10L, 20L) }, h.Usages);
        Assert.Equal(0, s1.StreamEndCount); // SpeechEnded ne fait rien (mesuré)
    }

    // ---- Queue de parole (silence après la parole) -----------------------------------------

    [Fact]
    public async Task Tail_WhileIdle_IsDropped_AndOpensNoSession()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Tail(9);
        await h.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(LaneState.Idle, h.Lane.State);
        Assert.Equal(0, h.Factory.Count);
        Assert.Empty(h.SentDurations);
        Assert.Equal(0, h.TailSents);
    }

    [Fact]
    public async Task Tail_WhileLive_IsSentAfterTheSpeech_AndBilled()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        await h.Tail(7);
        await h.Tail(8);

        Assert.Equal(new byte[] { 1, 7, 8 }, Ids(s1));
        Assert.Equal(Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 3), h.SentDurations); // le silence aussi est facturé
        Assert.Equal(2, h.TailSents);
    }

    [Fact]
    public async Task Tail_WhileConnecting_IsQueuedAfterTheSpeech()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Speak(1);
        await h.Tail(7);
        var s = h.Factory.Last;
        Assert.Empty(s.Sent);

        s.SucceedConnect();
        await h.Quiet();
        Assert.Equal(new byte[] { 1, 7 }, Ids(s));
        Assert.Equal(1, h.TailSents); // la ligne de transcription reste ouverte aussi pour la queue mise en attente
    }

    [Fact]
    public async Task Tail_IsNotRecentSpeech_ACloseAfterwardsGoesIdle()
    {
        var h = new Harness();
        var s1 = await h.GoLive(1);
        for (var i = 0; i < 20; i++) // 2 s de queue
        {
            await h.Advance(TimeSpan.FromMilliseconds(100));
            s1.Raise(new AudioOut(new byte[12000]));
            await h.Tail(0);
        }
        // Dernière parole il y a 10,5 s, dernière trame de queue il y a 8,5 s : personne ne parle.
        await h.Advance(TimeSpan.FromMilliseconds(8500));
        s1.Close();
        await h.Quiet();
        Assert.Equal(LaneState.Idle, h.Lane.State);
    }

    [Fact]
    public async Task Tail_CountsAsSends_ForTheDeadLinkWatch()
    {
        var h = new Harness(LaneOptions.Default(Setup) with { DeadLinkTimeout = TimeSpan.FromSeconds(1) });
        var s1 = await h.GoLive(1);
        s1.Raise(new AudioOut(new byte[12000]));
        for (var i = 0; i < 15; i++) // queue de 1,5 s sans aucune réponse
        {
            await h.Advance(TimeSpan.FromMilliseconds(100));
            await h.Tail(0);
        }
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);
        Assert.StartsWith(TranslationLane.DeadLinkMessage, h.Lane.LastError);
    }

    // ---- Libération ------------------------------------------------------------------------

    [Fact]
    public async Task Dispose_ClosesLiveSession_AndRaisesNothingAfterwards()
    {
        var h = new Harness();
        var s = await h.GoLive();
        await Safe(h.Lane.DisposeAsync().AsTask());

        Assert.True(s.IsDisposed);
        Assert.Equal(LaneState.Off, h.Lane.State);
        var states = h.States.Count;
        var audio = h.Audio.Count;

        s.Raise(new AudioOut(new byte[12000]));
        s.Raise(new InputTranscript("Hallo", "de"));
        s.Close();
        h.Lane.SubmitSpeech(Frame(2));
        h.Time.Advance(TimeSpan.FromMinutes(10)); // inactivité, lien mort, backoff : plus rien ne doit partir
        await h.Quiet();

        Assert.Equal(states, h.States.Count);
        Assert.Equal(audio, h.Audio.Count);
        Assert.Empty(h.Inputs);
        Assert.Equal(1, h.Factory.Count);
        Assert.Single(s.Sent);
    }

    [Fact]
    public async Task Dispose_WhileConnecting_DisposesAttempt_AndLateSuccessIsIgnored()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Speak(1);
        var s = h.Factory.Last;
        Assert.Equal(LaneState.Connecting, h.Lane.State);

        await Safe(h.Lane.DisposeAsync().AsTask());
        var states = h.States.Count;
        s.SucceedConnect();
        await h.Quiet();

        Assert.True(s.IsDisposed);
        Assert.Empty(s.Sent);
        Assert.Equal(states, h.States.Count);
        Assert.Equal(LaneState.Off, h.Lane.State);
    }

    [Fact]
    public async Task Dispose_IsIdempotent_DisableStillCompletes_EnableThrows()
    {
        var h = new Harness();
        await h.GoLive();
        await Safe(h.Lane.DisposeAsync().AsTask());
        await Safe(h.Lane.DisposeAsync().AsTask());
        await Safe(h.Lane.DisableAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => Safe(h.Lane.EnableAsync()));
    }

    [Fact]
    public async Task Dispose_DuringReconnectBackoff_StopsRetries()
    {
        var h = new Harness();
        await Safe(h.Lane.EnableAsync());
        await h.Speak(1);
        h.Factory.Last.FailConnect();
        await h.Quiet();
        Assert.Equal(LaneState.Reconnecting, h.Lane.State);

        await Safe(h.Lane.DisposeAsync().AsTask());
        await h.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(1, h.Factory.Count);
    }
}
