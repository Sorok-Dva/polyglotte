namespace Polyglotte.Core.Modes;

/// <summary>
/// Décide ce qui part vers Discord (traduction, voix brute, rien), avec repli automatique en Direct
/// quand la voie de traduction est en panne. Thread-safe ; les événements sont levés hors du verrou.
/// </summary>
public sealed class VoiceModeController
{
    private readonly TimeProvider _time;
    private readonly TimeSpan _fallbackDelay;
    private readonly TimeSpan _recoveryDelay;
    private readonly object _gate = new();

    private VoiceMode _requested = VoiceMode.Translate;
    private VoiceMode _effective = VoiceMode.Translate;
    private VoiceMode _lastNonMute = VoiceMode.Translate;
    private string? _fallbackReason;
    private bool _healthy = true;
    private string? _lastReason;
    private long _healthSince;
    private readonly Queue<Action> _queue = new();
    private bool _draining;
    private ITimer? _timer;

    public VoiceModeController(TimeProvider time, TimeSpan fallbackDelay, TimeSpan recoveryDelay)
    {
        _time = time;
        _fallbackDelay = fallbackDelay;
        _recoveryDelay = recoveryDelay;
        _healthSince = time.GetTimestamp();
    }

    public event Action<VoiceMode>? EffectiveChanged;
    public event Action<Cue>? CueRequested;

    public VoiceMode Requested { get { lock (_gate) return _requested; } }
    public VoiceMode Effective { get { lock (_gate) return _effective; } }
    public string? FallbackReason { get { lock (_gate) return _fallbackReason; } }

    public void SetRequested(VoiceMode m)
    {
        lock (_gate)
        {
            if (ModeCues.For(_requested, m) is not { } cue) return;
            Run(() => Transition(m, cue));
        }
        Drain();
    }

    public void ToggleMute()
    {
        lock (_gate)
        {
            if (_requested == VoiceMode.Mute) Run(() => Transition(_lastNonMute, Cue.Unmuted));
            else Run(() => Transition(VoiceMode.Mute, Cue.Muted));
        }
        Drain();
    }

    public void ToggleDirect()
    {
        lock (_gate)
        {
            if (_requested == VoiceMode.Direct) Run(() => Transition(VoiceMode.Translate, Cue.ManualTranslate));
            else Run(() => Transition(VoiceMode.Direct, Cue.ManualDirect));
        }
        Drain();
    }

    public void ReportLaneHealth(bool healthy, string? reason)
    {
        lock (_gate)
        {
            if (healthy != _healthy)
            {
                _healthy = healthy;
                _healthSince = _time.GetTimestamp();
            }
            _lastReason = reason;
            Run(() =>
            {
                if (!healthy && _requested == VoiceMode.Translate && _effective == VoiceMode.Direct)
                    _fallbackReason = reason;
                return Evaluate();
            });
        }
        Drain();
    }

    private void OnTimer()
    {
        lock (_gate) Run(Evaluate);
        Drain();
    }

    // Applique une mutation d'état (verrou tenu) et met en file, dans l'ordre de décision, les notifications.
    private void Run(Func<List<Cue>> mutate)
    {
        var before = _effective;
        var cues = mutate();
        Reschedule();
        if (_effective != before)
        {
            var eff = _effective;
            _queue.Enqueue(() => Raise(EffectiveChanged, h => h(eff)));
        }
        foreach (var c in cues)
        {
            var cue = c;
            _queue.Enqueue(() => Raise(CueRequested, h => h(cue)));
        }
    }

    // Un seul vidangeur à la fois, hors du verrou d'état : les abonnés voient les événements dans l'ordre de décision,
    // et un abonné qui rappelle le contrôleur ne provoque ni verrou mort ni réentrance (ses événements sont ajoutés à la file).
    private void Drain()
    {
        lock (_gate)
        {
            if (_draining) return;
            _draining = true;
        }
        while (true)
        {
            Action next;
            lock (_gate)
            {
                if (_queue.Count == 0) { _draining = false; return; }
                next = _queue.Dequeue();
            }
            next();
        }
    }

    private static void Raise<T>(T? ev, Action<T> invoke) where T : Delegate
    {
        if (ev is null) return;
        foreach (var h in ev.GetInvocationList())
        {
            try { invoke((T)h); } catch { /* un abonné défaillant ne doit pas casser le contrôleur */ }
        }
    }

    private List<Cue> Transition(VoiceMode newRequested, Cue cue)
    {
        if (_requested != VoiceMode.Mute) _lastNonMute = _requested;
        _requested = newRequested;
        _fallbackReason = null;
        _effective = newRequested;
        if (newRequested == VoiceMode.Translate && !_healthy && Elapsed() >= _fallbackDelay)
        {
            _effective = VoiceMode.Direct;
            _fallbackReason = _lastReason;
            if (cue == Cue.ManualTranslate) return new() { Cue.FallbackToDirect };
            return new() { cue, Cue.FallbackToDirect };
        }
        return new() { cue };
    }

    private List<Cue> Evaluate()
    {
        if (_requested != VoiceMode.Translate) return new();
        if (_effective == VoiceMode.Translate && !_healthy && Elapsed() >= _fallbackDelay)
        {
            _effective = VoiceMode.Direct;
            _fallbackReason = _lastReason;
            return new() { Cue.FallbackToDirect };
        }
        if (_effective == VoiceMode.Direct && _healthy && Elapsed() >= _recoveryDelay)
        {
            _effective = VoiceMode.Translate;
            _fallbackReason = null;
            return new() { Cue.BackToTranslate };
        }
        return new();
    }

    private TimeSpan Elapsed() => _time.GetElapsedTime(_healthSince);

    private void Reschedule()
    {
        _timer?.Dispose();
        _timer = null;
        if (_requested != VoiceMode.Translate) return;
        TimeSpan? delay = null;
        if (_effective == VoiceMode.Translate && !_healthy) delay = _fallbackDelay - Elapsed();
        else if (_effective == VoiceMode.Direct && _healthy) delay = _recoveryDelay - Elapsed();
        if (delay is { } d)
            _timer = _time.CreateTimer(_ => OnTimer(), null, d < TimeSpan.Zero ? TimeSpan.Zero : d, Timeout.InfiniteTimeSpan);
    }
}
