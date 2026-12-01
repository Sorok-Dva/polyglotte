using Microsoft.Extensions.Time.Testing;
using Polyglotte.Core.Gemini;
using Polyglotte.Core.Tests.Fakes;

namespace Polyglotte.Core.Tests.Gemini;

public class GeminiLiveSessionTests
{
    private static readonly GeminiSetup Setup = new(GeminiMessages.Model, "en", false);
    private const string SetupCompleteJson = "{\"setupComplete\":{}}";

    private static GeminiLiveSession Session(FakeTransport t, string key = "KEY", TimeProvider? time = null) =>
        new(() => t, key, time ?? TimeProvider.System);

    private static async Task<T> Safe<T>(Task<T> task) => await task.WaitAsync(TimeSpan.FromSeconds(5));
    private static async Task Safe(Task task) => await task.WaitAsync(TimeSpan.FromSeconds(5));

    private static async Task<GeminiLiveSession> Connected(FakeTransport t, string key = "KEY")
    {
        t.Enqueue(SetupCompleteJson);
        var s = Session(t, key);
        await Safe(s.ConnectAsync(Setup, default));
        return s;
    }

    [Fact]
    public async Task Connect_SendsSetupFirst_AndCompletesOnSetupComplete()
    {
        var t = new FakeTransport();
        await using var s = await Connected(t, "SECRET123");
        Assert.Contains("\"setup\"", t.Sent[0]);
        Assert.DoesNotContain("SECRET123", t.ConnectedUri!.ToString());
        Assert.Equal("SECRET123", t.Headers!["x-goog-api-key"]);
        Assert.DoesNotContain("key=", t.ConnectedUri.Query);
    }

    [Fact]
    public async Task Connect_NoSetupComplete_ThrowsAfterTimeout()
    {
        var time = new FakeTimeProvider();
        var t = new FakeTransport();
        await using var s = Session(t, time: time);
        var task = s.ConnectAsync(Setup, default);
        await Task.Delay(100);
        time.Advance(TimeSpan.FromSeconds(9.9));
        await Task.Delay(100);
        Assert.False(task.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(0.1));
        var ex = await Assert.ThrowsAsync<GeminiConnectException>(() => Safe(task));
        Assert.False(ex.IsAuthError);
    }

