namespace Polyglotte.Core.Gemini;

/// <summary>Une session Gemini Live Translate (un WebSocket).</summary>
public interface ILiveSession : IAsyncDisposable
{
    /// <summary>S'abonner à EventReceived/Closed AVANT ConnectAsync. Envoie le setup et attend SetupComplete (10 s) ; lève <see cref="GeminiConnectException"/> en cas d'échec.</summary>
    Task ConnectAsync(GeminiSetup setup, CancellationToken ct);

    Task SendAudioAsync(ReadOnlyMemory<byte> pcm16k, CancellationToken ct);

    Task SendAudioStreamEndAsync(CancellationToken ct);

    /// <summary>Levé sur le thread de la boucle de réception : les abonnés ne doivent pas bloquer.</summary>
    event Action<ServerEvent>? EventReceived;

    /// <summary>Levé une seule fois (raison lisible, clé masquée) quand la session se ferme sans DisposeAsync ; même contrainte de non-blocage.</summary>
    event Action<string>? Closed;
}
