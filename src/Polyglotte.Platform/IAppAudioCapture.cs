namespace Polyglotte.Platform;

/// <summary>
/// Capture de l'audio d'une application (Discord, avec ses processus enfants) : trames PCM 16 bits mono de 100 ms à
/// 16 kHz. Cherche l'application tant qu'elle n'est pas attachée ; aucune trame tant qu'elle est silencieuse.
/// </summary>
public interface IAppAudioCapture : IDisposable
{
    /// <summary>Levé sur le thread de capture.</summary>
    event Action<byte[]>? Frame16k;

    /// <summary>Levé sur le thread de capture.</summary>
    event Action<double>? Level;

    /// <summary>Levé sur le thread de surveillance (ne pas y appeler Dispose de façon bloquante).</summary>
    event Action<bool>? AttachedChanged;

    bool Attached { get; }

    /// <summary>
    /// Clé du texte d'un problème d'accès à afficher (macOS : autorisation de capture refusée…), ou null.
    /// Lue par sondage, tout thread.
    /// </summary>
    string? ProblemKey => null;

    /// <summary>Démarre la recherche de l'application. À appeler après l'abonnement aux événements.</summary>
    void Start();
}
