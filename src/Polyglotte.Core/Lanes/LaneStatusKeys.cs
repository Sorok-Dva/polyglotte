namespace Polyglotte.Core.Lanes;

/// <summary>
/// Clés de texte (stables, traduites par l'appli) de l'état d'une voie et de la cause d'un repli en Direct.
/// </summary>
public static class LaneStatusKeys
{
    public const string KeyRefused = "Fallback.KeyRefused";
    public const string Unreachable = "Fallback.Unreachable";

    /// <summary>« Lane.State.Off », « Lane.State.Live »…</summary>
    public static string Label(LaneState state) => "Lane.State." + state;

    /// <summary>
    /// Cause affichée après « Direct — » quand la voie sortante est en panne ; null si elle est saine.
    /// Clé refusée → <see cref="KeyRefused"/> ; reconnexion, ou connexion bloquée au-delà du délai → <see cref="Unreachable"/>.
    /// </summary>
    public static string? FallbackReason(LaneState state, bool healthy)
    {
        if (healthy) return null;
        return state == LaneState.Failed ? KeyRefused : Unreachable;
    }
}
