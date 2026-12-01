using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Billing;

/// <summary>
/// Estimation du coût d'une session. Alimenté depuis les threads des deux voies (verrou).
/// Tant qu'une voie n'a reçu aucun usage, son coût vient des durées ; ensuite uniquement des tokens
/// (les usages Gemini arrivent par message en deltas, donc cumulés ici).
/// </summary>
public sealed class CostMeter(bool freeTier)
{
    public const decimal InputPerMinute = 0.0053m;
    public const decimal OutputPerMinute = 0.0315m;
    public const decimal InputPerMTokens = 3.50m;
    public const decimal OutputPerMTokens = 21.00m;

    private sealed class Lane
    {
        public double SentSeconds;
        public double ReceivedSeconds;
        public long InTokens;
        public long OutTokens;
        public bool HasUsage;
    }

    private readonly object _gate = new();
    private readonly Lane[] _lanes = [new(), new()];

    public void AddSent(LaneId lane, TimeSpan duration)
    {
        lock (_gate) _lanes[(int)lane].SentSeconds += duration.TotalSeconds;
    }

    public void AddReceived(LaneId lane, TimeSpan duration)
    {
        lock (_gate) _lanes[(int)lane].ReceivedSeconds += duration.TotalSeconds;
    }

    /// <summary>Ajoute le delta de tokens d'un message <c>usageMetadata</c>.</summary>
    public void AddUsage(LaneId lane, long inTok, long outTok)
    {
        lock (_gate)
        {
            var l = _lanes[(int)lane];
            l.InTokens += inTok;
            l.OutTokens += outTok;
            l.HasUsage = true;
        }
    }

    public decimal LaneCost(LaneId lane)
    {
        lock (_gate) return Cost(_lanes[(int)lane]);
    }

    public decimal SessionCost
    {
        get { lock (_gate) return _lanes.Sum(Cost); }
    }

    private decimal Cost(Lane l)
    {
        if (freeTier) return 0m;
        if (l.HasUsage)
            return l.InTokens * InputPerMTokens / 1_000_000m + l.OutTokens * OutputPerMTokens / 1_000_000m;
        return (decimal)l.SentSeconds / 60m * InputPerMinute + (decimal)l.ReceivedSeconds / 60m * OutputPerMinute;
    }
}
