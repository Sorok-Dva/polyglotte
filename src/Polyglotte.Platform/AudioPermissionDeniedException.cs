namespace Polyglotte.Platform;

/// <summary>
/// Le système refuse l'accès au périphérique (macOS : autorisation du micro refusée). <see cref="StatusKey"/> est la
/// clé du texte à afficher (comment l'autoriser), voir <see cref="Core.Platform.PlatformProblemKeys"/>.
/// </summary>
public sealed class AudioPermissionDeniedException(string statusKey, string message) : Exception(message)
{
    public string StatusKey { get; } = statusKey;
}
