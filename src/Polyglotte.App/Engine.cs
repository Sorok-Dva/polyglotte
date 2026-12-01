using Polyglotte.Core;
using Polyglotte.App.Logging;
using Polyglotte.App.Pipelines;
using Polyglotte.Core.Billing;
using Polyglotte.Core.Config;
using Polyglotte.Core.Gemini;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Metrics;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Core.Transcripts;
using Polyglotte.Platform;
using Cue = Polyglotte.Core.Modes.Cue;

namespace Polyglotte.App;

/// <summary>
/// Assemble les voies Gemini, les modes, l'audio du système (<see cref="IPlatformServices"/>), les transcriptions et le coût pour un jeu de
/// paramètres donné. Un changement de paramètres structurel (périphérique, langue…) recrée le moteur.
/// </summary>
/// <remarks>
/// Les propriétés d'état sont lisibles depuis n'importe quel thread (l'interface les interroge à intervalle
/// régulier). <see cref="TranscriptChanged"/> est levé sur un thread de fond. <see cref="Start"/> et
/// <see cref="DisposeAsync"/> ouvrent/ferment des périphériques : à appeler hors du thread de l'interface.
/// </remarks>
public sealed class Engine : IAsyncDisposable
{
    public static readonly TimeSpan FallbackDelay = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan RecoveryDelay = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan PauseGap = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan DevicesDebounce = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LostRetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TeardownStepTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan DropLogInterval = TimeSpan.FromSeconds(10);

    private readonly AppSettings _settings;
    private readonly IAudioDeviceCatalog _catalog;
    private readonly IPlatformServices _platform;
    private readonly TranslationLane _outLane;
    private readonly TranslationLane _inLane;
    private readonly CostMeter _cost;
    private readonly LatencyTracker _latency = new(TimeProvider.System);
    private readonly TranscriptAssembler _outTranscripts;
    private readonly TranscriptAssembler _inTranscripts;
    private readonly OutboundPipeline _outbound;
    private readonly InboundPipeline? _inbound;
    private readonly SerialWorker _cueWorker = new();
    private readonly ICuePlayer _cues;
    private readonly object _reconcileLock = new();
    // Sérialise l'aiguillage : après la mise en Muet de l'arrêt, plus aucun changement de mode ne le rouvre.
    private readonly object _switchLock = new();
    // Levé à la fin de la première réconciliation de Start : le casque des sons est alors connu.
    private readonly ManualResetEventSlim _ready = new();
    private static readonly TimeSpan CueReadyTimeout = TimeSpan.FromSeconds(3);
    private readonly Timer _reconcileTimer;
    private Timer? _tickTimer;
    private Timer? _dropTimer;
    private volatile string? _headsetId;
    private volatile string? _headsetStatus;
    private bool _headsetChecked; // sous _reconcileLock
    private readonly List<Action> _detach = new(); // désabonnements faits à la libération
    private int _disposed;

