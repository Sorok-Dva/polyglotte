using NAudio.Wave;
using Polyglotte.Core.Platform;

namespace Polyglotte.Platform;

/// <summary>
/// Services propres au système, choisis au démarrage (Windows, puis macOS). Le moteur, les voies et l'assistant n'en
/// utilisent pas d'autres. Les ouvertures de périphériques sont bloquantes : hors du thread de l'interface.
/// </summary>
public interface IPlatformServices : IDisposable
{
    /// <summary>Système (textes propres au système, câble virtuel).</summary>
    PlatformKind Kind { get; }

    /// <summary>Dossier des paramètres (Windows : %APPDATA%\Polyglotte ; macOS : ~/Library/Application Support/Polyglotte).</summary>
    string SettingsDirectory { get; }

    /// <summary>Dossier des journaux.</summary>
    string LogsDirectory { get; }

    /// <summary>Page de téléchargement du câble virtuel (VB-CABLE, BlackHole).</summary>
    string CableDownloadUrl { get; }

    IAudioDeviceCatalog Devices { get; }

    /// <summary>
    /// Une autorisation du système vient d'être accordée ou refusée (macOS : réponse à la demande d'accès au micro) :
    /// les périphériques en attente sont à rouvrir. Levé sur un thread du pool.
    /// </summary>
    event Action? PermissionChanged;

    /// <summary>
    /// Micro par identifiant, non démarré. <see cref="AudioDeviceUnavailableException"/> s'il est absent,
    /// <see cref="AudioPermissionDeniedException"/> si le système en refuse l'accès, ou si l'autorisation vient d'être
    /// demandée (macOS : clé « en attente », sans attendre la réponse ; <see cref="PermissionChanged"/> suivra).
    /// </summary>
    IMicCapture OpenMic(string deviceId);

    /// <summary>
    /// Sortie vers un périphérique (identifiant), non démarrée, qui lit <paramref name="source"/> (PCM 16 bits).
    /// <see cref="AudioDeviceUnavailableException"/> s'il est absent.
    /// </summary>
    IRenderOutput OpenRender(string deviceId, IWaveProvider source, float volume);

    /// <summary>
    /// Capture de Discord (non démarrée). Avec <paramref name="originalVoices"/>, elle sait aussi régler le volume des
    /// voix originales (<see cref="IAppAudioCapture.SetOriginalVolume"/>).
    /// </summary>
    IAppAudioCapture CreateDiscordCapture(OriginalVoicesHost? originalVoices = null);

    /// <summary>
    /// Restaure le volume de Discord laissé baissé par une exécution précédente (arrêt brutal), à appeler au démarrage.
    /// Vrai si la trace peut être effacée (Discord trouvé et restauré, ou rien à faire sur ce système) ; faux si elle
    /// est à garder (Discord absent : réessayé plus tard). Bloquant : hors du thread de l'interface. Ne lève pas.
    /// </summary>
    bool RestoreDiscordVolume(Polyglotte.Core.Config.AppVolumeRestore pending);

    /// <summary>Lecteur des sons ; <paramref name="headsetId"/> est relu à chaque son (null : casque absent).</summary>
    ICuePlayer CreateCuePlayer(Func<string?> headsetId);

    /// <summary>
    /// Coffre de la clé API. Un système qui chiffre lui-même la clé (DPAPI) range le résultat opaque via
    /// <paramref name="readBlob"/> / <paramref name="writeBlob"/> (paramètres) ; les autres l'ignorent (Trousseau).
    /// </summary>
    ISecretStore CreateSecretStore(Func<string?> readBlob, Func<string?, bool> writeBlob);

    /// <summary>Raccourcis globaux. Thread de l'interface.</summary>
    IGlobalHotkeys CreateGlobalHotkeys();

    /// <summary>
    /// Message d'erreur fatale natif (l'interface ne peut plus en afficher : l'appli va s'arrêter). Bloquant, tout thread.
    /// </summary>
    void ShowFatalError(string title, string message);

    /// <summary>Ouvre les réglages de son du système ; lève en cas d'échec.</summary>
    void OpenSoundSettings();

    /// <summary>
    /// Ouvre une adresse du projet (<see cref="Polyglotte.Core.ProjectLinks"/>) dans le navigateur par défaut. Refuse
    /// (<see cref="ArgumentException"/>) toute autre adresse ; lève en cas d'échec du système.
    /// </summary>
    void OpenUrl(string url);
}
