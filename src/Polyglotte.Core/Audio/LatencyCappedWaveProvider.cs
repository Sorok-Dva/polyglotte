using NAudio.Wave;

namespace Polyglotte.Core.Audio;

/// <summary>
/// Tampon circulaire d'audio PCM dont la latence est plafonnée : en cas de débordement,
/// l'audio le plus ancien est jeté (par multiples de l'alignement de bloc). Read complète
/// toujours avec du silence. Thread-safe (un verrou) : AddSamples depuis le réseau/la capture,
/// Read depuis le thread de rendu.
/// </summary>
public sealed class LatencyCappedWaveProvider : IWaveProvider
{
    private readonly object _lock = new();
    private readonly byte[] _ring;
    private readonly int _capacity;
    private readonly int _blockAlign;
    private int _head;   // index du plus ancien octet
    private int _count;
    private long _dropped;

    public LatencyCappedWaveProvider(WaveFormat format, TimeSpan maxBuffered)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (maxBuffered <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maxBuffered));
        WaveFormat = format;
        _blockAlign = format.BlockAlign;
        var bytes = (long)(maxBuffered.TotalSeconds * format.AverageBytesPerSecond);
        _capacity = (int)(bytes / _blockAlign * _blockAlign);
        if (_capacity < _blockAlign) throw new ArgumentOutOfRangeException(nameof(maxBuffered), "Plafond inférieur à un bloc.");
        _ring = new byte[_capacity];
    }

    public WaveFormat WaveFormat { get; }

    public TimeSpan Buffered
    {
        get { lock (_lock) return TimeSpan.FromSeconds((double)_count / WaveFormat.AverageBytesPerSecond); }
    }

    public long DroppedBytes { get { lock (_lock) return _dropped; } }

    /// <summary>Ajoute des échantillons. Un reste inférieur à un bloc est ignoré.</summary>
    public void AddSamples(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        count -= count % _blockAlign;
        if (count <= 0) return;
        lock (_lock)
        {
            if (count >= _capacity)
            {
                // Seul le dernier plafond de l'entrée compte ; tout le reste est jeté.
                offset += count - _capacity;
                _dropped += (count - _capacity) + _count;
                count = _capacity;
                _head = 0;
                _count = 0;
            }
            else
            {
                var overflow = _count + count - _capacity;
                if (overflow > 0)
                {
                    overflow = (overflow + _blockAlign - 1) / _blockAlign * _blockAlign;
                    _head = (_head + overflow) % _capacity;
                    _count -= overflow;
                    _dropped += overflow;
                }
            }
            var tail = (_head + _count) % _capacity;
            var first = Math.Min(count, _capacity - tail);
            Buffer.BlockCopy(buffer, offset, _ring, tail, first);
            if (first < count) Buffer.BlockCopy(buffer, offset + first, _ring, 0, count - first);
            _count += count;
        }
    }

    public void Clear()
    {
        lock (_lock) { _head = 0; _count = 0; }
    }

    /// <summary>
    /// Renvoie toujours exactement <paramref name="count"/> octets (silence si le tampon est vide). Seuls des blocs
    /// entiers sont retirés du tampon : si <paramref name="count"/> n'est pas un multiple de l'alignement, la fin est du
    /// silence, pour que le tampon reste aligné sur les échantillons.
    /// </summary>
    public int Read(byte[] buffer, int offset, int count)
    {
        lock (_lock)
        {
            var n = Math.Min(count, _count);
            n -= n % _blockAlign;
            var first = Math.Min(n, _capacity - _head);
            Buffer.BlockCopy(_ring, _head, buffer, offset, first);
            if (first < n) Buffer.BlockCopy(_ring, 0, buffer, offset + first, n - first);
            _head = (_head + n) % _capacity;
            _count -= n;
            if (n < count) Array.Clear(buffer, offset + n, count - n);
        }
        return count;
    }
}
