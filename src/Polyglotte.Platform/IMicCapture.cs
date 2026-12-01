namespace Polyglotte.Platform;

/// <summary>
/// Capture d'un micro : trames PCM 16 bits mono de 100 ms à 16 kHz (Gemini), bus PCM 16 bits mono 48 kHz (Direct)
/// et niveau (dBFS). S'abonner avant <see cref="Start"/>.
/// </summary>
public interface IMicCapture : IDisposable
{
    /// <summary>Levé sur le thread de capture ; nouveau tableau par trame (le consommateur peut le garder).</summary>
    event Action<byte[]>? Frame16k;

    /// <summary>Levé sur le thread de capture.</summary>
    event Action<byte[]>? Bus48k;

    /// <summary>Levé sur le thread de capture.</summary>
    event Action<double>? Level;

    /// <summary>Levé sur un thread du pool (jamais sur le thread de capture) : un gestionnaire peut appeler Dispose.</summary>
    event Action<string>? Lost;

    void Start();

    void Stop();
}