    [Fact]
    public async Task Connect_HangingHandshake_TimesOutAsConnectException()
    {
        var time = new FakeTimeProvider();
        var t = new FakeTransport { HangConnect = true };
        await using var s = Session(t, time: time);
        var task = s.ConnectAsync(Setup, default);
        await Task.Delay(100);
        Assert.False(task.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAsync<GeminiConnectException>(() => Safe(task));
    }

    [Fact]
    public async Task Connect_CallerCancellation_StaysOperationCanceled()
    {
        var t = new FakeTransport { HangConnect = true };
        await using var s = Session(t);
        using var cts = new CancellationTokenSource();
        var task = s.ConnectAsync(Setup, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Safe(task));
    }

    [Fact]
    public async Task CloseRightAfterSetupComplete_ConnectThrows()
    {
        var t = new FakeTransport();
        t.Enqueue(SetupCompleteJson);
        t.ServerClose("code=1008 policy");
        var s = Session(t);
        // La fermeture peut arriver avant ou après la reprise de ConnectAsync : dans les deux cas, pas de succès silencieux.
        var closed = new TaskCompletionSource();
        s.Closed += _ => closed.TrySetResult();
        var task = s.ConnectAsync(Setup, default);
        GeminiConnectException? failure = null;
        try { await Safe(task); }
        catch (GeminiConnectException e) { failure = e; }
        // Soit ConnectAsync échoue, soit il a réussi juste avant la fermeture et Closed doit alors être levé.
        if (failure is null) await Safe(closed.Task);
        await s.DisposeAsync();
    }

    [Fact]
    public async Task SendFailure_RaisesClosedOnce_WithoutThrowing()
    {
        var t = new FakeTransport();
        var s = await Connected(t);
        var reasons = new List<string>();
        s.Closed += r => { lock (reasons) reasons.Add(r); };
        t.FailSend = true;
        await s.SendAudioAsync(new byte[4], default);
        await s.SendAudioAsync(new byte[4], default);
        await Task.Delay(100);
        lock (reasons) Assert.Equal(new[] { "connexion interrompue" }, reasons);
        await s.DisposeAsync();
    }

    [Fact]
    public async Task AbortDescription_IsMappedToFrenchReason()
    {
        var t = new FakeTransport();
        var s = await Connected(t);
        var got = new TaskCompletionSource<string>();
        s.Closed += r => got.TrySetResult(r);
        t.ServerClose("abort: The remote party closed the WebSocket connection");
        Assert.Equal("connexion interrompue", await Safe(got.Task));
        await s.DisposeAsync();
    }

    [Fact]
    public async Task ConnectFailure_MessageRedactsKey()
    {
        var t = new FakeTransport { FailConnect = true, FailMessage = "bad uri ...?key=SECRET123" };
        var ex = await Assert.ThrowsAsync<GeminiConnectException>(() => Session(t, "SECRET123").ConnectAsync(Setup, default));
        Assert.DoesNotContain("SECRET123", ex.ToString());
        Assert.Contains("***", ex.Message);
    }

    [Fact]
    public async Task ServerCloseBeforeSetup_AuthReason_ThrowsAuthError()
    {
        var t = new FakeTransport();
        t.ServerClose("code=1008 API key not valid");
        var ex = await Assert.ThrowsAsync<GeminiConnectException>(() => Safe(Session(t).ConnectAsync(Setup, default)));
        Assert.True(ex.IsAuthError);
    }

    [Fact]
    public async Task ServerMessages_AreRaisedAsEvents()
    {
        var t = new FakeTransport();
        await using var s = await Connected(t);
        var got = new TaskCompletionSource<ServerEvent>();
        s.EventReceived += e => { if (e is TurnComplete) got.TrySetResult(e); };
        t.Enqueue("{\"serverContent\":{\"turnComplete\":true}}");
        Assert.IsType<TurnComplete>(await Safe(got.Task));
    }

    [Fact]
    public async Task ThrowingSubscriber_DoesNotKillSession()
    {
        var t = new FakeTransport();
        await using var s = await Connected(t);
        var got = new TaskCompletionSource<ServerEvent>();
        var closed = 0;
        s.Closed += _ => Interlocked.Increment(ref closed);
        var first = true;
        s.EventReceived += e =>
        {
            if (e is TurnComplete) got.TrySetResult(e);
            else if (first) { first = false; throw new InvalidOperationException("abonné défaillant"); }
        };
        t.Enqueue("{\"serverContent\":{\"outputTranscription\":{\"text\":\"x\"}}}");
        t.Enqueue("not json at all");
        t.Enqueue("{\"serverContent\":{\"turnComplete\":true}}");
        Assert.IsType<TurnComplete>(await Safe(got.Task));
        Assert.Equal(0, closed);
    }

    [Fact]
    public async Task ServerClose_RaisesClosedOnce_WithRedactedReason()
    {
        var t = new FakeTransport();
        var s = await Connected(t, "SECRET123");
        var reasons = new List<string>();
        var got = new TaskCompletionSource();
        s.Closed += r => { lock (reasons) reasons.Add(r); got.TrySetResult(); };
        t.ServerClose("code=1008 key SECRET123 rejected");
        await Safe(got.Task);
        await s.DisposeAsync();
        await Task.Delay(50);
        lock (reasons)
        {
            Assert.Single(reasons);
            Assert.Equal("code=1008 key *** rejected", reasons[0]);
        }
    }

    [Fact]
    public async Task Dispose_DoesNotRaiseClosed_AndIsIdempotent()
    {
        var t = new FakeTransport();
        var s = await Connected(t);
        var raised = 0;
        s.Closed += _ => Interlocked.Increment(ref raised);
        await Safe(s.DisposeAsync().AsTask());
        await Safe(s.DisposeAsync().AsTask());
        await Task.Delay(50);
        Assert.Equal(0, raised);
    }

    [Fact]
    public async Task Send_BeforeConnect_Throws_AfterDispose_IsNoOp()
    {
        var t = new FakeTransport();
        var s = Session(t);
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SendAudioAsync(new byte[4], default));

        t = new FakeTransport();
        s = await Connected(t);
        await s.SendAudioAsync(new byte[4], default);
        Assert.Contains("realtimeInput", t.Sent[^1]);
        await s.SendAudioStreamEndAsync(default);
        Assert.Contains("audioStreamEnd", t.Sent[^1]);
        await s.DisposeAsync();
        var count = t.Sent.Count;
        await s.SendAudioAsync(new byte[4], default);
        await s.SendAudioStreamEndAsync(default);
        Assert.Equal(count, t.Sent.Count);
    }
}
