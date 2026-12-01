using Polyglotte.Core;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.Core.Billing;
using Polyglotte.Core.Config;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Transcripts;

namespace Polyglotte.App.ViewModels;

// Cycle de vie du moteur : (re)construction, suspension pendant l'assistant, changement de clé, paramètres.
public sealed partial class MainViewModel
{
    private readonly SemaphoreSlim _engineLock = new(1, 1);
    private string _apiKey;
    private Engine? _engine;
    // Moteur en cours de démarrage (publié par le thread de fond avant Start) : reçoit les changements de mode.
    private Engine? _startingEngine;
    // Mode voulu (VoiceMode) : écrit par l'interface, lu par la reconstruction à la création du moteur.
    private int _desiredMode = (int)VoiceMode.Translate;
    // Protège ensemble la lecture du mode voulu, la création du moteur et sa publication dans _startingEngine,
    // face à SetMode : un changement fait sur l'interface est soit vu à la création, soit appliqué au moteur publié.
    private readonly object _modeLock = new();
    // Mode demandé du dernier moteur arrêté (null : premier démarrage, ou voie sortante désactivée).
    private VoiceMode? _tornDownMode;
    // « Mode précédent » de Muet, tenu ici pour survivre aux reconstructions du moteur.
    private VoiceMode _lastNonMute = VoiceMode.Translate;
    private CostPersistence _costPersistence = new();
    private decimal _previousEnginesCost;
    private int _restartVersion;
    private bool _shuttingDown;
    // Moteur arrêté le temps de l'assistant : aucune reconstruction tant que c'est vrai.
    private bool _suspended;
    private LocalizedText? _engineError;

    /// <summary>Clé API utilisée par le moteur (en clair, en mémoire seulement ; jamais journalisée).</summary>
    internal string ApiKey => _apiKey;

    /// <summary>(Re)crée le moteur avec les paramètres courants. Les demandes rapprochées sont regroupées.</summary>
    private async Task RestartEngineAsync()
    {
        var version = ++_restartVersion;
        await _engineLock.WaitAsync();
        try
        {
            if (version != _restartVersion || _shuttingDown || _suspended) return;
            var old = _engine;
            _engine = null;
            if (old is not null) await FinishEngineAsync(old);
            if (version != _restartVersion || _shuttingDown || _suspended) return;

            var settings = _settings.Current;
            var apiKey = _apiKey;
            var previousMode = _tornDownMode;
            _engineError = null;
            Engine engine;
            try
            {
                engine = await Task.Run(() => CreateAndStartEngine(settings, apiKey, previousMode));
            }
            finally
            {
                lock (_modeLock) _startingEngine = null;
            }
            _costPersistence = new CostPersistence();
            _engine = engine;
            CanChangeMode = engine.OutboundEnabled;
            KeyOk = true;
            // Dernière vérification (thread de l'interface) : le moteur suit le mode affiché.
            if (engine.OutboundEnabled && engine.Controller.Requested != RequestedMode)
                engine.Controller.SetRequested(RequestedMode);
            // Curseur déplacé avant l'enregistrement différé : le moteur suit la valeur affichée.
            engine.OriginalVoicesVolume = (float)OriginalVoicesVolume;
        }
        catch (Exception e)
        {
            _engineError = new LocalizedText("Main.EngineStartFailed", e.Message);
            Log.Error(e, "Démarrage du moteur impossible");
        }
        finally
        {
            _engineLock.Release();
        }
        Refresh();
    }

