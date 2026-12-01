using Polyglotte.Core;
using System.Runtime.InteropServices;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Capture de Discord par un « process tap » Core Audio (pa_tap_open_bundle_prefix « com.hnc.Discord ») : tous ses
/// processus, aides comprises (PTB et Canary aussi). La bibliothèque suit les processus qui apparaissent et
/// disparaissent (événements attaché / détaché). Audio float32 stéréo à la fréquence du tap → trames 16 kHz de 100 ms
/// et niveau, comme sous Windows. Autorisation refusée : <see cref="ProblemKey"/> le signale, sans planter ; un tap
/// refusé à l'ouverture est retenté toutes les 10 s (l'autorisation peut être donnée entre-temps).
/// « Voix originales » sous 100 % (<see cref="SetOriginalVolume"/>, avec un <see cref="MacOriginalReplay"/>) : la
/// relecture dans le casque est ouverte d'abord ; une fois qu'elle joue, le tap est rouvert avec PA_TAP_OPTION_MUTE
/// (Discord coupé) et l'audio capturé y est rejoué à ce volume. Si elle tombe, le tap est rouvert sans coupure après au
/// plus 1 s de grâce (Discord n'est jamais coupé sans relecture) ; à 100 %, aussi. Fermer le tap (ou quitter l'appli :
/// le tap est privé) rend le son à Discord.
/// </summary>
internal sealed unsafe class MacDiscordCapture : IAppAudioCapture
{
    public const string BundlePrefix = "com.hnc.Discord";
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

    private readonly CallbackContext _context;
    private readonly object _gate = new();
    private readonly SerialPoster _events = new();
    private readonly CaptureQueue _queue;
    private readonly MacOriginalReplay? _replay;
    private volatile bool _wantMute; // réglage demandé : Discord coupé et rejoué
    private Timer? _graceTimer; // sous _gate : réévaluation à la fin de la grâce
    private bool _openedMute; // sous _gate : le tap ouvert coupe Discord
    private IntPtr _handle; // publié sous _gate ; lu sans verrou par les rafraîchissements
    private Task? _opening;
    private Timer? _retry;
    private bool _started;
    private bool _openInProgress; // sous _gate : un appel natif d'ouverture tourne (hors verrou)
    private bool _disposeFinished; // sous _gate : Dispose a rendu la main en laissant le contexte à l'ouvreur
    private int _disposed;
    private volatile bool _attached;
    private volatile string? _problemKey;
    private string? _lastLogged; // dernier problème journalisé : une ligne par changement d'état, pas toutes les 10 s

    // Thread de la file uniquement.
    private (int Rate, int Channels) _format;
    private PcmConverter? _converter;
    private readonly FrameChunker _chunker = new(AudioConstants.InputFrameBytes);

    /// <param name="replay">Relecture des voix originales (null : le volume de Discord n'est jamais touché).</param>
    public MacDiscordCapture(MacOriginalReplay? replay = null)
    {
        _replay = replay;
        if (replay is not null) replay.HealthChanged += () => _events.Post(ApplyMute);
        _context = new CallbackContext(this, "Capture de Discord");
        _queue = new CaptureQueue("Discord (Core Audio)", OnBlock);
    }

    /// <summary>Levé sur le thread de la file de capture. Aucun événement une fois Dispose commencé.</summary>
    public event Action<byte[]>? Frame16k;
    /// <summary>Levé sur le thread de la file de capture.</summary>
    public event Action<double>? Level;
    /// <summary>Levé sur un thread du pool, dans l'ordre (ne pas y appeler Dispose de façon bloquante).</summary>
    public event Action<bool>? AttachedChanged;

    public bool Attached => _attached;

    public string? ProblemKey => _problemKey;

    /// <summary>Dernier état d'ouverture (PA_TAP_*) et dernier message (autotest, journaux).</summary>
    public int LastOpenStatus { get; private set; } = -1;

    public string? LastMessage { get; private set; }

