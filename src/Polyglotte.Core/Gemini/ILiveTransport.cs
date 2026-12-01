namespace Polyglotte.Core.Gemini;

/// <summary>Transport WebSocket minimal sous la session Gemini Live.</summary>
public interface ILiveTransport : IAsyncDisposable
{
    Task ConnectAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct);

    Task SendAsync(string text, CancellationToken ct);

    /// <summary>Message complet (texte, ou binaire décodé en UTF-8) ; null quand la connexion est fermée.</summary>
    Task<string?> ReceiveAsync(CancellationToken ct);

    string? CloseDescription { get; }
}
