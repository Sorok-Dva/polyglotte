using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Ui;

/// <summary>Couleur d'une pastille d'état : vert, ambre, rouge, gris.</summary>
public enum StatusTone { Ok, Busy, Error, Idle }

/// <summary>Texte (clé de traduction) et couleur d'une pastille d'état.</summary>
public readonly record struct StatusText(string Key, StatusTone Tone);

public static class StatusTones
{
    public const string DiscordDisabled = "Main.Discord.Disabled";
    public const string DiscordAttached = "Main.Discord.Attached";
    public const string DiscordNotAttached = "Main.Discord.NotAttached";

    /// <summary>Connecté : vert ; connexion ou reconnexion : ambre ; clé refusée : rouge ; au repos ou désactivé : gris.</summary>
    public static StatusTone ForLane(LaneState state) => state switch
    {
        LaneState.Live => StatusTone.Ok,
        LaneState.Connecting or LaneState.Reconnecting => StatusTone.Busy,
        LaneState.Failed => StatusTone.Error,
        _ => StatusTone.Idle,
    };

    /// <summary>
    /// Pastille de « Les autres » : voie désactivée ; sinon l'état de la voie s'il est transitoire ou en échec ;
    /// sinon la détection de Discord (ambre tant qu'il n'est pas trouvé).
    /// </summary>
    public static StatusText Inbound(bool enabled, LaneState state, bool discordAttached, LaneFailureKind failure = LaneFailureKind.AuthRejected)
    {
        if (!enabled) return new StatusText(DiscordDisabled, StatusTone.Idle);
        if (state is LaneState.Connecting or LaneState.Reconnecting or LaneState.Failed)
            return new StatusText(LaneStatusKeys.Label(state, failure), ForLane(state));
        return discordAttached
            ? new StatusText(DiscordAttached, StatusTone.Ok)
            : new StatusText(DiscordNotAttached, StatusTone.Busy);
    }
}