    /// <param name="initialRequested">Mode demandé au démarrage (Muet forcé si la voie sortante est désactivée).</param>
    /// <param name="lastNonMute">« Mode précédent » que <c>Ctrl+Alt+M</c> rétablit si l'on démarre en Muet.</param>
    /// <param name="discordVolumeJournal">
    /// Lecture et enregistrement de la baisse de Discord à restaurer après un arrêt brutal (Windows) ; null : le volume
    /// des voix originales n'est jamais réglé.
    /// </param>
    public Engine(
        AppSettings settings, string apiKey, IPlatformServices platform,
        VoiceMode initialRequested = VoiceMode.Translate, VoiceMode lastNonMute = VoiceMode.Translate,
        (Func<AppVolumeRestore?> Read, Action<AppVolumeRestore?> Write)? discordVolumeJournal = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrEmpty(apiKey);
        _settings = settings;
        _catalog = platform.Devices;
        _platform = platform;
        _cost = new CostMeter(settings.FreeTier);

        Func<ILiveSession> sessions = () => new GeminiLiveSession(() => new ClientWebSocketTransport(), apiKey, TimeProvider.System);
        _outLane = new TranslationLane(LaneId.Outbound, LaneOptionsFor(settings, settings.OutboundTarget, echo: true), sessions, TimeProvider.System);
        _inLane = new TranslationLane(LaneId.Inbound, LaneOptionsFor(settings, settings.InboundTarget, echo: false), sessions, TimeProvider.System);
        _outTranscripts = new TranscriptAssembler(LaneId.Outbound, TimeProvider.System, PauseGap);
        _inTranscripts = new TranscriptAssembler(LaneId.Inbound, TimeProvider.System, PauseGap);
        Wire(_outLane, _outTranscripts);
        Wire(_inLane, _inTranscripts);

        Controller = new VoiceModeController(TimeProvider.System, FallbackDelay, RecoveryDelay);
        // Mode initial posé avant l'abonnement aux sons : pas de son au démarrage. En Muet, on passe d'abord
        // par le mode précédent pour que le contrôleur s'en souvienne (démutage vers Direct après reconstruction).
        var initial = settings.OutboundEnabled ? initialRequested : VoiceMode.Mute;
        if (initial == VoiceMode.Mute && lastNonMute == VoiceMode.Direct) Controller.SetRequested(VoiceMode.Direct);
        if (initial != Controller.Requested) Controller.SetRequested(initial);

        _reconcileTimer = new Timer(_ => Reconcile(), null, Timeout.Infinite, Timeout.Infinite);
        _outbound = new OutboundPipeline(settings, platform, _outLane, Controller, _latency, ScheduleRetryAfterLoss);
        // Casque relu à chaque ouverture (macOS : relecture des voix originales quand Discord est coupé).
        var originalVoices = discordVolumeJournal is { } journal
            ? new OriginalVoicesHost(() => _headsetId, journal.Read, journal.Write)
            : null;
        if (settings.InboundEnabled) _inbound = new InboundPipeline(settings, platform, _inLane, ScheduleRetryAfterLoss, originalVoices);
        // Casque relu à chaque son : un casque rallumé resservira sans réouverture.
        _cues = platform.CreateCuePlayer(() => _headsetId);

        Controller.EffectiveChanged += OnEffectiveChanged;
        Controller.CueRequested += OnCueRequested;
        _detach.Add(() =>
        {
            Controller.EffectiveChanged -= OnEffectiveChanged;
            Controller.CueRequested -= OnCueRequested;
        });
        _outbound.Switch.Mode = Controller.Effective;
    }

    public VoiceModeController Controller { get; }

    public bool OutboundEnabled => _settings.OutboundEnabled;
    public bool InboundEnabled => _settings.InboundEnabled;

    public LaneState OutboundState => _outLane.State;
    public LaneState InboundState => _inLane.State;

    /// <summary>Vrai si Gemini a refusé la clé (une des voies est en échec définitif).</summary>
    public bool KeyRefused => IsFailed(_outLane, LaneFailureKind.AuthRejected) || IsFailed(_inLane, LaneFailureKind.AuthRejected);

    /// <summary>Vrai si une voie est tombée en panne interne (à ne pas confondre avec une clé refusée).</summary>
    public bool InternalError => IsFailed(_outLane, LaneFailureKind.Internal) || IsFailed(_inLane, LaneFailureKind.Internal);

    private static bool IsFailed(TranslationLane lane, LaneFailureKind kind) => lane.State == LaneState.Failed && lane.FailureKind == kind;

    public string OutboundStateKey => LaneStatusKeys.Label(_outLane.State, _outLane.FailureKind);
    public string InboundStateKey => LaneStatusKeys.Label(_inLane.State, _inLane.FailureKind);
    public LaneFailureKind InboundFailureKind => _inLane.FailureKind;

    public double MicLevelDbfs => _outbound.MicLevel.Dbfs;
    public double DiscordLevelDbfs => _inbound?.DiscordLevel.Dbfs ?? double.NegativeInfinity;
    public bool DiscordAttached => _inbound?.DiscordAttached ?? false;

    /// <summary>Délai moyen (10 dernières phrases) entre le début de la parole et le début de la traduction.</summary>
    public TimeSpan? OutboundLatency => _latency.Average;

    public decimal SessionCost => _cost.SessionCost;

