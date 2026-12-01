using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Transcripts;

/// <summary>
/// Assemble les fragments de transcription (entrée/sortie) en lignes. Une ligne se ferme sur
/// <see cref="TurnComplete"/> ou sur <see cref="Tick"/> après <c>pauseGap</c> sans fragment (ni <see cref="KeepOpen"/>).
/// Les fragments sont concaténés tels quels (l'interface se charge du rognage).
/// </summary>
public sealed class TranscriptAssembler(LaneId lane, TimeProvider time, TimeSpan pauseGap)
{
    private readonly object _gate = new();
    private Guid _id;
    private DateTimeOffset _start;
    private DateTimeOffset _last;
    private string _original = "";
    private string _translated = "";
    private string? _language;
    private bool _open;

    public event Action<TranscriptLine>? LineUpdated;
    public event Action<TranscriptLine>? LineClosed;

    public void AddInput(string fragment, string? language)
    {
        TranscriptLine line;
        lock (_gate)
        {
            Touch();
            _original += fragment;
            if (language is not null) _language = language;
            line = Snapshot();
        }
        LineUpdated?.Invoke(line);
    }

    public void AddOutput(string fragment)
    {
        TranscriptLine line;
        lock (_gate)
        {
            Touch();
            _translated += fragment;
            line = Snapshot();
        }
        LineUpdated?.Invoke(line);
    }

    public void TurnComplete()
    {
        TranscriptLine? closed;
        lock (_gate) closed = Close();
        if (closed is not null) LineClosed?.Invoke(closed);
    }

    /// <summary>
    /// Repousse la fermeture par pause de la ligne ouverte (sans rien y ajouter) : appelé à chaque trame de la queue de
    /// parole, pendant laquelle les derniers mots sont encore attendus. Sans ligne ouverte, ne fait rien.
    /// </summary>
    public void KeepOpen()
    {
        lock (_gate)
        {
            if (_open) _last = time.GetUtcNow();
        }
    }

    public void Tick()
    {
        TranscriptLine? closed = null;
        lock (_gate)
        {
            if (_open && time.GetUtcNow() - _last >= pauseGap) closed = Close();
        }
        if (closed is not null) LineClosed?.Invoke(closed);
    }

    private void Touch()
    {
        var now = time.GetUtcNow();
        if (!_open)
        {
            _open = true;
            _id = Guid.NewGuid();
            _start = now;
        }
        _last = now;
    }

    private TranscriptLine Snapshot() => new(_id, _start, lane, _translated, _original, _language);

    private TranscriptLine? Close()
    {
        if (!_open) return null;
        var line = Snapshot();
        _open = false;
        _original = "";
        _translated = "";
        _language = null;
        return line.Translated.Length == 0 && line.Original.Length == 0 ? null : line;
    }
}
