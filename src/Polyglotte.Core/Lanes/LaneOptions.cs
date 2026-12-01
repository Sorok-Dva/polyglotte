using Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Lanes;

/// <summary>Réglages d'une <see cref="TranslationLane"/>. Le dernier palier de <paramref name="Backoff"/> se répète.</summary>
public sealed record LaneOptions(
    GeminiSetup Setup,
    TimeSpan IdleTimeout,
    TimeSpan ConnectTimeout,
    IReadOnlyList<TimeSpan> Backoff,
    TimeSpan MaxPendingAudio)
{
    public static readonly TimeSpan DefaultIdleTimeout = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DefaultMaxPendingAudio = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultDeadLinkTimeout = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan DefaultSendTimeout = TimeSpan.FromSeconds(2);

    /// <summary>En Live, des envois sans aucun événement du serveur pendant ce délai valent coupure.</summary>
    public TimeSpan DeadLinkTimeout { get; init; } = DefaultDeadLinkTimeout;

    /// <summary>Un envoi plus long que ce délai vaut coupure (lien mort, tampon TCP plein).</summary>
    public TimeSpan SendTimeout { get; init; } = DefaultSendTimeout;

    public static IReadOnlyList<TimeSpan> DefaultBackoff { get; } =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
    ];

    /// <summary>Valeurs par défaut : inactivité 5 min, connexion 10 s, backoff [1, 2, 5, 10] s, tampon 5 s, lien mort 3 s, envoi 2 s.</summary>
    public static LaneOptions Default(GeminiSetup setup) =>
        new(setup, DefaultIdleTimeout, DefaultConnectTimeout, DefaultBackoff, DefaultMaxPendingAudio);
}
