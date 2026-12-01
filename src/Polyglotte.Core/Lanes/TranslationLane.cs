using System.Globalization;
using System.Threading.Channels;
using Polyglotte.Core.Gemini;
using G = Polyglotte.Core.Gemini;

namespace Polyglotte.Core.Lanes;

/// <summary>
/// Cycle de vie d'un sens de traduction : connexion à la première parole, fermeture après inactivité,
/// reconnexion avec backoff, relève sur GoAway (nouvelle session ouverte avant de fermer l'ancienne),
/// et santé pour le repli automatique en Direct.
/// </summary>
/// <remarks>
/// Toutes les transitions passent par une seule boucle de commandes (<see cref="Channel{T}"/>) :
/// l'état interne n'est touché que par elle. Les appels publics, les événements des sessions et les
/// minuteries ne font que poster des commandes. Les événements de la voie sont levés sur le thread de
/// la boucle (thread de fond) : les abonnés ne doivent pas bloquer, ni attendre de façon synchrone
/// <see cref="EnableAsync"/> / <see cref="DisableAsync"/>.
/// <see cref="DisposeAsync"/> arrête définitivement la boucle (sessions fermées, minuteries libérées, plus aucun
/// événement) ; <see cref="DisableAsync"/> reste la mise en veille normale.
/// </remarks>
public sealed class TranslationLane : IAsyncDisposable
{
    /// <summary>Durée pendant laquelle l'ancienne session reste relayée après une relève.</summary>
    internal static readonly TimeSpan HandoverGrace = TimeSpan.FromSeconds(3);

    /// <summary>Une coupure moins de 10 s après la dernière parole se reconnecte ; sinon la voie repasse en Idle.</summary>
    internal static readonly TimeSpan RecentSpeechWindow = TimeSpan.FromSeconds(10);

    internal const string AuthErrorMessage = "clé refusée";
    private const string TimeoutMessage = "délai de connexion dépassé";
    internal const string DeadLinkMessage = "le serveur ne répond plus";
    internal const string SendStalledMessage = "envoi bloqué";
    private const int InputBytesPerSecond = 32000;  // 16 kHz, Int16, mono
    private const int OutputBytesPerSecond = 48000; // 24 kHz, Int16, mono

