using System.Collections.ObjectModel;
using System.ComponentModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.App.Pipelines;
using Polyglotte.App.Services;
using Polyglotte.App.Views;
using Polyglotte.Core.Config;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Localization;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Core.Setup;
using Polyglotte.Core.Transcripts;
using Polyglotte.Platform;

namespace Polyglotte.App.ViewModels;

public sealed record UiLanguageOption(string Code, string Name);

/// <summary>Segment de la barre de progression de l'assistant.</summary>
public sealed record WizardSegment(bool Done, bool Current);

/// <summary>
/// Assistant de premier lancement : clé API, VB-CABLE (et périphériques par défaut de Windows), micro et casque,
/// essai de traduction dans le casque, rappel Discord. Il ouvre lui-même micro, casque et Gemini : le moteur ne doit
/// pas tourner pendant ce temps. Rien n'est enregistré avant « Terminer », sauf la langue de l'interface.
/// Thread de l'interface ; <see cref="DisposeAsync"/> à la fermeture de la fenêtre.
/// </summary>
public sealed partial class WizardViewModel : ObservableObject, IAsyncDisposable
{
    private readonly SettingsService _settings;
    private readonly IPlatformServices _platform;
    private readonly IAudioDeviceCatalog _catalog;
    private readonly ISecretStore _secrets;
    private readonly Dispatcher _dispatcher;
    private readonly WizardFlow _flow = new();
    private readonly DispatcherTimer _levelTimer;
    private readonly ICuePlayer _cues;
    private AudioDeviceInfo? _cable;
    private MicLevelProbe? _probe;
    private int _probeVersion;
    // Ouvertures/fermetures du vumètre et de l'essai, exécutées l'une après l'autre (thread de l'interface) :
    // la fermeture de l'assistant attend celles en cours, et une ouverture qui aboutit après se referme aussitôt.
    private Task _probeWork = Task.CompletedTask;
    private Task _trialWork = Task.CompletedTask;
    private TranslationTrial? _trial;
    private decimal _trialCost;
    private volatile string? _cueHeadsetId;
    private bool _disposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApiKeyStep), nameof(IsCableStep), nameof(IsDevicesStep), nameof(IsTestStep),
        nameof(IsDiscordStep), nameof(StepText), nameof(StepTitle), nameof(StepShort), nameof(Progress))]
    private WizardStep _step = WizardStep.ApiKey;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsFrench), nameof(IsEnglish))] private string _uiLanguage = Loc.Language;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CableMissingChecked))] private bool _cableChecked;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CableMissingChecked))] private bool _cableFound;
    [ObservableProperty] private string? _cableName;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDefaultProblem))] private bool _defaultOutputIsCable;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasDefaultProblem))] private bool _defaultInputIsCable;

    [ObservableProperty] private string? _selectedMicId;
    [ObservableProperty] private string? _selectedHeadsetId;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TranslatesIntoOwnLanguage))] private string _sourceLanguage = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TranslatesIntoOwnLanguage))] private string _outboundTarget = "";
    [ObservableProperty] private double _micLevel;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartTestCommand), nameof(StopTestCommand))]
    private bool _isTestRunning;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartTestCommand), nameof(StopTestCommand))]
    private bool _isTestBusy;

    [ObservableProperty] private string _testStatus = "";
    [ObservableProperty] private string _heardText = "";
    [ObservableProperty] private string _translatedText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TestErrorText))] private LocalizedText? _testError;

    /// <param name="existingKey">
    /// Clé déjà enregistrée (lue par l'appelant hors du thread de l'interface : le Trousseau de macOS peut demander
    /// l'accès), ou null.
    /// </param>
    public WizardViewModel(SettingsService settings, IPlatformServices platform, ISecretStore secrets, string? existingKey, Dispatcher dispatcher)
    {
        _settings = settings;
        _platform = platform;
        _catalog = platform.Devices;
        _secrets = secrets;
        _dispatcher = dispatcher;
        _sourceLanguage = settings.Current.SourceLanguage;
        _outboundTarget = settings.Current.OutboundTarget;
        ApiKey = new ApiKeyEditorViewModel(() => _settings.Current, existingKey);
        ApiKey.PropertyChanged += OnApiKeyChanged;
        _cues = platform.CreateCuePlayer(() => _cueHeadsetId);
        _platform.PermissionChanged += OnPermissionChanged;
        _levelTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => OnLevelTick());
        _levelTimer.Stop();
        Loc.LanguageChanged += OnLanguageChanged;
        UpdateFlow();
    }

    public ApiKeyEditorViewModel ApiKey { get; }

    /// <summary>Clé retenue à la fin de l'assistant (valable quand <see cref="Finished"/> a été levé).</summary>
    public string? FinalApiKey { get; private set; }

    /// <summary>Assistant terminé ; l'argument est faux si les paramètres n'ont pas pu être enregistrés.</summary>
    public event Action<bool>? Finished;

    public IReadOnlyList<UiLanguageOption> UiLanguages { get; } =
        Core.Localization.UiLanguages.All.Select(c => new UiLanguageOption(c, Core.Localization.UiLanguages.NativeName(c))).ToList();

    /// <summary>Langues proposées pour « Ma langue » et la cible de ma voix (enregistrées à la fin, utilisées par l'essai).</summary>
    public IReadOnlyList<LanguageOption> Languages { get; } = LanguageOption.CreateAll();

    /// <summary>Ma voix serait « traduite » dans ma propre langue : avertissement.</summary>
    public bool TranslatesIntoOwnLanguage => LanguagePairs.TranslatesIntoOwnLanguage(SourceLanguage, OutboundTarget);

    public ObservableCollection<AudioDeviceInfo> Mics { get; } = new();
    public ObservableCollection<AudioDeviceInfo> Headsets { get; } = new();

    public bool IsApiKeyStep => Step == WizardStep.ApiKey;
    public bool IsCableStep => Step == WizardStep.Cable;
    public bool IsDevicesStep => Step == WizardStep.Devices;
    public bool IsTestStep => Step == WizardStep.Test;
    public bool IsDiscordStep => Step == WizardStep.Discord;

    public string StepText => Loc.Format("Wizard.StepOf", _flow.Index + 1, WizardFlow.StepCount);
    public string StepTitle => Loc.Get(UiKeys.WizardStepTitle(Step));

    /// <summary>« 2 / 5 » (en-tête).</summary>
    public string StepShort => Loc.Format("Wizard.StepShort", _flow.Index + 1, WizardFlow.StepCount);

    /// <summary>Barre de progression : un segment par étape (fait, en cours, à venir).</summary>
    public IReadOnlyList<WizardSegment> Progress =>
        WizardFlow.Progress(Step).Select(m => new WizardSegment(m == WizardStepMark.Done, m == WizardStepMark.Current)).ToList();

    public bool IsFrench => Core.Localization.UiLanguages.Normalize(UiLanguage) == Core.Localization.UiLanguages.French;
    public bool IsEnglish => !IsFrench;

    /// <summary>Sélecteur FR | EN de l'en-tête.</summary>
    [RelayCommand]
    private void SetUiLanguage(string code) => UiLanguage = code;

    /// <summary>Vérification faite et câble absent : carte « non installé » avec la marche à suivre.</summary>
    public bool CableMissingChecked => CableChecked && !CableFound;

    public bool HasDefaultProblem => DefaultOutputIsCable || DefaultInputIsCable;

    public string? TestErrorText => TestError?.ToString();

    public string HotkeysText => Loc.Format("Wizard.Discord.Hotkeys", _settings.Current.HotkeyMute, _settings.Current.HotkeyDirect);

    // ---- Navigation -------------------------------------------------------------------------

    private void OnApiKeyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ApiKeyEditorViewModel.HasKey) or nameof(ApiKeyEditorViewModel.Result)) UpdateFlow();
    }

    private void UpdateFlow()
    {
        _flow.HasKey = ApiKey.HasKey;
        _flow.KeyRefused = ApiKey.IsRefused;
        _flow.CableFound = CableFound;
        _flow.MicChosen = SelectedMicId is not null;
        _flow.HeadsetChosen = SelectedHeadsetId is not null;
        NextCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
        FinishCommand.NotifyCanExecuteChanged();
    }

    private bool CanGoNext() => _flow.CanGoNext;
    private bool CanGoBack() => _flow.CanGoBack;
    private bool CanFinish() => _flow.CanFinish;

    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private Task NextAsync() => MoveAsync(_flow.GoNext);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private Task BackAsync() => MoveAsync(_flow.GoBack);

    private async Task MoveAsync(Func<bool> move)
    {
        var leaving = Step;
        if (!move()) return;
        await LeaveAsync(leaving);
        Step = _flow.Step;
        UpdateFlow();
        await EnterAsync(Step);
    }

    private async Task LeaveAsync(WizardStep step)
    {
        if (step == WizardStep.Devices) await StopProbeAsync();
        if (step == WizardStep.Test) await StopTrialAsync();
    }

    private async Task EnterAsync(WizardStep step)
    {
        switch (step)
        {
            case WizardStep.Cable:
                await CheckCableAsync();
                break;
            case WizardStep.Devices:
                await LoadDevicesAsync();
                StartProbe();
                break;
        }
    }

    [RelayCommand(CanExecute = nameof(CanFinish))]
    private async Task FinishAsync()
    {
        if (ApiKey.EffectiveKey is not { } key) return;
        await StopProbeAsync();
        await StopTrialAsync();
        // Nouvelle clé : chiffrée et enregistrée seulement maintenant (jamais en clair).
        var keySaved = !ApiKey.IsNewKey || await Task.Run(() => _secrets.Save(key)); // Trousseau : hors de l'interface
        var mic = Mics.FirstOrDefault(d => d.Id == SelectedMicId);
        var headset = Headsets.FirstOrDefault(d => d.Id == SelectedHeadsetId);
        var cable = _cable;
        var (source, target) = (SourceLanguage, OutboundTarget);
        var saved = _settings.Update(s => LanguagePairs.WithSourceLanguage(s, source) with
        {
            OutboundTarget = target,
            MicDeviceId = mic?.Id ?? s.MicDeviceId,
            MicDeviceName = mic?.Name ?? s.MicDeviceName,
            HeadsetDeviceId = headset?.Id ?? s.HeadsetDeviceId,
            HeadsetDeviceName = headset?.Name ?? s.HeadsetDeviceName,
            CableDeviceId = cable?.Id ?? s.CableDeviceId,
            CableDeviceName = cable?.Name ?? s.CableDeviceName,
            UiLanguage = Loc.Language,
            WizardCompleted = true,
        }) && keySaved;
        if (saved) Log.Info("Assistant terminé : paramètres enregistrés");
        else Log.Warn("Assistant terminé, mais paramètres non enregistrés");
        FinalApiKey = key;
        Finished?.Invoke(saved);
    }

    // ---- Langue de l'interface ----------------------------------------------------------------

    partial void OnUiLanguageChanged(string value)
    {
        Loc.SetLanguage(value);
        _settings.Update(s => s with { UiLanguage = Loc.Language });
    }

    private void OnLanguageChanged()
    {
        foreach (var language in Languages) language.Refresh();
        OnPropertyChanged(nameof(StepText));
        OnPropertyChanged(nameof(StepTitle));
        OnPropertyChanged(nameof(StepShort));
        OnPropertyChanged(nameof(TestErrorText));
        OnPropertyChanged(nameof(HotkeysText));
        UpdateTestStatus();
    }

    // ---- VB-CABLE ---------------------------------------------------------------------------

    [RelayCommand]
    private async Task CheckCableAsync()
    {
        try
        {
            var (devices, outputs, inputs) = await Task.Run(() => (_catalog.List(), _catalog.Defaults(false), _catalog.Defaults(true)));
            _cable = DeviceResolver.FindCableInput(devices);
            var defaults = DefaultDeviceCheck.Evaluate(outputs, inputs);
            CableFound = _cable is not null;
            CableName = _cable?.Name;
            DefaultOutputIsCable = defaults.OutputIsCable;
            DefaultInputIsCable = defaults.InputIsCable;
            Log.Info("Assistant : VB-CABLE {Found}, sortie par défaut = câble : {Out}, entrée par défaut = câble : {In}",
                CableFound ? "présent" : "absent", defaults.OutputIsCable, defaults.InputIsCable);
        }
        catch (Exception e)
        {
            Log.Error(e, "Assistant : détection de VB-CABLE impossible");
        }
        CableChecked = true;
        UpdateFlow();
    }

    [RelayCommand]
    private void OpenVbCable() => Links.Open(_platform.CableDownloadUrl);

    [RelayCommand]
    private void OpenSoundSettings()
    {
        try { _platform.OpenSoundSettings(); }
        catch (Exception e) { Log.Warn("Ouverture des paramètres de son impossible : {Message}", e.Message); }
    }

    // ---- Micro et casque --------------------------------------------------------------------

    private async Task LoadDevicesAsync()
    {
        try
        {
            var (devices, outputs, inputs) = await Task.Run(() => (_catalog.List(), DeviceChoice.HeadsetDefaults(_catalog), _catalog.Defaults(true)));
            var mics = devices.Where(d => d.IsCapture && DeviceChoice.IsAllowedForMic(d)).ToList();
            var headsets = devices.Where(d => !d.IsCapture && DeviceChoice.IsAllowedForHeadset(d)).ToList();
            // Vider les listes remet la sélection à null : on retient d'abord le choix fait dans l'assistant (retour arrière).
            var previousMic = SelectedMicId;
            var previousHeadset = SelectedHeadsetId;
            Replace(Mics, mics);
            Replace(Headsets, headsets);
            var s = _settings.Current;
            // Choix déjà fait, sinon enregistré, sinon celui de PreferredDeviceHint, sinon le périphérique par défaut du système
            // (casque : communication, puis multimédia, jamais le câble), sinon le premier.
            SelectedMicId = (mics.FirstOrDefault(d => d.Id == previousMic) ?? DeviceChoice.Mic(s, devices)
                ?? FirstAllowed(inputs, mics) ?? mics.FirstOrDefault())?.Id;
            // Casque enregistré mais débranché : on propose quand même celui du système plutôt qu'aucun.
            SelectedHeadsetId = (headsets.FirstOrDefault(d => d.Id == previousHeadset) ?? DeviceChoice.Headset(s, devices, outputs)
                ?? DeviceResolver.DefaultHeadset(devices, outputs))?.Id;
        }
        catch (Exception e)
        {
            Log.Error(e, "Assistant : liste des périphériques impossible");
        }
        UpdateFlow();
    }

    private static AudioDeviceInfo? FirstAllowed(IEnumerable<AudioDeviceInfo?> defaults, IReadOnlyList<AudioDeviceInfo> allowed) =>
        defaults.Select(d => allowed.FirstOrDefault(a => a.Id == d?.Id)).FirstOrDefault(d => d is not null);

    private static void Replace(ObservableCollection<AudioDeviceInfo> target, IEnumerable<AudioDeviceInfo> items)
    {
        target.Clear();
        foreach (var d in items) target.Add(d);
    }

    partial void OnSelectedMicIdChanged(string? value)
    {
        UpdateFlow();
        if (IsDevicesStep) StartProbe();
    }

    // Thread du pool (macOS : réponse à la demande d'accès au micro) : le vumètre se rouvre s'il est affiché.
    private void OnPermissionChanged() => _dispatcher.Post(() =>
    {
        if (!_disposed && IsDevicesStep) StartProbe();
    });

    partial void OnSelectedHeadsetIdChanged(string? value)
    {
        _cueHeadsetId = value;
        UpdateFlow();
    }

    // Vumètre : le micro choisi est ouvert tant que l'étape est affichée (un seul à la fois).
    private void StartProbe()
    {
        var version = ++_probeVersion;
        _probeWork = After(_probeWork, () => OpenProbeAsync(version));
    }

    private Task StopProbeAsync()
    {
        ++_probeVersion;
        return _probeWork = After(_probeWork, CloseProbeAsync);
    }

    private async Task OpenProbeAsync(int version)
    {
        await CloseProbeAsync();
        if (version != _probeVersion || _disposed || SelectedMicId is not { } id) return;
        var probe = await Task.Run(() => MicLevelProbe.Open(_platform, id));
        if (probe is null) return;
        if (version != _probeVersion || _disposed)
        {
            await Task.Run(probe.Dispose);
            return;
        }
        _probe = probe;
        _levelTimer.Start();
    }

    private async Task CloseProbeAsync()
    {
        var probe = _probe;
        _probe = null;
        if (_trial is null) _levelTimer.Stop();
        MicLevel = 0;
        if (probe is not null) await Task.Run(probe.Dispose);
    }

    /// <summary>Exécute <paramref name="next"/> après <paramref name="previous"/> (dont l'échec a déjà été traité).</summary>
    private static async Task After(Task previous, Func<Task> next)
    {
        try { await previous; }
        catch (Exception) { /* journalisé par l'opération elle-même */ }
        await next();
    }

    private void OnLevelTick()
    {
        var db = _trial?.MicLevel.Dbfs ?? _probe?.Level.Dbfs ?? double.NegativeInfinity;
        MicLevel = MainViewModel.Meter(db);
        UpdateTestStatus();
    }

    // ---- Essai ------------------------------------------------------------------------------

    private bool CanStartTest() => !IsTestRunning && !IsTestBusy;
    private bool CanStopTest() => IsTestRunning && !IsTestBusy;

    [RelayCommand(CanExecute = nameof(CanStartTest))]
    private Task StartTestAsync()
    {
        IsTestBusy = true;
        return _trialWork = After(_trialWork, StartTrialAsync);
    }

    [RelayCommand(CanExecute = nameof(CanStopTest))]
    private Task StopTestAsync() => StopTrialAsync();

    private Task StopTrialAsync() => _trialWork = After(_trialWork, CloseTrialAsync);

    private async Task StartTrialAsync()
    {
        IsTestBusy = true;
        TestError = null;
        HeardText = TranslatedText = "";
        try
        {
            if (_disposed || !IsTestStep || _trial is not null) return;
            if (ApiKey.EffectiveKey is not { } key || SelectedMicId is not { } micId || SelectedHeadsetId is not { } headsetId) return;
            var settings = LanguagePairs.WithSourceLanguage(_settings.Current, SourceLanguage) with { OutboundTarget = OutboundTarget };
            var trial = await Task.Run(() => TranslationTrial.Start(settings, key, _platform, micId, headsetId));
            if (_disposed || !IsTestStep)
            {
                // Assistant fermé ou étape quittée pendant l'ouverture : on referme aussitôt.
                await trial.DisposeAsync();
                _trialCost += trial.Cost;
                return;
            }
            trial.LineChanged += OnTrialLine;
            _trial = trial;
            IsTestRunning = true;
            _levelTimer.Start();
        }
        catch (Exception e)
        {
            Log.Error(e, "Assistant : essai de traduction impossible");
            TestError = new LocalizedText("Wizard.Test.StartFailed", e.Message);
        }
        finally
        {
            IsTestBusy = false;
            UpdateTestStatus();
        }
    }

    private async Task CloseTrialAsync()
    {
        var trial = _trial;
        _trial = null;
        IsTestRunning = false;
        if (_probe is null) _levelTimer.Stop();
        MicLevel = 0;
        if (trial is not null)
        {
            IsTestBusy = true;
            trial.LineChanged -= OnTrialLine;
            try
            {
                await trial.DisposeAsync();
            }
            finally
            {
                _trialCost += trial.Cost;
                IsTestBusy = false;
            }
        }
        UpdateTestStatus();
    }

    // Thread de fond (voie de l'essai).
    private void OnTrialLine(TranscriptLine line) => _dispatcher.Post(() =>
    {
        HeardText = line.Original.Trim();
        TranslatedText = line.Translated.Trim();
    });

    private void UpdateTestStatus() =>
        TestStatus = _trial is { } trial
            ? Loc.Format("Wizard.Test.Status", Loc.Get(LaneStatusKeys.Label(trial.State)))
            : Loc.Get("Wizard.Test.Stopped");

    [RelayCommand]
    private Task PlayFallbackCueAsync() => PlayCueAsync(Cue.FallbackToDirect);

    [RelayCommand]
    private Task PlayBackCueAsync() => PlayCueAsync(Cue.BackToTranslate);

    private async Task PlayCueAsync(Cue cue)
    {
        TestError = null;
        var error = await Task.Run(() =>
        {
            _cues.Play(cue);
            return _cues.LastError;
        });
        if (error is null) return;
        Log.Warn("Assistant : son {Cue} non joué : {Error}", cue, error.Message);
        // Casque absent : message traduit (les autres erreurs du système sont affichées telles quelles).
        TestError = error is AudioDeviceUnavailableException
            ? new LocalizedText("Wizard.Test.CueFailed", new LocalizedText("Device.HeadsetMissing"))
            : new LocalizedText("Wizard.Test.CueFailed", error.Message);
    }

    // ---- Fermeture --------------------------------------------------------------------------

    /// <summary>
    /// Ferme le vumètre, l'essai et les sons, après les ouvertures/fermetures en cours (une ouverture qui aboutit
    /// pendant ce temps se referme d'elle-même) ; ajoute ensuite le coût de l'essai au cumul.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        Loc.LanguageChanged -= OnLanguageChanged;
        _platform.PermissionChanged -= OnPermissionChanged;
        ApiKey.PropertyChanged -= OnApiKeyChanged;
        ApiKey.Dispose();
        _levelTimer.Stop();
        await StopProbeAsync();
        await StopTrialAsync();
        await Task.Run(_cues.Dispose);
        if (_trialCost > 0) _settings.Update(s => s with { CumulativeCostUsd = s.CumulativeCostUsd + _trialCost });
    }
}
