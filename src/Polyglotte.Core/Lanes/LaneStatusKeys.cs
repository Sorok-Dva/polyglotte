namespace Polyglotte.Core.Lanes;

/// <summary>
/// Clés de texte (stables, traduites par l'appli) de l'état d'une voie et de la cause d'un repli en Direct.
/// </summary>
public static class LaneStatusKeys
{
    public const string KeyRefused = "Fallback.KeyRefused";
    public const string Unreachable = "Fallback.Unreachable";
    public const string InternalError = "Fallback.InternalError";
    public const string FailedInternalLabel = "Lane.State.FailedInternal";

    /// <summary>« Lane.State.Off », « Lane.State.Live »…</summary>
    public static string Label(LaneState state) => "Lane.State." + state;

    /// <summary>Comme <see cref="Label(LaneState)"/>, mais distingue la panne interne du refus de clé.</summary>
    public static string Label(LaneState state, LaneFailureKind failure) =>
        state == LaneState.Failed && failure == LaneFailureKind.Internal ? FailedInternalLabel : Label(state);

    /// <summary>
    /// Cause affichée après « Direct — » quand la voie sortante est en panne ; null si elle est saine.
    /// Clé refusée → <see cref="KeyRefused"/> ; reconnexion, ou connexion bloquée au-delà du délai → <see cref="Unreachable"/>.
    /// </summary>
    public static string? FallbackReason(LaneState state, bool healthy, LaneFailureKind failure = LaneFailureKind.AuthRejected)
    {
        if (healthy) return null;
        if (state != LaneState.Failed) return Unreachable;
        return failure == LaneFailureKind.Internal ? InternalError : KeyRefused;
    }
}
