using System.Net.WebSockets;
using System.Text;

namespace Polyglotte.Core.Gemini;

public sealed class ClientWebSocketTransport : ILiveTransport
{
    private readonly ClientWebSocket _ws = new();

    public string? CloseDescription { get; private set; }

    public async Task ConnectAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        foreach (var (name, value) in headers)
            _ws.Options.SetRequestHeader(name, value);
        await _ws.ConnectAsync(uri, ct).ConfigureAwait(false);
    }

    public Task SendAsync(string text, CancellationToken ct) =>
        _ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, ct);

    public async Task<string?> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new byte[8192];
        var used = 0;
        try
        {
            while (true)
            {
                if (_ws.State is not (WebSocketState.Open or WebSocketState.CloseSent))
                    return null;
                if (used == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                var r = await _ws.ReceiveAsync(buffer.AsMemory(used), ct).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close)
                {
                    CloseDescription = $"code={(int?)_ws.CloseStatus ?? 0} {_ws.CloseStatusDescription}".TrimEnd();
                    try
                    {
                        await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).ConfigureAwait(false);
                    }
                    catch (WebSocketException) { }
                    return null;
                }
                used += r.Count;
                if (r.EndOfMessage) return Encoding.UTF8.GetString(buffer, 0, used);
            }
        }
        catch (WebSocketException ex)
        {
            CloseDescription ??= $"abort: {ex.Message}";
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_ws.State == WebSocketState.Open)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // fermeture au mieux
        }
        try { _ws.Dispose(); } catch { }
    }
}