    // Thread de fond. Ne laisse jamais un moteur à moitié démarré derrière lui.
    private Engine CreateAndStartEngine(AppSettings settings, string apiKey, VoiceMode? previousMode)
    {
        Engine engine;
        // Mode voulu lu, moteur créé dans ce mode et publié d'un seul tenant : SetMode attend, puis s'applique au
        // moteur publié. Tout est réglé avant Start, qui ouvre le micro et CABLE Input (jamais de voix brute en Muet).
        lock (_modeLock)
        {
            engine = new Engine(settings, apiKey, _platform, (VoiceMode)_desiredMode, _lastNonMute, (ReadDiscordVolumeRestore, WriteDiscordVolumeRestore));
            engine.TranscriptChanged += OnEngineTranscript;
            _startingEngine = engine;
            // Mode changé pendant la reconstruction (sans moteur pour jouer le son) : on l'annonce une fois.
            if (previousMode is { } previous && engine.OutboundEnabled
                && ModeCues.For(previous, engine.Controller.Requested) is { } cue)
                engine.AnnounceCue(cue);
        }
        try
        {
            engine.Start();
            return engine;
        }
        catch
        {
            engine.TranscriptChanged -= OnEngineTranscript;
            try { engine.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
            catch (Exception e) { Log.Error(e, "Libération du moteur après un échec de démarrage impossible"); }
            throw;
        }
    }

    // Thread de fond (capture de Discord) : la baisse de Discord à restaurer après un arrêt brutal.
    private AppVolumeRestore? ReadDiscordVolumeRestore() => _settings.Current.DiscordVolumeRestore;

    private void WriteDiscordVolumeRestore(AppVolumeRestore? restore)
    {
        if (!_settings.Update(s => s with { DiscordVolumeRestore = restore }))
            Log.Warn("Baisse de Discord à restaurer : enregistrement impossible");
    }

    /// <summary>Arrête le moteur courant (s'il existe) et enregistre son coût.</summary>
    private async Task StopEngineAsync()
    {
        ++_restartVersion; // annule une reconstruction en attente
        await _engineLock.WaitAsync();
        try
        {
            var engine = _engine;
            _engine = null;
            if (engine is not null) await FinishEngineAsync(engine);
        }
        finally
        {
            _engineLock.Release();
        }
    }

    /// <summary>
    /// Relance de l'assistant : le moteur est arrêté pendant l'assistant (qui ouvre lui-même micro, casque et Gemini),
    /// puis toujours relancé, même si l'assistant échoue ou est fermé sans être terminé (clé courante gardée).
    /// </summary>
    /// <param name="showWizard">Affiche l'assistant (modal) ; renvoie la clé retenue, ou null s'il n'a pas été terminé.</param>
    public async Task RunWizardAsync(Func<Task<string?>> showWizard)
    {
        Log.Info("Relance de l'assistant");
        var key = _apiKey;
        _suspended = true;
        try
        {
            await StopEngineAsync();
            Refresh();
            if (await showWizard() is { Length: > 0 } finalKey) key = finalKey;
            else Log.Info("Assistant fermé sans être terminé : clé et réglages précédents conservés");
        }
        catch (Exception e)
        {
            Log.Error(e, "Assistant : échec, reprise du moteur avec les réglages enregistrés");
            AddWarning(new LocalizedText("Warn.WizardFailed", e.Message));
        }
        finally
        {
            await ResumeAfterWizardAsync(key);
        }
    }

    // Relit les paramètres (l'assistant a pu tout changer) et relance le moteur avec la clé donnée. Ne lève pas.
    private async Task ResumeAfterWizardAsync(string apiKey)
    {
        _apiKey = apiKey;
        _suspended = false;
        try
        {
            Loc.SetLanguage(_settings.Current.UiLanguage);
            await RefreshDevicesAsync();
        }
        catch (Exception e)
        {
            Log.Error(e, "Reprise après l'assistant : relecture des paramètres incomplète");
        }
        await RestartEngineAsync();
    }

    /// <summary>Nouvelle clé API (déjà enregistrée chiffrée) : le moteur est recréé avec elle.</summary>
    public void ChangeApiKey(string apiKey)
    {
        _apiKey = apiKey;
        RestartEngineAsync().Forget(ex => Log.Error(ex, "Redémarrage du moteur en échec"));
    }

    /// <summary>
    /// Applique les paramètres de la fenêtre de paramètres : enregistrement, langue, raccourcis et volume à chaud ;
    /// le moteur n'est recréé que si un champ qu'il lit à sa construction a changé.
    /// </summary>
    public void ApplySettings(Func<AppSettings, AppSettings> change)
    {
        var before = _settings.Current;
        Save(change);
        var after = _settings.Current;

        Loc.SetLanguage(after.UiLanguage);
        LoadFromSettings();
        if (after.HotkeyMute != before.HotkeyMute || after.HotkeyDirect != before.HotkeyDirect)
        {
            OnPropertyChanged(nameof(HotkeyMute));
            OnPropertyChanged(nameof(HotkeyDirect));
            OnPropertyChanged(nameof(HotkeyHint));
            HotkeysChanged?.Invoke();
        }
        if (EngineSettings.RequiresRestart(before, after))
        {
            Log.Info("Paramètres modifiés : reconstruction du moteur");
            RestartEngineAsync().Forget(ex => Log.Error(ex, "Redémarrage du moteur en échec"));
        }
        Refresh();
    }

    /// <summary>Enregistre le coût en attente. Appelable depuis n'importe quel thread (erreur fatale) ; ne lève jamais.</summary>
    public void PersistCostBestEffort()
    {
        try { SaveCostDelta(Volatile.Read(ref _engine)); }
        catch (Exception e) { Log.Error(e, "Enregistrement du coût impossible"); }
    }

    private async Task FinishEngineAsync(Engine engine)
    {
        _tornDownMode = engine.OutboundEnabled ? engine.Controller.Requested : null;
        engine.TranscriptChanged -= OnEngineTranscript;
        try { await engine.DisposeAsync(); }
        catch (Exception e) { Log.Error(e, "Arrêt du moteur incomplet"); }
        PersistCost(engine);
        _previousEnginesCost += engine.SessionCost;
    }

    // Thread de fond : on ramène sur l'interface, dans l'ordre d'arrivée.
    private void OnEngineTranscript(TranscriptLine line, bool closed) =>
        _dispatcher.Post(() =>
        {
            if (line.Lane == LaneId.Inbound && !TextEnabled) return;
            Translation.Apply(line, closed);
        });

    // Thread de l'interface.
    private void PersistCost() => PersistCost(_engine);

    // Thread de l'interface.
    private void PersistCost(Engine? engine)
    {
        if (!SaveCostDelta(engine)) AddWarning(new LocalizedText(SaveFailedKey));
    }

    /// <summary>Ajoute au cumul le delta non encore enregistré. Thread-safe, sans toucher à l'interface ; faux si l'enregistrement a échoué.</summary>
    private bool SaveCostDelta(Engine? engine)
    {
        if (engine is null) return true;
        var delta = _costPersistence.TakeDelta(engine.SessionCost);
        if (delta == 0) return true;
        return _settings.Update(s => s with { CumulativeCostUsd = s.CumulativeCostUsd + delta });
    }
}
