namespace Polyglotte.Platform;

/// <summary>Sortie audio vers un périphérique explicite (source PCM 16 bits), à faible latence.</summary>
public interface IRenderOutput : IDisposable
{
    float Volume { get; set; }

    /// <summary>Levé sur un thread du pool (jamais sur le thread de lecture) : un gestionnaire peut appeler Dispose.</summary>
    event Action<string>? Lost;

    void Start();
}
