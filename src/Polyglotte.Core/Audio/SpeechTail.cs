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
    private readonly object _lock = new();
    private readonly ITimer _stallTimer;
    private readonly ITimer _frameTimer;
    private bool _speechPending; // parole envoyée depuis la dernière queue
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
        _stallTimer = time.CreateTimer(_ => OnStall(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _frameTimer = time.CreateTimer(_ => OnFrameDue(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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

    private void OnStall()
    {
        lock (_lock) StartLocked();
    }

    private void StartLocked()
    {
        if (_disposed || !_speechPending) return;
        _speechPending = false;
        _stallTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (_frames == 0) return;
        _left = _frames;
        SendOneLocked();
        if (_left > 0) _frameTimer.Change(FramePeriod, FramePeriod);
    }

    private void OnFrameDue()
    {
        lock (_lock)
        {
            if (_disposed || _left == 0) return; // échéance périmée (annulée entre-temps)
            SendOneLocked();
        }
    }

    private void SendOneLocked()
    {
        try { _sendSilence(new byte[AudioConstants.InputFrameBytes]); }
        catch (Exception) { /* un envoi défaillant n'arrête pas la minuterie */ }
        if (--_left == 0) _frameTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    private void StopFlushing()
    {
        _left = 0;
        _frameTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _left = 0;
            _speechPending = false;
        }
        _stallTimer.Dispose();
        _frameTimer.Dispose();
    }
}
