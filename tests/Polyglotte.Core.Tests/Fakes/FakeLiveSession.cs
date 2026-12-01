using System.Collections.Concurrent;
using Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Tests.Fakes;

/// <summary>Comportement de <see cref="FakeLiveSession.ConnectAsync"/>.</summary>
public enum FakeConnect
{
    /// <summary>La connexion reste en attente jusqu'à SucceedConnect/FailConnect ou l'annulation (simule aussi un blocage).</summary>
    Manual,
    Succeed,
    Fail,
    FailAuth,
}

/// <summary>
/// Session scriptée. Les complétions de ConnectAsync, Raise et Close s'exécutent de façon synchrone
/// sur le thread appelant (continuations synchrones), ce qui rend les tests de la voie déterministes.
/// </summary>
public sealed class FakeLiveSession(FakeConnect mode = FakeConnect.Manual) : ILiveSession
{
    // Pas de RunContinuationsAsynchronously : la voie reçoit la complétion pendant l'appel du test.
    private readonly TaskCompletionSource _connect = new();
    private readonly ConcurrentQueue<byte[]> _sent = new();
    private readonly TaskCompletionSource _sendHung = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _disposeCount;
    private int _streamEndCount;

    public FakeConnect Mode { get; } = mode;
    public GeminiSetup? Setup { get; private set; }
    public IReadOnlyList<byte[]> Sent => _sent.ToArray();
    public int DisposeCount => Volatile.Read(ref _disposeCount);
    public bool IsDisposed => DisposeCount > 0;
    public int StreamEndCount => Volatile.Read(ref _streamEndCount);

    /// <summary>Si vrai, SendAudioAsync ne se termine qu'à l'annulation de son jeton (lien TCP mort).</summary>
    public bool HangSends { get; set; }

    /// <summary>Se termine dès qu'un envoi bloqué a commencé.</summary>
    public Task SendHung => _sendHung.Task;

    public event Action<ServerEvent>? EventReceived;
    public event Action<string>? Closed;

    public Task ConnectAsync(GeminiSetup setup, CancellationToken ct)
    {
        Setup = setup;
        switch (Mode)
        {
            case FakeConnect.Succeed: SucceedConnect(); break;
            case FakeConnect.Fail: FailConnect(); break;
            case FakeConnect.FailAuth: FailConnect(auth: true); break;
        }
        ct.Register(() => _connect.TrySetCanceled(ct));
        return _connect.Task;
    }

    public void SucceedConnect() => _connect.TrySetResult();

    public void FailConnect(bool auth = false, string message = "échec de connexion (FakeLiveSession)") =>
        _connect.TrySetException(new GeminiConnectException(auth ? "401 " + message : message, auth));

    public void Raise(ServerEvent ev) => EventReceived?.Invoke(ev);

    public void Close(string reason = "connexion interrompue") => Closed?.Invoke(reason);

    public Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct)
    {
        if (HangSends)
        {
            _sendHung.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }
        _sent.Enqueue(pcm16k.ToArray());
        return Task.CompletedTask;
    }

    public Task SendAudioStreamEndAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _streamEndCount);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref _disposeCount);
        return ValueTask.CompletedTask;
    }
}

/// <summary>Fabrique de sessions : distribue d'abord les sessions scriptées, puis des sessions en <see cref="DefaultMode"/>.</summary>
public sealed class FakeSessionFactory
{
    private readonly object _lock = new();
    private readonly Queue<FakeLiveSession> _scripted = new();
    private readonly List<FakeLiveSession> _created = new();

    public FakeConnect DefaultMode { get; set; } = FakeConnect.Manual;

    public FakeLiveSession Enqueue(FakeConnect mode = FakeConnect.Manual)
    {
        var s = new FakeLiveSession(mode);
        lock (_lock) _scripted.Enqueue(s);
        return s;
    }

    public ILiveSession Create()
    {
        lock (_lock)
        {
            var s = _scripted.Count > 0 ? _scripted.Dequeue() : new FakeLiveSession(DefaultMode);
            _created.Add(s);
            return s;
        }
    }

    public IReadOnlyList<FakeLiveSession> Created
    {
        get { lock (_lock) return _created.ToArray(); }
    }

    public int Count
    {
        get { lock (_lock) return _created.Count; }
    }

    public FakeLiveSession Last
    {
        get { lock (_lock) return _created[^1]; }
    }
}