    /// <summary>
    /// Sous 1 : Discord est coupé par le tap et rejoué dans le casque à ce volume ; à 1, le tap est rouvert sans coupure.
    /// Non bloquant (la réouverture se fait sur le pool), tout thread.
    /// </summary>
    public void SetOriginalVolume(float volume)
    {
        if (_replay is null || Volatile.Read(ref _disposed) != 0) return;
        var v = OriginalVoices.Normalize(volume);
        _replay.Volume = v;
        var mute = v < 1f;
        if (mute == _wantMute) return;
        _wantMute = mute;
        // Baisse : la relecture s'ouvre d'abord, ApplyMute coupera Discord quand elle jouera. Retour à 100 % : elle
        // s'arrête une fois le tap rouvert sans coupure (StopReplayIfUnmuted), sans trou de son.
        if (mute) _replay.Wanted = true;
        _events.Post(ApplyMute);
    }

    /// <summary>Sous _gate : plus de baisse et Discord n'est pas coupé par un tap ouvert : la relecture s'arrête.</summary>
    private void StopReplayIfUnmuted()
    {
        if (_replay is { Wanted: true } && !_wantMute && (_handle == IntPtr.Zero || !_openedMute)) _replay.Wanted = false;
    }

    /// <summary>Coupure voulue pour un tap qui coupe déjà Discord (<paramref name="tapMuted"/>) ou non.</summary>
    private bool DesiredMute(bool tapMuted) => _wantMute && _replay is not null && _replay.MuteAllowed(tapMuted);