    public float DubVolume
    {
        get => _inbound?.DubVolume ?? _settings.DubVolume;
        set { if (_inbound is not null) _inbound.DubVolume = value; }
    }

    /// <summary>Volume des voix originales de Discord (0..1), appliqué à chaud ; sans effet si la voie est désactivée.</summary>
    public float OriginalVoicesVolume
    {
        get => _inbound?.OriginalVoicesVolume ?? _settings.OriginalVoicesVolume;
        set { if (_inbound is not null) _inbound.OriginalVoicesVolume = value; }
    }

    /// <summary>Clés de texte des problèmes de périphériques à afficher (micro introuvable…).</summary>
    public IReadOnlyList<string> DeviceProblems
    {
        get
        {
            var list = new List<string>(4);
            void Add(string? s) { if (s is not null && !list.Contains(s)) list.Add(s); }
            Add(_outbound.Mic.Status);
            Add(_outbound.Cable.Status);
            Add(_headsetStatus);
            Add(_inbound?.Dub?.Status);
            Add(_inbound?.DiscordProblem);
            return list;
        }
    }

    /// <summary>Ligne de transcription mise à jour (<c>closed</c> = faux) ou terminée. Levé sur un thread de fond, hors ordre possible.</summary>
    public event Action<TranscriptLine, bool>? TranscriptChanged;

    /// <summary>Ouvre les périphériques et active les voies. Bloquant : hors du thread de l'interface.</summary>
    public void Start()
    {
        // Avant la première réconciliation : une réponse rapide à la demande d'accès au micro n'est pas manquée.
        _platform.PermissionChanged += OnPermissionChanged;
        Reconcile();
        _ready.Set();
        _catalog.DevicesChanged += OnDevicesChanged;
        if (_settings.OutboundEnabled) Observe(_outLane.EnableAsync(), "activation de la voie sortante");
        if (_inbound is not null)
        {
            Observe(_inLane.EnableAsync(), "activation de la voie entrante");
            _inbound.Start();
        }
        _tickTimer = new Timer(_ =>
        {
            _outTranscripts.Tick();
            _inTranscripts.Tick();
        }, null, TickInterval, TickInterval);
        _dropTimer = new Timer(_ => LogDrops(), null, DropLogInterval, DropLogInterval);
        Log.Info("Moteur démarré (sortant : {Out} → {OutTarget}, entrant : {In} → {InTarget}, doublage : {Dub})",
            _settings.OutboundEnabled, _settings.OutboundTarget, _settings.InboundEnabled, _settings.InboundTarget, _settings.DubEnabled);
    }

