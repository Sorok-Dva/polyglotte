namespace Polyglotte.Core.Lanes;

/// <summary>File de trames en attente de session, plafonnée en octets : au-delà, on jette les plus anciennes.</summary>
internal sealed class PendingAudioBuffer(long maxBytes)
{
    private readonly Queue<byte[]> _frames = new();
    private long _bytes;

    public int Count => _frames.Count;

    public void Add(byte[] frame)
    {
        _frames.Enqueue(frame);
        _bytes += frame.Length;
        while (_bytes > maxBytes && _frames.Count > 0)
            _bytes -= _frames.Dequeue().Length;
    }

    /// <summary>Retire la plus ancienne trame.</summary>
    public bool TryDequeue(out byte[] frame)
    {
        if (!_frames.TryDequeue(out var f))
        {
            frame = [];
            return false;
        }
        _bytes -= f.Length;
        frame = f;
        return true;
    }

    public void Clear()
    {
        _frames.Clear();
        _bytes = 0;
    }
}
