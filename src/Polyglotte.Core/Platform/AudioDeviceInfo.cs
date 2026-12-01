namespace Polyglotte.Core.Platform;

public record AudioDeviceInfo(string Id, string Name, bool IsCapture)
{
    /// <summary>Périphérique agrégé ou à sortie multiple (macOS) : il envoie aussi vers ses sous-périphériques.</summary>
    public bool IsAggregate { get; init; }

    /// <summary>
    /// Noms des sous-périphériques d'un agrégat (aplatis, agrégats imbriqués compris ; l'UID quand le nom est
    /// inconnu). Vide pour un périphérique ordinaire. Un agrégat qui contient le câble virtuel est un câble.
    /// </summary>
    public IReadOnlyList<string> SubDeviceNames { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Agrégat dont le contenu n'est pas entièrement connu : la liste de ses sous-périphériques est vide (requête
    /// échouée) ou il contient un agrégat lui-même inconnu. Il contient peut-être le câble : jamais de sons, de casque
    /// ni de doublage dessus.
    /// </summary>
    public bool SubDevicesUnknown { get; init; }
}
