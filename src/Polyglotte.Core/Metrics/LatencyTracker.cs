namespace Polyglotte.Core.Metrics;

/// <summary>
/// Délai de traduction perçu : de l'ouverture de la porte de bruit sortante (<see cref="SpeechStarted"/>) au
/// début du premier audio traduit non silencieux qui suit. Moyenne glissante des <c>window</c> dernières phrases.
/// </summary>
/// <remarks>
/// Gemini renvoie un flux continu (silence compris) tant qu'on lui envoie de l'audio : seul un bloc au-dessus de
/// <see cref="SilenceDbfs"/> compte, et seulement s'il commence une sortie (aucun bloc sonore depuis
/// <see cref="OnsetGap"/>), pour ne pas prendre la fin de la traduction précédente pour la suivante.
/// Une ouverture sans traduction après <see cref="MaxLatency"/> est oubliée. Thread-safe (verrou).
/// </remarks>
public sealed class LatencyTracker(TimeProvider time, int window = 10)
{
    public const double SilenceDbfs = -50;
    public static readonly TimeSpan OnsetGap = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan MaxLatency = TimeSpan.FromSeconds(10);

    private readonly object _gate = new();
    private readonly Queue<TimeSpan> _samples = new();
    private long? _pendingSince;
    private long? _lastLoudTs;

    /// <summary>Moyenne des dernières mesures, ou null avant la première.</summary>
    public TimeSpan? Average
    {
        get
        {
            lock (_gate)
            {
                if (_samples.Count == 0) return null;
                return TimeSpan.FromTicks(_samples.Sum(s => s.Ticks) / _samples.Count);
            }
        }
    }

    /// <summary>La porte de bruit sortante vient de s'ouvrir.</summary>
    public void SpeechStarted()
    {
        lock (_gate)
        {
            var now = time.GetTimestamp();
            if (_pendingSince is { } since && time.GetElapsedTime(since, now) < MaxLatency) return; // même phrase
            _pendingSince = now;
        }
    }

    /// <summary>Un bloc audio traduit vient d'arriver, de niveau <paramref name="rmsDbfs"/>.</summary>
    public void AudioReceived(double rmsDbfs)
    {
        if (!(rmsDbfs > SilenceDbfs)) return;
        lock (_gate)
        {
            var now = time.GetTimestamp();
            var onset = _lastLoudTs is not { } last || time.GetElapsedTime(last, now) >= OnsetGap;
            _lastLoudTs = now;
            if (!onset || _pendingSince is not { } since) return;
            _pendingSince = null;
            var latency = time.GetElapsedTime(since, now);
            if (latency > MaxLatency) return;
            _samples.Enqueue(latency);
            while (_samples.Count > window) _samples.Dequeue();
        }
    }

    /// <summary>Oublie l'ouverture en attente (par ex. changement de mode).</summary>
    public void Reset()
    {
        lock (_gate) _pendingSince = null;
    }
}
