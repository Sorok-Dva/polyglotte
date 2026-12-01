namespace Polyglotte.Core.Audio;

/// <param name="Silence">Durée du silence numérique envoyé après la parole (0 : aucun).</param>
/// <param name="StallDelay">
/// Sans nouvelle trame de parole pendant ce délai, la parole est tenue pour finie même si la porte ne s'est pas fermée
/// (Discord ne livre plus aucune trame quand il se tait).
/// </param>
public sealed record SpeechTailOptions(TimeSpan Silence, TimeSpan StallDelay)
{
    /// <summary>Valeurs retenues d'après les mesures (tools/LatencyBench) : 2 s de silence, arrêt du flux à 300 ms.</summary>
    public static SpeechTailOptions Default { get; } = new(TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(300));
}

/// <summary>
/// Queue de parole : le modèle de traduction en continu garde les derniers mots tant qu'il ne reçoit pas d'audio
/// après eux. Quand la parole s'arrête (porte refermée, ou plus aucune trame depuis <see cref="SpeechTailOptions.StallDelay"/>),
/// on envoie donc du silence numérique (trames de <see cref="AudioConstants.FrameMs"/> ms à zéro) au rythme réel pendant
/// <see cref="SpeechTailOptions.Silence"/>. Une reprise de la parole annule la queue. (<c>audioStreamEnd</c> ne vide pas
/// ces derniers mots : mesuré, il n'est donc pas envoyé.)
/// C'est la seule exception à « jamais de silence envoyé » : bornée, une fois par fin de parole, et facturée.
/// </summary>
/// <remarks>Thread-safe. L'envoi est appelé sous verrou (ordre garanti avec la parole) : il ne doit pas bloquer.</remarks>
public sealed class SpeechTail : IDisposable
{
    private static readonly TimeSpan FramePeriod = TimeSpan.FromMilliseconds(AudioConstants.FrameMs);

    private readonly int _frames;
    private readonly TimeSpan _stallDelay;
    private readonly Action<byte[]> _sendSilence;
    private readonly TimeProvider _time;
    private readonly object _lock = new();
    private readonly ITimer _stallTimer;
    private ITimer? _frameTimer; // une minuterie par queue, dont l'état est sa génération
    private bool _speechPending; // parole envoyée depuis la dernière queue
    private long _lastSpeechTs;
    private int _generation; // change à chaque parole, queue, annulation : un rappel d'une autre génération est périmé
    private int _left;
    private bool _disposed;

    /// <param name="sendSilence">Envoie une trame de silence (la voie prend possession du tableau).</param>
    public SpeechTail(SpeechTailOptions options, TimeProvider time, Action<byte[]> sendSilence)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(sendSilence);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Silence, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.StallDelay, TimeSpan.Zero);
        _frames = (int)Math.Ceiling(options.Silence / FramePeriod);
        _stallDelay = options.StallDelay;
        _sendSilence = sendSilence;
        _time = time;
        _stallTimer = time.CreateTimer(_ => OnStall(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public bool IsFlushing
    {
        get { lock (_lock) return _left > 0; }
    }

    /// <summary>Une trame de parole vient d'être transmise (avant de la soumettre) : annule la queue en cours.</summary>
    public void Speech()
    {
        lock (_lock)
        {
            if (_disposed) return;
            StopFlushing();
            _speechPending = true;
            _lastSpeechTs = _time.GetTimestamp();
            _stallTimer.Change(_stallDelay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>La porte s'est refermée : la queue part tout de suite, s'il y a eu de la parole depuis la dernière.</summary>
    public void SpeechEnded()
    {
        lock (_lock) StartLocked();
    }

    /// <summary>Annule la queue en cours et oublie la parole en attente (changement de mode, arrêt).</summary>
    public void Cancel()
    {
        lock (_lock)
        {
            StopFlushing();
            _speechPending = false;
            _stallTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    // Échéance en avance (minuteries Windows ~15,6 ms face au Stopwatch) ou rappel parti juste avant qu'une nouvelle
    // trame de parole ne réarme la minuterie : on réarme pour le reste plutôt que d'abandonner. Sur la voie entrante,
    // c'est souvent le seul déclencheur (Discord ne livre plus rien quand il se tait).
    private void OnStall()
    {
        lock (_lock)
        {
            if (_disposed || !_speechPending) return;
            var elapsed = _time.GetElapsedTime(_lastSpeechTs);
            if (elapsed < _stallDelay)
            {
                _stallTimer.Change(_stallDelay - elapsed, Timeout.InfiniteTimeSpan);
                return;
            }
            StartLocked();
        }
    }

    private void StartLocked()
    {
        if (_disposed || !_speechPending) return;
        _speechPending = false;
        _stallTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (_frames == 0) return;
        _left = _frames;
        var generation = ++_generation;
        SendOneLocked();
        if (_left > 0) _frameTimer = _time.CreateTimer(g => OnFrameDue((int)g!), generation, FramePeriod, FramePeriod);
    }

    private void OnFrameDue(int generation)
    {
        lock (_lock)
        {
            if (_disposed || generation != _generation || _left == 0) return; // échéance d'une queue annulée ou finie
            SendOneLocked();
        }
    }

    private void SendOneLocked()
    {
        try { _sendSilence(new byte[AudioConstants.InputFrameBytes]); }
        catch (Exception) { /* un envoi défaillant n'arrête pas la minuterie */ }
        if (--_left == 0) StopFlushing();
    }

    private void StopFlushing()
    {
        _left = 0;
        _generation++;
        _frameTimer?.Dispose();
        _frameTimer = null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _speechPending = false;
            StopFlushing();
        }
        _stallTimer.Dispose();
    }
}