    private volatile LaneFailureKind _failureKind;
    private readonly LaneOptions _options;
    private readonly Func<ILiveSession> _sessionFactory;
    private readonly TimeProvider _time;
    private readonly Channel<Func<Task>> _commands =
        Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });

    private readonly object _quiesceLock = new();
    private int _outstanding;
    private TaskCompletionSource? _quiet;

    // Lus depuis n'importe quel thread.
    private volatile LaneState _state = LaneState.Off;
    private volatile string? _lastError;
    private long _connectStartedTs;
    private volatile CancellationTokenSource _lifetime = new();
    private readonly Task _loop;
    private int _disposed;

    // État réservé à la boucle de commandes.
    private readonly PendingAudioBuffer _pending;
    private ILiveSession? _live;
    private Attempt? _attempt;
    private bool _handoverWanted;
    private ILiveSession? _draining;
    private ITimer? _drainTimer;
    private string? _resumptionHandle;
    private int _backoffIndex;
    private object? _retryToken;
    private ITimer? _retryTimer;
    private ITimer? _idleTimer;
    private long _lastActivityTs;
    private long? _lastSpeechTs;
    private ITimer? _deadLinkTimer;
    private long? _unansweredSinceTs; // début de la rafale d'envois restée sans aucun événement du serveur
    private long _lastSentTs;
    private long _lastServerEventTs; // dernier événement de la session live (ou son ouverture)

    public TranslationLane(LaneId id, LaneOptions options, Func<ILiveSession> sessionFactory, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Setup);
        ArgumentNullException.ThrowIfNull(sessionFactory);
        ArgumentNullException.ThrowIfNull(time);
        if (options.Backoff is null || options.Backoff.Count == 0)
            throw new ArgumentException("Le backoff doit contenir au moins un palier.", nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxPendingAudio, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.DeadLinkTimeout, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(options.SendTimeout, TimeSpan.Zero);

        Id = id;
        _options = options;
        _sessionFactory = sessionFactory;
        _time = time;
        _pending = new PendingAudioBuffer(BytesFor(options.MaxPendingAudio, InputBytesPerSecond));
        _loop = Task.Run(RunLoopAsync);
        _loop.Forget(ex => ReportDiagnostic($"boucle de la voie : {ex.GetType().Name} : {ex.Message}")); // DisposeAsync l'attend aussi
    }

    private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

    public LaneId Id { get; }

    public LaneState State => _state;

    public string? LastError => _lastError;

    /// <summary>Cause de l'état Failed (None dans les autres états).</summary>
    public LaneFailureKind FailureKind => _failureKind;

    /// <summary>Off, Idle et Live sont sains ; Connecting l'est tant que le délai de connexion n'est pas écoulé.</summary>
    public bool IsHealthy
    {
        get
        {
            var state = _state;
            return state is LaneState.Off or LaneState.Idle or LaneState.Live
                || (state == LaneState.Connecting
                    && _time.GetElapsedTime(Volatile.Read(ref _connectStartedTs)) < _options.ConnectTimeout);
        }
    }

    public event Action<LaneState>? StateChanged;

    /// <summary>Anomalie interne (boucle de commandes morte, continuation en échec) ; texte sans secret. Ne pas bloquer ni lever.</summary>
    public event Action<string>? Diagnostic;

    /// <summary>PCM 24 kHz Int16 mono.</summary>
    public event Action<byte[]>? AudioReceived;

    /// <summary>Texte d'origine et langue détectée (si l'API la fournit).</summary>
    public event Action<string, string?>? InputTranscript;

    public event Action<string>? OutputTranscript;

    public event Action? TurnComplete;

    /// <summary>Deltas de tokens (entrée, sortie) tels que renvoyés par l'API.</summary>
    public event Action<long, long>? UsageReported;

    /// <summary>Durée de chaque trame effectivement envoyée.</summary>
    public event Action<TimeSpan>? AudioSentDuration;

    /// <summary>Une trame de la queue de parole (<see cref="SubmitTail"/>) vient d'être envoyée à la session.</summary>
    public event Action? TailSent;

    /// <summary>Durée de chaque bloc audio reçu.</summary>
    public event Action<TimeSpan>? AudioReceivedDuration;

    /// <summary>Lève <see cref="ObjectDisposedException"/> après <see cref="DisposeAsync"/>.</summary>
    public Task EnableAsync() => IsDisposed
        ? Task.FromException(new ObjectDisposedException(nameof(TranslationLane)))
        : RunAsync(() =>
    {
        if (_state is not (LaneState.Off or LaneState.Failed)) return Task.CompletedTask;
        _lifetime = new CancellationTokenSource();
        _lastError = null;
        _failureKind = LaneFailureKind.None;
        SetState(LaneState.Idle);
        return Task.CompletedTask;
    });

    public Task DisableAsync()
    {
        // Débloque un envoi en cours avant de passer dans la file.
        _lifetime.Cancel();
        return RunAsync(async () =>
        {
            var sessions = TearDown();
            _resumptionHandle = null;
            _lastSpeechTs = null;
            SetState(LaneState.Off);
            foreach (var s in sessions) await DisposeQuietlyAsync(s).ConfigureAwait(false);
        });
    }

    /// <summary>Soumet une trame de parole (PCM 16 kHz Int16 mono). La voie prend possession du tableau.</summary>
    public void SubmitSpeech(byte[] frame16k)
    {
        ArgumentNullException.ThrowIfNull(frame16k);
        Post(() => OnSpeechAsync(frame16k));
    }

    /// <summary>
    /// Soumet une trame de la queue de parole (silence numérique après la parole, voir <see cref="Audio.SpeechTail"/>) :
    /// envoyée et facturée comme la parole, en file pendant une connexion, mais elle n'ouvre jamais de session (ignorée
    /// en veille) et ne compte pas comme parole récente. La voie prend possession du tableau.
    /// </summary>
    public void SubmitTail(byte[] frame16k)
    {
        ArgumentNullException.ThrowIfNull(frame16k);
        Post(() => OnTailAsync(frame16k));
    }

    /// <summary>Ne fait rien : d'après les mesures, <c>audioStreamEnd</c> n'est pas nécessaire.</summary>
    public void SpeechEnded()
    {
    }

    /// <summary>Se termine quand la boucle de commandes n'a plus rien à traiter (tests uniquement).</summary>
    internal Task WhenIdleForTestsAsync()
    {
        lock (_quiesceLock)
        {
            if (_outstanding == 0) return Task.CompletedTask;
            _quiet ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            return _quiet.Task;
        }
    }

    // ---- Boucle de commandes -------------------------------------------------------------

    /// <summary>Faux si la boucle est arrêtée (après <see cref="DisposeAsync"/>) : la commande est abandonnée.</summary>
    private bool Post(Func<Task> command)
    {
        lock (_quiesceLock) _outstanding++;
        if (_commands.Writer.TryWrite(command)) return true;
        CompleteOne();
        return false;
    }

    private bool Post(Action command) => Post(() =>
    {
        command();
        return Task.CompletedTask;
    });

    private Task RunAsync(Func<Task> action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var posted = Post(async () =>
        {
            try
            {
                await action().ConfigureAwait(false);
                done.TrySetResult();
            }
            catch (Exception ex)
            {
                done.TrySetException(ex);
            }
        });
        if (!posted) done.TrySetResult(); // libérée : plus rien à faire (DisableAsync se termine aussitôt)
        return done.Task;
    }

    internal const string LoopDiedMessage = "boucle interne arrêtée";

    /// <summary>Test seulement : appelé avant chaque commande, hors de la protection par commande (un échec tue la boucle).</summary>
    internal Action? LoopFaultHookForTests { get; set; }

    private async Task RunLoopAsync()
    {
        Func<Task>? dequeued = null; // retirée de la file mais pas encore exécutée si la boucle meurt
        try
        {
            await foreach (var command in _commands.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                dequeued = command;
                LoopFaultHookForTests?.Invoke();
                dequeued = null;
                await RunCommandAsync(command).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            // Boucle morte : sans elle la voie ne ferait plus rien en silence. On la déclare en panne, on journalise
            // et on achève les commandes déjà en file pour que les appelants (DisableAsync…) ne restent pas bloqués.
            _commands.Writer.TryComplete();
            if (dequeued is not null) await RunCommandAsync(dequeued).ConfigureAwait(false);
            while (_commands.Reader.TryRead(out var pending)) await RunCommandAsync(pending).ConfigureAwait(false);
            _lastError = LoopDiedMessage;
            _failureKind = LaneFailureKind.Internal;
            if (_state != LaneState.Failed)
            {
                _state = LaneState.Failed;
                Raise(StateChanged, LaneState.Failed);
            }
            ReportDiagnostic($"boucle de la voie arrêtée : {ex.GetType().Name} : {ex.Message}");
        }
    }

    private async Task RunCommandAsync(Func<Task> command)
    {
        try
        {
            await command().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Filet de sécurité : une commande défaillante ne doit pas tuer la boucle.
            _lastError = ex.Message;
        }
        finally
        {
            CompleteOne();
        }
    }

    private void ReportDiagnostic(string message)
    {
        try { Diagnostic?.Invoke(message); }
        catch (Exception) { /* abonné */ }
    }

    private void CompleteOne()
    {
        TaskCompletionSource? quiet = null;
        lock (_quiesceLock)
        {
            if (--_outstanding == 0)
            {
                quiet = _quiet;
                _quiet = null;
            }
        }
        quiet?.TrySetResult();
    }

    // ---- Parole ----------------------------------------------------------------------------

    private async Task OnSpeechAsync(byte[] frame)
    {
        if (_state is LaneState.Off or LaneState.Failed) return;
        _lastSpeechTs = _time.GetTimestamp();
        switch (_state)
        {
            case LaneState.Idle:
                _pending.Add(frame);
                Volatile.Write(ref _connectStartedTs, _time.GetTimestamp());
                SetState(LaneState.Connecting);
                StartAttempt();
                break;
            case LaneState.Connecting:
            case LaneState.Reconnecting:
                _pending.Add(frame);
                break;
            case LaneState.Live:
                ArmIdleTimer();
                await SendAsync(_live!, frame).ConfigureAwait(false);
                break;
        }
    }

    private async Task OnTailAsync(byte[] frame)
    {
        switch (_state)
        {
            case LaneState.Connecting:
            case LaneState.Reconnecting:
                _pending.Add(frame, tail: true);
                break;
            case LaneState.Live:
                await SendAsync(_live!, frame, tail: true).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// Envoie une trame à la session live. Un envoi qui dépasse <see cref="LaneOptions.SendTimeout"/> vaut perte
    /// de la session : on n'attend plus la tâche (WaitAsync), même si la session ignore l'annulation,
    /// pour que la boucle ne reste jamais bloquée.
    /// </summary>
    private async Task SendAsync(ILiveSession session, byte[] frame, bool tail = false)
    {
        var lifetime = _lifetime.Token;
        using var timeout = new CancellationTokenSource(_options.SendTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, lifetime);
        try
        {
            await session.SendAudioAsync(frame, linked.Token).WaitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !lifetime.IsCancellationRequested)
        {
            if (ReferenceEquals(session, _live)) OnLiveLost(session, SendStalledMessage);
            return;
        }
        catch (Exception)
        {
            return; // désactivation en cours, ou session mourante qui se signale par Closed
        }
        if (ReferenceEquals(session, _live)) OnFrameSent();
        Raise(AudioSentDuration, Duration(frame.Length, InputBytesPerSecond));
        if (tail && !IsDisposed)
            try { TailSent?.Invoke(); } catch (Exception) { }
    }

    // ---- Tentatives de connexion -------------------------------------------------------------

    /// <summary>Une connexion en cours : première connexion, reconnexion, ou relève (si l'état est Live).</summary>
    private sealed record Attempt(ILiveSession Session, bool UsedHandle, CancellationTokenSource Cts);

    private void StartAttempt()
    {
        var handle = _resumptionHandle;
        ILiveSession session;
        try
        {
            session = _sessionFactory();
        }
        catch (Exception ex)
        {
            OnAttemptFailed(null, usedHandle: false, ex);
            return;
        }

        var attempt = new Attempt(session, handle is not null, new CancellationTokenSource(_options.ConnectTimeout, _time));
        _attempt = attempt;
        session.EventReceived += ev => Post(() => OnSessionEvent(session, ev));
        session.Closed += reason => Post(() => OnSessionClosed(session, reason));

        Task connect;
        try
        {
            connect = session.ConnectAsync(_options.Setup with { ResumptionHandle = handle }, attempt.Cts.Token);
        }
        catch (Exception ex)
        {
            connect = Task.FromException(ex);
        }
        // L'erreur est lue ici, à la fin de la tâche : même si le résultat est abandonné (voie désactivée ou libérée,
        // tentative périmée), l'exception est observée et ne remonte jamais en UnobservedTaskException.
        connect.ContinueWith(
            t =>
            {
                var error = ErrorOf(t);
                if (!Post(() => OnAttemptFinishedAsync(attempt, error))) DisposeInBackground(session);
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default).Forget(ex => ReportDiagnostic($"fin de connexion : {ex.GetType().Name} : {ex.Message}"));
    }

    private static Exception? ErrorOf(Task t) =>
        t.IsFaulted ? t.Exception!.InnerException ?? t.Exception
        : t.IsCanceled ? new OperationCanceledException(TimeoutMessage)
        : null;

    private async Task OnAttemptFinishedAsync(Attempt attempt, Exception? error)
    {
        attempt.Cts.Dispose(); // la connexion est terminée : plus personne n'utilise le jeton
        if (!ReferenceEquals(attempt, _attempt))
        {
            // Périmée (désactivation, inactivité, Closed déjà traité) : on s'assure que la session est fermée.
            DisposeInBackground(attempt.Session);
            return;
        }
        _attempt = null;
        if (error is null) await OnAttemptSucceededAsync(attempt.Session).ConfigureAwait(false);
        else OnAttemptFailed(attempt.Session, attempt.UsedHandle, error);
    }

    private async Task OnAttemptSucceededAsync(ILiveSession session)
    {
        _backoffIndex = 0;
        CancelRetry();

        if (_state == LaneState.Live)
        {
            // Relève : les envois basculent sur la nouvelle, l'ancienne est encore relayée un moment.
            var old = _live;
            _live = session;
            _handoverWanted = false;
            _unansweredSinceTs = null; // la surveillance repart pour la nouvelle session
            _lastServerEventTs = _time.GetTimestamp();
            if (old is not null) BeginDrain(old);
            return;
        }

        _live = session;
        _lastError = null;
        _lastServerEventTs = _time.GetTimestamp();
        SetState(LaneState.Live);
        ArmIdleTimer();
        // Si la session est perdue pendant la vidange, le reste attend la session suivante.
        while (ReferenceEquals(_live, session) && _pending.TryDequeue(out var frame, out var tail))
            await SendAsync(session, frame, tail).ConfigureAwait(false);
    }

    private void OnAttemptFailed(ILiveSession? session, bool usedHandle, Exception error)
    {
        if (session is not null) DisposeInBackground(session);
        if (error is GeminiConnectException { IsAuthError: true })
        {
            EnterFailed();
            return;
        }
        if (usedHandle) _resumptionHandle = null; // la prochaine tentative repart d'une session neuve
        _lastError = error is OperationCanceledException ? TimeoutMessage : error.Message;
        if (_state != LaneState.Live) SetState(LaneState.Reconnecting); // en Live : relève ratée, l'ancienne reste
        ScheduleRetry();
    }

    private void ScheduleRetry()
    {
        var backoff = _options.Backoff;
        var delay = backoff[Math.Min(_backoffIndex, backoff.Count - 1)];
        if (_backoffIndex < backoff.Count) _backoffIndex++;
        CancelRetry();
        var token = new object();
        _retryToken = token;
        _retryTimer = _time.CreateTimer(_ => Post(() => OnRetryDue(token)), null, delay, Timeout.InfiniteTimeSpan);
    }

    private void CancelRetry()
    {
        _retryToken = null;
        _retryTimer?.Dispose();
        _retryTimer = null;
    }

    private void OnRetryDue(object token)
    {
        if (!ReferenceEquals(token, _retryToken)) return;
        CancelRetry();
        if (_attempt is not null) return;
        if (_state == LaneState.Reconnecting || (_state == LaneState.Live && _handoverWanted))
            StartAttempt();
    }

    // ---- Événements des sessions -----------------------------------------------------------

    private void OnSessionEvent(ILiveSession session, ServerEvent ev)
    {
        if (IsDisposed) return;
        var isLive = ReferenceEquals(session, _live);
        if (!isLive && !ReferenceEquals(session, _draining)) return; // session périmée ou pas encore prête
        if (isLive)
        {
            _unansweredSinceTs = null; // tout événement prouve que le lien est vivant
            _lastServerEventTs = _time.GetTimestamp();
        }

        switch (ev)
        {
            case AudioOut a:
                Raise(AudioReceived, a.Pcm24k);
                Raise(AudioReceivedDuration, Duration(a.Pcm24k.Length, OutputBytesPerSecond));
                break;
            case G.InputTranscript t:
                try { InputTranscript?.Invoke(t.Text, t.Language); } catch (Exception) { }
                break;
            case G.OutputTranscript t:
                Raise(OutputTranscript, t.Text);
                break;
            case G.TurnComplete:
                try { TurnComplete?.Invoke(); } catch (Exception) { }
                break;
            case Usage u:
                try { UsageReported?.Invoke(u.InputTokens, u.OutputTokens); } catch (Exception) { }
                break;
            case ResumptionUpdate { Resumable: true, Handle: { Length: > 0 } handle } when isLive:
                _resumptionHandle = handle;
                break;
            case GoAway when isLive:
                OnGoAway();
                break;
            case ServerError e when isLive:
                _lastError = e.Message;
                break;
        }
    }

    private void OnGoAway()
    {
        if (_handoverWanted) return;
        _handoverWanted = true;
        if (_attempt is null && _retryToken is null) StartAttempt();
    }

    private void OnSessionClosed(ILiveSession session, string reason)
    {
        if (_attempt is { } attempt && ReferenceEquals(attempt.Session, session))
        {
            // Fermée avant la fin de ConnectAsync : un seul échec, la fin de ConnectAsync sera ignorée.
            _attempt = null;
            attempt.Cts.Cancel();
            OnAttemptFailed(session, attempt.UsedHandle, new GeminiConnectException(reason, false));
        }
        else if (ReferenceEquals(session, _live))
        {
            OnLiveLost(session, reason);
        }
        else if (ReferenceEquals(session, _draining))
        {
            EndDrain(session);
        }
    }

    private void OnLiveLost(ILiveSession session, string reason)
    {
        _live = null;
        _handoverWanted = false;
        StopIdleTimer();
        StopDeadLinkWatch();
        DisposeInBackground(session);

        var active = _pending.Count > 0
            || (_lastSpeechTs is { } ts && _time.GetElapsedTime(ts) < RecentSpeechWindow);
        if (!active)
        {
            // Personne ne parle : pas de panne à signaler, on rouvrira à la prochaine parole.
            CancelAttempt();
            CancelRetry();
            _backoffIndex = 0;
            _resumptionHandle = null; // la reprise viendra peut-être bien plus tard : on repart de zéro
            SetState(LaneState.Idle);
            return;
        }

        _lastError = reason;
        SetState(LaneState.Reconnecting);
        // Une relève en cours devient la tentative de reconnexion ; une relève planifiée garde son échéance.
        if (_attempt is null && _retryToken is null) ScheduleRetry();
    }

    // ---- Relève (GoAway) -------------------------------------------------------------------

    private void BeginDrain(ILiveSession old)
    {
        if (_draining is { } previous) DisposeInBackground(previous);
        _drainTimer?.Dispose();
        _draining = old;
        _drainTimer = _time.CreateTimer(_ => Post(() => EndDrain(old)), null, HandoverGrace, Timeout.InfiniteTimeSpan);
    }

    private void EndDrain(ILiveSession old)
    {
        if (!ReferenceEquals(_draining, old)) return;
        _draining = null;
        _drainTimer?.Dispose();
        _drainTimer = null;
        DisposeInBackground(old);
    }

    // ---- Inactivité ------------------------------------------------------------------------

    private void ArmIdleTimer()
    {
        _lastActivityTs = _time.GetTimestamp();
        _idleTimer ??= _time.CreateTimer(_ => Post(OnIdleDue), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _idleTimer.Change(_options.IdleTimeout, Timeout.InfiniteTimeSpan);
    }

    private void StopIdleTimer() => _idleTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    private void OnIdleDue()
    {
        if (_state != LaneState.Live) return;
        var elapsed = _time.GetElapsedTime(_lastActivityTs);
        if (elapsed < _options.IdleTimeout)
        {
            // Échéance en avance (granularité des minuteries) ou postée juste avant une parole : on réarme
            // pour le reste, sinon la voie pourrait rester Live indéfiniment.
            _idleTimer!.Change(_options.IdleTimeout - elapsed, Timeout.InfiniteTimeSpan);
            return;
        }
        foreach (var s in TearDown()) DisposeInBackground(s);
        _resumptionHandle = null; // fermeture propre : la prochaine session repart de zéro
        SetState(LaneState.Idle);
    }

    // ---- Lien mort -------------------------------------------------------------------------

    /// <summary>
    /// Le serveur répond en continu (~toutes les 250 ms) tant qu'on lui envoie de l'audio. Si on envoie depuis
    /// <see cref="LaneOptions.DeadLinkTimeout"/> sans le moindre événement en retour, le lien est tenu pour mort.
    /// Une rafale commence au premier envoi sans réponse, ou au premier envoi après un silence d'au moins ce délai.
    /// </summary>
    private void OnFrameSent()
    {
        var now = _time.GetTimestamp();
        if (_unansweredSinceTs is null || _time.GetElapsedTime(_lastSentTs, now) >= _options.DeadLinkTimeout)
        {
            _unansweredSinceTs = now;
            _deadLinkTimer ??= _time.CreateTimer(_ => Post(OnDeadLinkDue), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _deadLinkTimer.Change(_options.DeadLinkTimeout, Timeout.InfiniteTimeSpan);
        }
        _lastSentTs = now;
    }

    private void OnDeadLinkDue()
    {
        if (_state != LaneState.Live || _live is not { } live || _unansweredSinceTs is not { } since) return;
        var unanswered = _time.GetElapsedTime(since);
        if (unanswered < _options.DeadLinkTimeout)
        {
            _deadLinkTimer!.Change(_options.DeadLinkTimeout - unanswered, Timeout.InfiniteTimeSpan);
            return;
        }
        // Rafale terminée (plus rien envoyé depuis le délai) : pas de verdict, la prochaine parole en ouvre une autre.
        if (_time.GetElapsedTime(_lastSentTs) >= _options.DeadLinkTimeout) return;
        OnLiveLost(live, DeadLinkReason(_time.GetElapsedTime(_lastServerEventTs), unanswered));
    }

    /// <summary>Cause d'un lien mort, pour le journal : silence du serveur et durée des envois sans réponse.</summary>
    private static string DeadLinkReason(TimeSpan sinceServer, TimeSpan unanswered) => string.Format(
        CultureInfo.GetCultureInfo("fr-FR"),
        "{0} (aucun message du serveur depuis {1:0.0} s, envois sans réponse depuis {2:0.0} s)",
        DeadLinkMessage, sinceServer.TotalSeconds, unanswered.TotalSeconds);

    private void StopDeadLinkWatch()
    {
        _unansweredSinceTs = null;
        _deadLinkTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    // ---- Arrêts ----------------------------------------------------------------------------

    private void EnterFailed()
    {
        foreach (var s in TearDown()) DisposeInBackground(s);
        _resumptionHandle = null;
        _lastError = AuthErrorMessage;
        _failureKind = LaneFailureKind.AuthRejected;
        SetState(LaneState.Failed);
    }

    /// <summary>Oublie toutes les sessions, minuteries et trames en attente ; rend les sessions à fermer.</summary>
    private List<ILiveSession> TearDown()
    {
        var sessions = new List<ILiveSession>(3);
        if (_live is { } live) sessions.Add(live);
        if (_draining is { } draining) sessions.Add(draining);
        if (DetachAttempt() is { } connecting) sessions.Add(connecting);
        _live = null;
        _draining = null;
        _drainTimer?.Dispose();
        _drainTimer = null;
        CancelRetry();
        StopIdleTimer();
        StopDeadLinkWatch();
        _handoverWanted = false;
        _backoffIndex = 0;
        _pending.Clear();
        return sessions;
    }

    private void CancelAttempt()
    {
        if (DetachAttempt() is { } session) DisposeInBackground(session);
    }

    /// <summary>Abandonne la tentative en cours ; sa fin, postée plus tard, sera ignorée comme périmée.</summary>
    private ILiveSession? DetachAttempt()
    {
        if (_attempt is not { } attempt) return null;
        _attempt = null;
        attempt.Cts.Cancel();
        return attempt.Session;
    }

    // ---- Utilitaires -----------------------------------------------------------------------

    private void SetState(LaneState state)
    {
        if (_state == state) return;
        _state = state;
        Raise(StateChanged, state);
    }

    private void Raise<T>(Action<T>? handler, T arg)
    {
        if (IsDisposed) return; // plus aucun événement une fois la libération commencée
        try { handler?.Invoke(arg); }
        catch (Exception) { /* un abonné défaillant ne casse pas la voie */ }
    }

    /// <summary>
    /// Arrêt définitif et idempotent : ferme les sessions, libère les minuteries, termine la boucle de commandes.
    /// Aucun événement n'est levé à partir de l'appel ; les appels ultérieurs sont ignorés (EnableAsync lève).
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            await _loop.ConfigureAwait(false);
            return;
        }
        _lifetime.Cancel(); // débloque un envoi en cours
        var sessions = new List<ILiveSession>();
        var teardown = RunAsync(() =>
        {
            sessions.AddRange(TearDown());
            _resumptionHandle = null;
            _lastSpeechTs = null;
            _idleTimer?.Dispose();
            _idleTimer = null;
            _deadLinkTimer?.Dispose();
            _deadLinkTimer = null;
            _state = LaneState.Off; // sans événement
            return Task.CompletedTask;
        });
        _commands.Writer.TryComplete();
        await teardown.ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
        foreach (var s in sessions) await DisposeQuietlyAsync(s).ConfigureAwait(false);
    }

    private static void DisposeInBackground(ILiveSession session) => DisposeQuietlyAsync(session).Forget();

    private static async Task DisposeQuietlyAsync(ILiveSession session)
    {
        try { await session.DisposeAsync().ConfigureAwait(false); }
        catch (Exception) { }
    }

    private static long BytesFor(TimeSpan duration, int bytesPerSecond) =>
        duration.Ticks * bytesPerSecond / TimeSpan.TicksPerSecond;

    private static TimeSpan Duration(int bytes, int bytesPerSecond) =>
        TimeSpan.FromTicks(bytes * TimeSpan.TicksPerSecond / bytesPerSecond);
}
