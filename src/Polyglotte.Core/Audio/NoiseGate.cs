namespace Polyglotte.Core.Audio;

public record GateOptions(double ThresholdDbfs = -45, int PreRollMs = 300, int HangoverMs = 600);

/// <summary>
/// Porte de bruit : ne laisse passer que la parole (trames de FrameMs). À l'ouverture, rejoue le pré-roll
/// (trames calmes non envoyées) ; après la dernière trame forte, continue d'envoyer HangoverMs avant de se fermer.
/// </summary>
public sealed class NoiseGate(GateOptions options)
{
    private readonly int _preRollFrames = options.PreRollMs / AudioConstants.FrameMs;
    private readonly int _hangoverFrames = options.HangoverMs / AudioConstants.FrameMs;
    private readonly Queue<byte[]> _preRoll = new();
    private int _hangoverLeft;

    public bool IsOpen { get; private set; }
    public event Action? Opened;
    public event Action? Closed;

    private static readonly IReadOnlyList<byte[]> None = [];

    public IReadOnlyList<byte[]> Process(byte[] frame)
    {
        if (Levels.RmsDbfs(frame) >= options.ThresholdDbfs)
        {
            _hangoverLeft = _hangoverFrames;
            if (IsOpen) return [frame];

            var output = new List<byte[]>(_preRoll.Count + 1);
            output.AddRange(_preRoll);
            output.Add(frame);
            _preRoll.Clear();
            IsOpen = true;
            Opened?.Invoke();
            return output;
        }

        if (IsOpen)
        {
            if (_hangoverLeft > 0)
            {
                _hangoverLeft--;
                return [frame];
            }
            IsOpen = false;
            Closed?.Invoke();
        }

        Remember(frame);
        return None;
    }

    private void Remember(byte[] frame)
    {
        if (_preRollFrames <= 0) return;
        if (_preRoll.Count == _preRollFrames) _preRoll.Dequeue();
        _preRoll.Enqueue(frame);
    }
}
