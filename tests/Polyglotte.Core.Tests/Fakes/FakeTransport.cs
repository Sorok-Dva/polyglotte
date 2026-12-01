using System.Collections.Concurrent;
using System.Threading.Channels;
using Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Tests.Fakes;

public sealed class FakeTransport : ILiveTransport
{
    private readonly Channel<string?> _incoming = Channel.CreateUnbounded<string?>();
    private readonly ConcurrentQueue<string> _sent = new();
    private volatile bool _closed;

    public IReadOnlyList<string> Sent => _sent.ToArray();
    public bool FailConnect { get; set; }
    public bool HangConnect { get; set; }
    public bool FailSend { get; set; }
    public string FailMessage { get; set; } = "connexion refusée (FakeTransport)";
    public Uri? ConnectedUri { get; private set; }
    public IReadOnlyDictionary<string, string>? Headers { get; private set; }
    public string? CloseDescription { get; private set; }

    public void Enqueue(string serverJson) => _incoming.Writer.TryWrite(serverJson);

    public void ServerClose(string reason)
    {
        CloseDescription = reason;
        _incoming.Writer.TryWrite(null);
    }

    public async Task ConnectAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        if (HangConnect) await Task.Delay(Timeout.Infinite, ct);
        if (FailConnect) throw new InvalidOperationException(FailMessage);
        ConnectedUri = uri;
        Headers = headers;
    }

    public Task SendAsync(string text, CancellationToken ct)
    {
        if (FailSend) throw new IOException("envoi impossible");
        _sent.Enqueue(text);
        return Task.CompletedTask;
    }

    public async Task<string?> ReceiveAsync(CancellationToken ct)
    {
        if (_closed) return null;
        var msg = await _incoming.Reader.ReadAsync(ct).ConfigureAwait(false);
        if (msg is null) _closed = true;
        return msg;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
