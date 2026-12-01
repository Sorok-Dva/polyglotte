namespace Polyglotte.Core.Config;

/// <summary>Volume de Discord sur un périphérique de sortie : celui d'origine et celui que Polyglotte a appliqué.</summary>
/// <param name="Device">Identifiant du périphérique de sortie.</param>
public sealed record AppVolumeEntry(string Device, float Original, float Applied);

/// <summary>
/// Trace des baisses du volume de Discord faites par Polyglotte (Windows, mélangeur de volume), une entrée par
/// périphérique. Enregistrée avant d'appliquer une baisse et tant qu'un périphérique reste baissé, pour le restaurer
/// après un arrêt brutal ; une entrée n'est effacée qu'une fois une session de Discord vue sur son périphérique
/// (restaurée, ou réglée autrement entre-temps). Égalité par valeur (entrées dans l'ordre).
/// </summary>
public sealed record AppVolumeRestore(IReadOnlyList<AppVolumeEntry> Entries)
{
    public bool Equals(AppVolumeRestore? other) =>
        other is not null && (Entries ?? []).SequenceEqual(other.Entries ?? []);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var e in Entries ?? []) hash.Add(e);
        return hash.ToHashCode();
    }
}
