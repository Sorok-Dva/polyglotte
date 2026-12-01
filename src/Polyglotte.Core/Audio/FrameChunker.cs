namespace Polyglotte.Core.Audio;

/// <summary>Découpe un flux d'octets en trames de taille fixe, en gardant le reste entre deux appels.</summary>
public sealed class FrameChunker
{
    private readonly int _frameBytes;
    private byte[] _pending;
    private int _count;

    public FrameChunker(int frameBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(frameBytes, 0);
        _frameBytes = frameBytes;
        _pending = new byte[frameBytes * 2];
    }

    public IReadOnlyList<byte[]> Push(ReadOnlySpan<byte> data)
    {
        if (_count + data.Length > _pending.Length)
            Array.Resize(ref _pending, _count + data.Length);
        data.CopyTo(_pending.AsSpan(_count));
        _count += data.Length;

        var frames = new List<byte[]>();
        var offset = 0;
        while (_count - offset >= _frameBytes)
        {
            frames.Add(_pending.AsSpan(offset, _frameBytes).ToArray());
            offset += _frameBytes;
        }
        if (offset > 0)
        {
            Buffer.BlockCopy(_pending, offset, _pending, 0, _count - offset);
            _count -= offset;
        }
        return frames;
    }
}
