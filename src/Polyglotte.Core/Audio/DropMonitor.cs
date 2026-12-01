namespace Polyglotte.Core.Audio;

/// <summary>
/// Durée d'audio jetée par un <see cref="LatencyCappedWaveProvider"/> (débordement du plafond) depuis l'appel
/// précédent. Un <see cref="LatencyCappedWaveProvider.Clear"/> n'est pas une perte. Un seul appelant à la fois.
/// </summary>
public sealed class DropMonitor(LatencyCappedWaveProvider buffer)
{
    private long _reported;

    public TimeSpan TakeDropped()
    {
        var total = buffer.DroppedBytes;
        var delta = total - _reported;
        _reported = total;
        return TimeSpan.FromTicks(delta * TimeSpan.TicksPerSecond / buffer.WaveFormat.AverageBytesPerSecond);
    }
}
