using Polyglotte.Core.Config;

namespace Polyglotte.Platform;

/// <summary>
/// Ce que l'appli donne à la capture d'une application pour régler le volume de ses voix originales
/// (<see cref="IAppAudioCapture.SetOriginalVolume"/>).
/// </summary>
/// <param name="HeadsetId">
/// macOS : casque où rejouer les voix originales (relu à chaque ouverture ; null : casque absent, rien n'est rejoué).
/// </param>
/// <param name="ReadRestore">Windows : baisse encore à restaurer, lue une fois à la création.</param>
/// <param name="WriteRestore">
/// Windows : enregistre (ou efface, avec null) la baisse en cours, pour la restaurer après un arrêt brutal. Appelé sur
/// un thread de fond ; ne doit pas bloquer longtemps ni lever.
/// </param>
public sealed record OriginalVoicesHost(
    Func<string?> HeadsetId,
    Func<AppVolumeRestore?> ReadRestore,
    Action<AppVolumeRestore?> WriteRestore);
