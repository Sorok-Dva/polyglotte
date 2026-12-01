namespace Polyglotte.Core.Config;

/// <summary>
/// Trace d'une baisse du volume de Discord faite par Polyglotte (Windows, mélangeur de volume) : le volume d'origine et
/// celui appliqué. Enregistrée tant que Discord reste baissé, pour le restaurer au démarrage suivant après un arrêt
/// brutal ; effacée une fois tout restauré.
/// </summary>
public sealed record AppVolumeRestore(float Original, float Applied);
