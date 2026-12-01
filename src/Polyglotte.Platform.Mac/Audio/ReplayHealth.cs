namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// État de la relecture des voix originales (macOS) et règle de coupure de Discord, sans accès au système : Discord
/// n'est coupé que si la relecture joue. Si elle tombe alors que Discord est coupé, il reste coupé au plus
/// <see cref="Grace"/> (le temps d'une réouverture, ex. changement de fréquence), puis il est rétabli. Après un échec,
/// pas de nouvel essai d'ouverture avant <see cref="RetryDelay"/>. Non thread-safe.
/// </summary>
internal sealed class ReplayHealth
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    private DateTime? _downSince;
    private DateTime _retryAfter = DateTime.MinValue;

    /// <summary>Une sortie de relecture est ouverte et joue.</summary>
    public bool Playing { get; private set; }

    public void Started()
    {
        Playing = true;
        _downSince = null;
    }

    /// <summary>Ouverture ratée ou sortie perdue : en panne depuis le premier échec, nouvel essai après le délai.</summary>
    public void Failed(DateTime now)
    {
        Playing = false;
        _downSince ??= now;
        _retryAfter = now + RetryDelay;
    }

    /// <summary>Fermeture voulue (Discord n'est plus baissé) : rien n'est en panne.</summary>
    public void Stopped()
    {
        Playing = false;
        _downSince = null;
        _retryAfter = DateTime.MinValue;
    }

    public bool CanTryOpen(DateTime now) => !Playing && now >= _retryAfter;

    /// <summary>Discord peut-il être (ou rester, si <paramref name="tapMuted"/>) coupé ?</summary>
    public bool MuteAllowed(bool tapMuted, DateTime now) =>
        Playing || (tapMuted && _downSince is { } down && now - down < Grace);

    /// <summary>Temps de grâce restant (relecture tombée), ou null.</summary>
    public TimeSpan? GraceRemaining(DateTime now) =>
        !Playing && _downSince is { } down && now - down < Grace ? Grace - (now - down) : null;
}
