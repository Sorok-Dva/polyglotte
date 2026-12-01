namespace Polyglotte.Core.Gemini;

public sealed class GeminiLiveSession(Func<ILiveTransport> transportFactory, string apiKey, TimeProvider time)
    : ILiveSession
{
    public static readonly Uri Endpoint = new(
        "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent");

    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);

    private const string InterruptedReason = "connexion interrompue";
    private static readonly string[] AuthMarkers = ["401", "403", "UNAUTHENTICATED", "PERMISSION_DENIED", "API key"];

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _loopCts = new();
    private readonly TaskCompletionSource _setupDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private ILiveTransport? _transport;
    private Task? _loop;
    private volatile bool _connected;
    private volatile bool _setupComplete;
    private volatile bool _closed;
    private volatile string _closeReason = InterruptedReason;
    private int _closedRaised;
    private int _disposed;

    public event Action<ServerEvent>? EventReceived;
    public event Action<string>? Closed;

    public async Task ConnectAsync(GeminiSetup setup, CancellationToken ct)
    {
        if (_transport is not null) throw new InvalidOperationException("Session déjà connectée.");
        var transport = _transport = transportFactory();
        try
        {
            using var timeout = new CancellationTokenSource(ConnectTimeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            try
            {
                var headers = new Dictionary<string, string> { ["x-goog-api-key"] = apiKey };
                await transport.ConnectAsync(Endpoint, headers, linked.Token).ConfigureAwait(false);
                await transport.SendAsync(GeminiMessages.BuildSetup(setup), linked.Token).ConfigureAwait(false);
                _loop = Task.Run(() => ReceiveLoopAsync(transport));
                _loop.Forget(); // observée même si plus personne ne l'attend (CleanupAsync l'attend aussi)
                await _setupDone.Task.WaitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new GeminiConnectException("Délai de connexion dépassé.", false);
            }
            if (_closed) throw ToConnectException(_closeReason);
            _connected = true;
        }
        catch (GeminiConnectException)
        {
            await AbortAsync().ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException)
        {
            await AbortAsync().ConfigureAwait(false);
            throw;
        }
        catch (Exception ex)
        {
            await AbortAsync().ConfigureAwait(false);
            throw ToConnectException(Redact(ex.Message));
        }
    }

    public async Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct) =>
        await SendAsync(() => GeminiMessages.BuildAudio(pcm16k.Span), ct).ConfigureAwait(false);

    public async Task SendAudioStreamEndAsync(CancellationToken ct) =>
        await SendAsync(GeminiMessages.BuildAudioStreamEnd, ct).ConfigureAwait(false);

    private async Task SendAsync(Func<string> build, CancellationToken ct)
    {
        if (!_connected) throw new InvalidOperationException("Session non connectée.");
        if (_closed) return;
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_closed) return;
            await _transport!.SendAsync(build(), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Transport mourant : la fermeture est signalée une seule fois via Closed.
            _closed = true;
            try { _loopCts.Cancel(); } catch (Exception) { }
            RaiseClosed(InterruptedReason);
        }
        finally { _sendLock.Release(); }
    }

    private async Task ReceiveLoopAsync(ILiveTransport transport)
    {
        string reason = InterruptedReason;
        try
        {
            while (!_loopCts.IsCancellationRequested)
            {
                var msg = await transport.ReceiveAsync(_loopCts.Token).ConfigureAwait(false);
                if (msg is null)
                {
                    var desc = transport.CloseDescription;
                    if (!string.IsNullOrWhiteSpace(desc) && !desc.StartsWith("abort:", StringComparison.OrdinalIgnoreCase))
                        reason = Redact(desc);
                    break;
                }
                IReadOnlyList<ServerEvent> events;
                try { events = GeminiMessages.Parse(msg); }
                catch (Exception) { continue; }
                foreach (var ev in events)
                {
                    if (ev is SetupComplete)
                    {
                        _setupComplete = true;
                        _setupDone.TrySetResult();
                    }
                    try { EventReceived?.Invoke(ev); }
                    catch (Exception) { /* un abonné défaillant ne tue pas la session */ }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { }

        _closeReason = reason;
        _closed = true;
        if (!_setupComplete)
        {
            _setupDone.TrySetException(ToConnectException(reason));
            return;
        }
        RaiseClosed(reason);
    }

    private void RaiseClosed(string reason)
    {
        if (Interlocked.Exchange(ref _closedRaised, 1) != 0) return;
        try { Closed?.Invoke(reason); }
        catch (Exception) { }
    }

    private GeminiConnectException ToConnectException(string redacted)
    {
        var auth = AuthMarkers.Any(m => redacted.Contains(m, StringComparison.OrdinalIgnoreCase));
        return new GeminiConnectException(redacted, auth);
    }

    private string Redact(string s) => string.IsNullOrEmpty(apiKey) ? s : s.Replace(apiKey, "***");

    private async Task AbortAsync()
    {
        Interlocked.Exchange(ref _closedRaised, 1); // un échec de connexion n'est pas un Closed
        _closed = true;
        await CleanupAsync().ConfigureAwait(false);
    }

    private async Task CleanupAsync()
    {
        try { _loopCts.Cancel(); } catch (Exception) { }
        if (_transport is { } t)
            try { await t.DisposeAsync().ConfigureAwait(false); } catch (Exception) { }
        if (_loop is { } loop)
            try { await loop.ConfigureAwait(false); } catch (Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Exchange(ref _closedRaised, 1);
        _closed = true;
        await CleanupAsync().ConfigureAwait(false);
    }
}
