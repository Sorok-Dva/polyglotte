using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Transcripts;

public enum TranscriptChangeKind { Ignored, Added, Updated }

/// <summary>
/// Effet d'une opération sur <see cref="TranscriptLog"/> : ligne ajoutée en fin (après retrait éventuel des
/// <see cref="RemovedFromStart"/> plus anciennes) ou remplacée à <see cref="Index"/>.
/// </summary>
public readonly record struct TranscriptChange(TranscriptChangeKind Kind, int Index, int RemovedFromStart)
{
    public static readonly TranscriptChange Ignored = new(TranscriptChangeKind.Ignored, -1, 0);
}

/// <summary>
/// Liste des lignes de transcription affichées, en mémoire uniquement et plafonnée. Les événements de
/// <see cref="TranscriptAssembler"/> sont levés hors de son verrou et peuvent arriver dans le désordre :
/// une mise à jour d'une ligne déjà fermée est ignorée. Pas thread-safe (thread de l'interface).
/// </summary>
public sealed class TranscriptLog
{
    private readonly int _capacity;
    private readonly List<TranscriptLine> _lines = new();
    private readonly HashSet<Guid> _closed = new();
    private readonly Queue<Guid> _closedOrder = new();

    public TranscriptLog(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public IReadOnlyList<TranscriptLine> Lines => _lines;

    public bool IsClosed(Guid id) => _closed.Contains(id);

    /// <summary>Ligne en cours (fragment reçu).</summary>
    public TranscriptChange Update(TranscriptLine line) =>
        _closed.Contains(line.Id) ? TranscriptChange.Ignored : Upsert(line);

    /// <summary>Ligne terminée : texte définitif ; toute mise à jour ultérieure est ignorée.</summary>
    public TranscriptChange Close(TranscriptLine line)
    {
        if (_closed.Contains(line.Id)) return TranscriptChange.Ignored;
        RememberClosed(line.Id);
        return Upsert(line);
    }

    /// <summary>Vide la liste ; les lignes fermées restent ignorées.</summary>
    public void Clear() => _lines.Clear();

    public TranscriptLine? LastLine(LaneId lane)
    {
        for (var i = _lines.Count - 1; i >= 0; i--)
            if (_lines[i].Lane == lane) return _lines[i];
        return null;
    }

    private TranscriptChange Upsert(TranscriptLine line)
    {
        for (var i = _lines.Count - 1; i >= 0; i--)
        {
            if (_lines[i].Id != line.Id) continue;
            _lines[i] = line;
            return new TranscriptChange(TranscriptChangeKind.Updated, i, 0);
        }
        _lines.Add(line);
        var removed = Math.Max(0, _lines.Count - _capacity);
        if (removed > 0) _lines.RemoveRange(0, removed);
        return new TranscriptChange(TranscriptChangeKind.Added, _lines.Count - 1, removed);
    }

    private void RememberClosed(Guid id)
    {
        _closed.Add(id);
        _closedOrder.Enqueue(id);
        while (_closedOrder.Count > _capacity * 2) _closed.Remove(_closedOrder.Dequeue());
    }
}