    internal static LaneOptions LaneOptionsFor(AppSettings s, string target, bool echo)
    {
        var setup = new GeminiSetup(GeminiMessages.Model, target, echo, SystemInstruction(s.Glossary));
        return new LaneOptions(
            setup,
            IdleTimeout: TimeSpan.FromMinutes(Math.Max(1, s.IdleTimeoutMinutes)),
            ConnectTimeout: TimeSpan.FromSeconds(10),
            Backoff: [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)],
            MaxPendingAudio: TimeSpan.FromSeconds(5))
        {
            // Les mesures ont montré ~2,8 s avant le premier message du serveur, et l'essai réel a montré de faux
            // positifs à 6 s avec l'envoi par porte de bruit : 12 s.
            DeadLinkTimeout = TimeSpan.FromSeconds(12),
            SendTimeout = TimeSpan.FromSeconds(2),
        };
    }

    internal static string? SystemInstruction(string? glossary) =>
        string.IsNullOrWhiteSpace(glossary) ? null : $"Noms propres et termes de jeu à conserver tels quels : {glossary.Trim()}";

    private void Wire(TranslationLane lane, TranscriptAssembler transcripts)
    {
        var id = lane.Id;
        Action<TimeSpan> sent = d => _cost.AddSent(id, d);
        Action<TimeSpan> received = d => _cost.AddReceived(id, d);
        Action<long, long> usage = (input, output) => _cost.AddUsage(id, input, output);
        Action<string, string?> inputText = transcripts.AddInput;
        Action<string> outputText = transcripts.AddOutput;
        Action turn = transcripts.TurnComplete;
        Action tail = transcripts.KeepOpen;
        Action<LaneState> stateChanged = state => OnLaneStateChanged(lane, state);
        Action<TranscriptLine> updated = line => RaiseTranscript(line, false);
        Action<TranscriptLine> closed = line => RaiseTranscript(line, true);

        lane.AudioSentDuration += sent;
        lane.AudioReceivedDuration += received;
        lane.UsageReported += usage;
        lane.InputTranscript += inputText;
        lane.OutputTranscript += outputText;
        lane.TurnComplete += turn;
        lane.TailSent += tail;
        lane.StateChanged += stateChanged;
        lane.Diagnostic += message => Log.Warn("Voie {Lane} : anomalie interne ({Message})", lane.Id, message);
        transcripts.LineUpdated += updated;
        transcripts.LineClosed += closed;
        _detach.Add(() =>
        {
            lane.AudioSentDuration -= sent;
            lane.AudioReceivedDuration -= received;
            lane.UsageReported -= usage;
            lane.InputTranscript -= inputText;
            lane.OutputTranscript -= outputText;
            lane.TurnComplete -= turn;
            lane.TailSent -= tail;
            lane.StateChanged -= stateChanged;
            transcripts.LineUpdated -= updated;
            transcripts.LineClosed -= closed;
        });
    }

    private void RaiseTranscript(TranscriptLine line, bool closed)
    {
        if (Volatile.Read(ref _disposed) == 0) TranscriptChanged?.Invoke(line, closed);
    }

    private void OnCueRequested(Cue cue) => _cueWorker.Post(() => PlayCue(cue));

    /// <summary>
    /// Joue un son de changement de mode qui n'est pas passé par le contrôleur (mode changé pendant une
    /// reconstruction du moteur). Mis en file avec les autres sons, donc dans l'ordre.
    /// </summary>
    public void AnnounceCue(Cue cue) => OnCueRequested(cue);

    // Boucle de la voie : ne pas bloquer.
    private void OnLaneStateChanged(TranslationLane lane, LaneState state)
    {
        if (state is LaneState.Reconnecting or LaneState.Failed)
            Log.Warn("Voie {Lane} : {State} ({Error})", lane.Id, state, lane.LastError);
        else
            Log.Info("Voie {Lane} : {State}", lane.Id, state);

        if (lane.Id != LaneId.Outbound) return;
        var healthy = lane.IsHealthy;
        Controller.ReportLaneHealth(healthy, LaneStatusKeys.FallbackReason(state, healthy, lane.FailureKind));
    }

    private void OnEffectiveChanged(VoiceMode mode)
    {
        lock (_switchLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            _outbound.Switch.Mode = mode;
        }
        Log.Info("Mode effectif : {Mode} (demandé : {Requested}, cause : {Reason})", mode, Controller.Requested, Controller.FallbackReason);
    }

    // File des sons (thread de fond) : jamais sur l'interface ni sur la boucle d'une voie.
    private void PlayCue(Cue cue)
    {
        // Un son demandé pendant Start attend que le casque soit résolu (sinon « Casque introuvable »).
        _ready.Wait(CueReadyTimeout);
        if (Volatile.Read(ref _disposed) != 0) return;
        _cues.Play(cue);
        if (_cues.LastError is { } error) Log.Warn("Son {Cue} non joué : {Error}", cue, error.Message);
    }

    // ---- Périphériques ----------------------------------------------------------------------

    private void OnDevicesChanged()
    {
        Log.Info("Changement de périphériques audio détecté");
        ScheduleReconcile(DevicesDebounce);
    }

    private void ScheduleRetryAfterLoss() => ScheduleReconcile(LostRetryDelay);

    // Thread du pool (macOS : réponse à la demande d'accès au micro) : on rouvre ce qui attendait l'autorisation.
    private void OnPermissionChanged()
    {
        Log.Info("Autorisation du système modifiée : réouverture des périphériques");
        ScheduleReconcile(TimeSpan.Zero);
    }

    private void ScheduleReconcile(TimeSpan delay)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        try { _reconcileTimer.Change(delay, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { }
    }

    private void Reconcile()
    {
        lock (_reconcileLock)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            IReadOnlyList<AudioDeviceInfo> devices;
            try { devices = _catalog.List(); }
            catch (Exception e)
            {
                Log.Error(e, "Liste des périphériques impossible");
                return;
            }

            // Casque des sons : relu à chaque son, donc un casque rallumé resservira sans réouverture.
            var headset = DeviceChoice.Headset(_settings, devices, DeviceChoice.HeadsetDefaults(_catalog));
            if (!_headsetChecked || headset?.Id != _headsetId)
            {
                if (headset is null) Log.Warn("Casque introuvable : sons désactivés");
                else Log.Info("Casque (sons) : {Device}", headset.Name);
            }
            _headsetChecked = true;
            _headsetId = headset?.Id;
            _headsetStatus = headset is null ? "Device.HeadsetMissing" : null;

            _outbound.Mic.Reconcile(devices);
            _outbound.Cable.Reconcile(devices);
            _inbound?.Dub?.Reconcile(devices);
        }
    }

    // Minuterie (un appel à la fois en pratique : quelques lectures de compteurs toutes les 10 s).
    private void LogDrops()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var monitors = _inbound is null ? _outbound.Drops : _outbound.Drops.Concat(_inbound.Drops);
        foreach (var (name, monitor) in monitors)
        {
            var dropped = monitor.TakeDropped();
            if (dropped > TimeSpan.Zero)
                Log.Info("Tampon {Name:l} : {Ms} ms d'audio jetés (10 s)", name, (long)dropped.TotalMilliseconds);
        }
    }

    private static void Observe(Task task, string what) =>
        task.Forget(ex => Log.Error(ex, "Échec : {What}", what));

    // ---- Arrêt ------------------------------------------------------------------------------

    /// <summary>
    /// Libère tout. Chaque étape est isolée (try/catch journalisé) : un échec n'empêche jamais les suivantes,
    /// pour qu'un moteur mort ne garde ni micro, ni sortie CABLE, ni session Gemini ouverts.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        // D'abord : plus rien vers CABLE Input pendant l'arrêt (ni voix brute, ni traduction).
        Step("aiguillage en Muet", () => { lock (_switchLock) _outbound.Switch.Mode = VoiceMode.Mute; });
        _ready.Set(); // libère un son en attente : il voit l'arrêt et abandonne
        Step("désabonnements", () =>
        {
            _catalog.DevicesChanged -= OnDevicesChanged;
            _platform.PermissionChanged -= OnPermissionChanged;
            foreach (var detach in _detach) detach();
        });
        Step("minuterie des transcriptions", () => _tickTimer?.Dispose());
        Step("minuterie du journal des pertes", () => _dropTimer?.Dispose());
        Step("minuterie des périphériques", () => _reconcileTimer.Dispose());

        // Captures d'abord (plus de parole soumise), puis sorties ; hors de l'appelant (jonctions bloquantes).
        await Task.Run(() =>
        {
            if (_inbound is not null) Step("capture de Discord et doublage", _inbound.Dispose);
            Step("micro et CABLE Input", () => { lock (_reconcileLock) _outbound.Dispose(); });
        }).ConfigureAwait(false);

        await Task.WhenAll(
            StepAsync("désactivation de la voie sortante", _outLane.DisableAsync),
            StepAsync("désactivation de la voie entrante", _inLane.DisableAsync)).ConfigureAwait(false);
        await Task.WhenAll(
            StepAsync("libération de la voie sortante", () => _outLane.DisposeAsync().AsTask()),
            StepAsync("libération de la voie entrante", () => _inLane.DisposeAsync().AsTask())).ConfigureAwait(false);

        Step("file des sons", _cueWorker.Dispose);
        Step("lecteur de sons", _cues.Dispose);
        Log.Info("Moteur arrêté (coût de session : {Cost} $)", SessionCost);
    }

    private static void Step(string what, Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Error(e, "Arrêt du moteur : échec de l'étape « {Step} »", what); }
    }

    private static async Task StepAsync(string what, Func<Task> action)
    {
        try { await action().WaitAsync(TeardownStepTimeout).ConfigureAwait(false); }
        catch (Exception e) { Log.Error(e, "Arrêt du moteur : échec de l'étape « {Step} »", what); }
    }
}
