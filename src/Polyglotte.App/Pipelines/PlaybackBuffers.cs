namespace Polyglotte.App.Pipelines;

/// <summary>Plafonds de latence des tampons de lecture (au-delà, l'audio le plus ancien est jeté).</summary>
public static class PlaybackBuffers
{
    /// <summary>Voix brute du micro vers CABLE (mode Direct) : flux régulier, on garde la latence minimale.</summary>
    public static readonly TimeSpan Direct = TimeSpan.FromSeconds(0.2);

    /// <summary>
    /// Traduction sortante vers CABLE. Gemini livre l'audio par rafales pouvant atteindre 4 × 250 ms (mesuré) :
    /// avec 0,4 s, une rafale débordait et de la vraie parole était jetée (essai réel : voix hachée, incompréhensible).
    /// 1,5 s absorbe une rafale complète ; l'accumulation reste bornée.
    /// </summary>
    public static readonly TimeSpan Translated = TimeSpan.FromSeconds(1.5);

    /// <summary>Doublage entrant vers le casque : mêmes rafales, même plafond que <see cref="Translated"/>.</summary>
    public static readonly TimeSpan Dub = TimeSpan.FromSeconds(1.5);
}
