namespace Polyglotte.Core.Lanes;

/// <summary>
/// File de trames en attente de session, plafonnée en octets : au-delà, on jette les plus anciennes. Chaque trame garde
/// sa nature (parole ou queue de parole) pour être envoyée comme telle.
/// </summary>
internal sealed class PendingAudioBuffer(long maxBytes)
{
    private readonly Queue<(byte[] Frame, bool Tail)> _frames = new();
    private long _bytes;

    public int Count => _frames.Count;

    public void Add(byte[] frame, bool tail = false)
    {
        _frames.Enqueue((frame, tail));
        _bytes += frame.Length;
        while (_bytes > maxBytes && _frames.Count > 0)
            _bytes -= _frames.Dequeue().Frame.Length;
    }

    /// <summary>Retire la plus ancienne trame.</summary>
    public bool TryDequeue(out byte[] frame, out bool tail)
    {
        if (!_frames.TryDequeue(out var f))
        {
            frame = [];
            tail = false;
            return false;
        }
        _bytes -= f.Frame.Length;
        (frame, tail) = f;
        return true;
    }

    public void Clear()
    {
        _frames.Clear();
        _bytes = 0;
    }
}
