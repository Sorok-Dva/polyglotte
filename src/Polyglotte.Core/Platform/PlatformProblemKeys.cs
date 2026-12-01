namespace Polyglotte.Core.Platform;

/// <summary>
/// Clés de texte des problèmes d'accès signalés par les services du système (autorisations de macOS…), affichées dans
/// la zone d'état. Centralisées ici pour que les tests vérifient leur traduction.
/// </summary>
public static class PlatformProblemKeys
{
    /// <summary>Accès au micro refusé (macOS : Réglages Système › Confidentialité et sécurité › Micro).</summary>
    public const string MicPermissionDenied = "Device.MicPermissionDenied";

    /// <summary>Autorisation du micro demandée, réponse attendue (macOS affiche sa fenêtre ; le micro s'ouvre ensuite).</summary>
    public const string MicPermissionPending = "Device.MicPermissionPending";

    /// <summary>Capture audio de Discord refusée (macOS : Enregistrement de l'écran et de l'audio du système).</summary>
    public const string AppAudioPermissionDenied = "Device.DiscordPermissionDenied";

    /// <summary>Capture audio de Discord impossible sur ce système (macOS antérieur à 14.2).</summary>
    public const string AppAudioUnsupported = "Device.DiscordUnsupported";

    /// <summary>Capture audio de Discord en échec (erreur de Core Audio, nouvel essai automatique).</summary>
    public const string AppAudioFailed = "Device.DiscordCaptureFailed";

    public static IReadOnlyList<string> All { get; } =
        [MicPermissionDenied, MicPermissionPending, AppAudioPermissionDenied, AppAudioUnsupported, AppAudioFailed];
}