    /// <summary>
    /// File d'événements : rouvre le tap si sa coupure ne correspond plus au réglage et à l'état de la relecture.
    /// Pendant une ouverture en cours, l'ouvreur relance ce contrôle à son retour. Même contrat que
    /// <see cref="OpenOnce"/> face à Dispose.
    /// </summary>
    private void ApplyMute()
    {
        IntPtr old;
        lock (_gate)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_started || _openInProgress) return;
            StopReplayIfUnmuted();
            if (_handle == IntPtr.Zero) return; // pas de tap : la prochaine ouverture lira le réglage
            if (DesiredMute(_openedMute) == _openedMute)
            {
                // Relecture tombée, Discord encore coupé : on réévalue à la fin de la grâce.
                if (_openedMute && _replay?.GraceRemaining is { } remaining)
                {
                    _graceTimer?.Dispose();
                    _graceTimer = new Timer(_ => _events.Post(ApplyMute), null,
                        remaining + TimeSpan.FromMilliseconds(20), Timeout.InfiniteTimeSpan);
                }
                return;
            }
            old = _handle;
            _handle = IntPtr.Zero;
            _openInProgress = true; // Dispose laisse alors le contexte à OpenOnce
        }
        // Hors verrou et hors rappel : la fermeture attend les rappels en cours (aucun n'attend ce verrou).
        var rc = PaNative.TapClose(old);
        if (rc != PaNative.Ok) _context.KeepForever($"fermeture du tap : {PaNative.Describe(rc, PaNative.LastError())}");
        PostRefresh();
        OpenOnce();
    }

    /// <summary>Ouvre le tap sur un thread du pool (ne bloque pas). À appeler après l'abonnement aux événements.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        lock (_gate)
        {
            if (_started) return;
            _started = true;
        }
        BeginOpen();
    }

    private void BeginOpen()
    {
        lock (_gate)
        {
            _retry?.Dispose();
            _retry = null;
            if (Volatile.Read(ref _disposed) != 0 || _handle != IntPtr.Zero || _openInProgress) return;
            _openInProgress = true;
            _opening = Task.Run(OpenOnce);
            _opening.Forget(e => MacDiagnostics.Warn($"Capture de Discord : ouverture en échec : {e.Message}"));
        }
    }

    /// <summary>
    /// Thread du pool. L'appel natif se fait hors verrou (il peut durer, ex. pendant la demande d'autorisation de
    /// macOS) : Dispose n'attend donc qu'un temps borné. Si Dispose a commencé entre-temps, c'est l'ouvreur qui
    /// referme le tap, puis libère le contexte si Dispose le lui a laissé.
    /// </summary>
    private void OpenOnce()
    {
        var handle = IntPtr.Zero;
        var status = PaNative.TapError;
        string? error = null;
        var mute = DesiredMute(tapMuted: false); // coupé seulement si la relecture joue déjà
        try
        {
            // Sans coupure : la fonction d'origine, comme avant le réglage « Voix originales ».
            handle = mute
                ? PaNative.TapOpenBundlePrefixEx(BundlePrefix, PaNative.TapOptionMute, &OnAudio, &OnEvent, _context.Pointer, out status)
                : PaNative.TapOpenBundlePrefix(BundlePrefix, &OnAudio, &OnEvent, _context.Pointer, out status);
            if (handle == IntPtr.Zero) error = PaNative.LastError();
        }
        catch (Exception e)
        {
            error = e.Message;
        }

        var closeNow = false;
        lock (_gate)
        {
            LastOpenStatus = status;
            if (Volatile.Read(ref _disposed) == 0)
            {
                _openInProgress = false;
                if (handle != IntPtr.Zero)
                {
                    _handle = handle;
                    _openedMute = mute;
                    if (_replay is not null) _replay.Feeding = mute;
                    StopReplayIfUnmuted();
                    _problemKey = null;
                    Report(null, $"Capture de Discord : tap ouvert (état {status}{(mute ? ", Discord coupé et rejoué" : "")}).");
                    PostRefresh(); // relit l'état réel quand il s'exécute (un événement peut l'avoir précédé)
                    if (DesiredMute(mute) != mute) _events.Post(ApplyMute); // réglage ou relecture changés entre-temps
                    return;
                }
                if (_replay is not null) _replay.Feeding = false; // pas de tap : Discord n'est pas coupé
                StopReplayIfUnmuted();
                LastMessage = error;
                _problemKey = status switch
                {
                    PaNative.TapPermissionDenied => PlatformProblemKeys.AppAudioPermissionDenied,
                    PaNative.TapUnsupportedOs => PlatformProblemKeys.AppAudioUnsupported,
                    _ => PlatformProblemKeys.AppAudioFailed,
                };
                Report(_problemKey, $"Capture de Discord : ouverture impossible (état {status}) : {error ?? "sans détail"}" +
                    (status == PaNative.TapUnsupportedOs ? "" : $" ; nouvel essai toutes les {RetryDelay.TotalSeconds:0} s."));
                if (status != PaNative.TapUnsupportedOs)
                    _retry = new Timer(_ => BeginOpen(), null, RetryDelay, Timeout.InfiniteTimeSpan);
                return;
            }
            // Dispose a commencé pendant l'ouverture : rien n'est publié.
            if (handle != IntPtr.Zero) closeNow = true; // _openInProgress reste vrai jusqu'à la fermeture
            else _openInProgress = false;
        }

        var closeOk = true;
        if (closeNow)
        {
            // Thread du pool, hors verrou et hors rappel : la fermeture peut attendre les rappels en cours.
            var rc = PaNative.TapClose(handle);
            closeOk = rc == PaNative.Ok;
            if (!closeOk) _context.KeepForever($"fermeture du tap : {PaNative.Describe(rc, PaNative.LastError())}");
        }
        bool freeNow;
        lock (_gate)
        {
            _openInProgress = false;
            freeNow = _disposeFinished;
        }
        if (freeNow && closeOk) _context.Free(); // sans effet si le contexte est gardé pour toujours
    }

    /// <summary>Journalise une fois par changement d'état (sous _gate ou depuis la file d'événements).</summary>
    private void Report(string? state, string message)
    {
        var key = state ?? "ok";
        if (key == _lastLogged) return;
        _lastLogged = key;
        MacDiagnostics.Warn(message);
    }

    // File d'événements de la bibliothèque : ne fait que noter et poster, dans l'ordre.
    private void OnNativeEvent(int evt, string message)
    {
        LastMessage = message;
        switch (evt)
        {
            case PaNative.EventTapAttached:
                _problemKey = null;
                break;
            case PaNative.EventPermissionDenied:
                _problemKey = PlatformProblemKeys.AppAudioPermissionDenied;
                break;
            case PaNative.EventError:
                _problemKey = PlatformProblemKeys.AppAudioFailed;
                break;
        }
        var problem = _problemKey;
        _events.Post(() =>
        {
            lock (_gate) Report(problem, $"Capture de Discord : événement {evt} : {message}");
        });
        PostRefresh();
    }

    /// <summary>
    /// Met à jour <see cref="Attached"/> d'après l'état réel du tap (pa_tap_is_attached), lu au moment où l'action
    /// s'exécute dans la file ordonnée : le dernier rafraîchissement donne toujours l'état final.
    /// </summary>
    private void PostRefresh() => _events.Post(() =>
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var handle = Volatile.Read(ref _handle);
        // Une poignée périmée (fermée entre-temps) renvoie PA_ERR_INVALID_ARG : non attaché.
        var attached = handle != IntPtr.Zero && PaNative.TapIsAttached(handle) == 1;
        if (_attached == attached) return;
        _attached = attached;
        AttachedChanged?.Invoke(attached);
    });

    // Thread de la file de capture.
    private void OnBlock(ReadOnlyMemory<float> samples, int channels, double sampleRate)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _replay?.Push(samples.Span, channels, sampleRate); // format retenu ; rejoué seulement si le tap coupe Discord
        var rate = (int)Math.Round(sampleRate);
        if (_converter is null || _format != (rate, channels))
        {
            // Le tap peut être reconstruit à une autre fréquence (processus Discord apparus ou disparus).
            _converter = new PcmConverter(new PcmFormat(rate, channels, PcmEncoding.Float32), AudioConstants.InputSampleRate);
            _format = (rate, channels);
        }
        var pcm16 = _converter.Convert(MemoryMarshal.AsBytes(samples.Span));
        if (pcm16.Length == 0) return;
        foreach (var frame in _chunker.Push(pcm16))
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            Level?.Invoke(Levels.RmsDbfs(frame));
            Frame16k?.Invoke(frame);
        }
    }

    [UnmanagedCallersOnly]
    private static void OnAudio(IntPtr ctx, float* samples, int frames, int channels, double sampleRate)
    {
        try
        {
            if (CallbackContext.Target<MacDiscordCapture>(ctx) is { } capture) capture._queue.Push(samples, frames, channels, sampleRate);
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }

    [UnmanagedCallersOnly]
    private static void OnEvent(IntPtr ctx, int evt, byte* message)
    {
        try
        {
            CallbackContext.Target<MacDiscordCapture>(ctx)?.OnNativeEvent(evt, PaNative.Message(message));
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }

    /// <summary>
    /// Bloque au plus ~3 s pour une ouverture en cours (puis la laisse se refermer d'elle-même), plus l'arrêt du tap :
    /// hors de l'interface.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Task? opening;
        lock (_gate)
        {
            _retry?.Dispose();
            _retry = null;
            _graceTimer?.Dispose();
            _graceTimer = null;
            opening = _opening;
        }
        try { opening?.Wait(TimeSpan.FromSeconds(3)); } catch { /* journalisé par OpenOnce */ }

        IntPtr handle;
        bool openerOwnsContext;
        lock (_gate)
        {
            handle = _handle;
            _handle = IntPtr.Zero;
            openerOwnsContext = _openInProgress;
            _disposeFinished = true;
        }
        if (handle != IntPtr.Zero)
        {
            // Hors verrou : la fermeture attend les rappels en cours (aucun n'attend ce verrou).
            var rc = PaNative.TapClose(handle);
            if (rc != PaNative.Ok) _context.KeepForever($"fermeture du tap : {PaNative.Describe(rc, PaNative.LastError())}");
        }
        _queue.Dispose();
        _replay?.Dispose(); // après la fermeture du tap : Discord n'est plus coupé
        _attached = false;
        if (openerOwnsContext)
            MacDiagnostics.Warn("Capture de Discord : ouverture encore en cours à la fermeture ; le tap sera refermé à son retour.");
        else
            _context.Free(); // sans effet si le contexte est gardé pour toujours
    }
}
