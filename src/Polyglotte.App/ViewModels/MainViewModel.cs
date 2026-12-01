using Polyglotte.Core;
using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.App.Pipelines;
using Polyglotte.App.Services;
using Polyglotte.Core.Config;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Localization;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Fenêtre principale. Interroge le moteur toutes les 100 ms (niveaux, états, coût) ; les transcriptions
/// arrivent par événement et sont ramenées sur le thread de l'interface. Un changement de périphérique, de
/// langue ou d'activation recrée le moteur hors du thread de l'interface (voir MainViewModel.Engine.cs).
/// Tous les textes passent par <see cref="Loc"/> et sont retraduits au changement de langue.
/// À utiliser sur le thread de l'interface.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private const string SaveFailedKey = "Warn.SettingsNotSaved";

    private readonly SettingsService _settings;
    private readonly IPlatformServices _platform;
    private readonly IAudioDeviceCatalog _catalog;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _refreshTimer;
    private readonly DispatcherTimer _costTimer;
    private readonly DispatcherTimer _volumeSaveTimer;
    private readonly DispatcherTimer _originalVolumeTimer;
    private readonly DispatcherTimer _devicesTimer;
    private readonly List<LocalizedText> _warnings = new();
    private IReadOnlyList<AudioDeviceInfo> _devices = [];
    private IReadOnlyList<AudioDeviceInfo?> _headsetDefaults = [];
    private bool _loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTranslate), nameof(IsDirect), nameof(IsMute))]
    private VoiceMode _requestedMode = VoiceMode.Translate;

    [ObservableProperty] private string _effectiveText = "";
    [ObservableProperty] private string _outboundStateText = "";
    [ObservableProperty] private string _inboundStateText = "";
    [ObservableProperty] private double _micLevel;
    [ObservableProperty] private double _discordLevel;
    [ObservableProperty] private double _micDbfs = double.NegativeInfinity;
    [ObservableProperty] private double _discordDbfs = double.NegativeInfinity;
    [ObservableProperty] private string _discordText = "";
    [ObservableProperty] private string _lastOutboundSentence = "—";
    [ObservableProperty] private string _costText = "";
    [ObservableProperty] private bool _keyOk = true;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _canChangeMode = true;

    [ObservableProperty] private string? _selectedMicId;
    [ObservableProperty] private string? _selectedCableId;
    [ObservableProperty] private string? _selectedHeadsetId;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OutboundPair), nameof(TranslatesIntoOwnLanguage), nameof(HasSwappedTargets), nameof(FixSwappedText))]
    private string _sourceLanguage;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OutboundTitle), nameof(OutboundPair), nameof(TranslatesIntoOwnLanguage), nameof(HasSwappedTargets), nameof(FixSwappedText))]
    private string _outboundTarget;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(InboundTitle), nameof(InboundPair), nameof(HasSwappedTargets), nameof(FixSwappedText))]
    private string _inboundTarget;
    [ObservableProperty] private bool _inboundEnabled;
    [ObservableProperty] private bool _textEnabled;
    [ObservableProperty] private bool _dubEnabled;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DubVolumeText))] private double _dubVolume;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OriginalVoicesVolumeText))] private double _originalVoicesVolume;
    [ObservableProperty] private bool _noCableOutput;

    public MainViewModel(SettingsService settings, string apiKey, IPlatformServices platform, ISecretStore secrets, Dispatcher dispatcher)
    {
        _settings = settings;
        _apiKey = apiKey;
        _platform = platform;
        _catalog = platform.Devices;
        Secrets = secrets;
        _dispatcher = dispatcher;
        Translation = new TranslationViewModel(settings);
        Translation.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TranslationViewModel.LastOutboundText)) UpdateLastOutboundSentence();
        };

        var s = settings.Current;
        _sourceLanguage = s.SourceLanguage;
        _outboundTarget = s.OutboundTarget;
        _inboundTarget = s.InboundTarget;
        _inboundEnabled = s.InboundEnabled;
        _textEnabled = s.TextEnabled;
        _dubEnabled = s.DubEnabled;
        _dubVolume = s.DubVolume;
        _originalVoicesVolume = s.OriginalVoicesVolume;
        _canChangeMode = s.OutboundEnabled;
        if (!s.OutboundEnabled)
        {
            _requestedMode = VoiceMode.Mute;
            _desiredMode = (int)VoiceMode.Mute;
        }
        // Le détail (français) est dans le journal ; l'interface affiche un message traduit.
        if (settings.LoadError is not null) _warnings.Add(new LocalizedText("Warn.SettingsLoadFailed"));

        _refreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Refresh());
        _costTimer = new DispatcherTimer(TimeSpan.FromSeconds(60), DispatcherPriority.Background, (_, _) => PersistCost());
        _volumeSaveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _volumeSaveTimer.Tick += (_, _) =>
        {
            _volumeSaveTimer.Stop();
            SaveVolumes();
        };
        // Les voix originales : appliquées 100 ms après le dernier mouvement du curseur (Windows règle le mélangeur).
        _originalVolumeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _originalVolumeTimer.Tick += (_, _) =>
        {
            _originalVolumeTimer.Stop();
            if (_engine is { } engine) engine.OriginalVoicesVolume = (float)OriginalVoicesVolume;
        };
        _devicesTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _devicesTimer.Tick += async (_, _) =>
        {
            _devicesTimer.Stop();
            await RefreshDevicesAsync();
        };
        _refreshTimer.Stop();
        _costTimer.Stop();
    }

    public TranslationViewModel Translation { get; }

    public SettingsService Settings => _settings;

    public IPlatformServices Platform => _platform;

    /// <summary>Coffre de la clé API (changement de clé, assistant).</summary>
    public ISecretStore Secrets { get; }

    public ObservableCollection<AudioDeviceInfo> Mics { get; } = new();
    /// <summary>Sorties proposées pour la voix traduite (« Vers ») : le câble virtuel seulement.</summary>
    public ObservableCollection<AudioDeviceInfo> Outputs { get; } = new();
    public ObservableCollection<AudioDeviceInfo> Headsets { get; } = new();

    public IReadOnlyList<LanguageOption> Languages { get; } = LanguageOption.CreateAll();

    /// <summary>« 80 % » : volume du doublage.</summary>
    public string DubVolumeText => Percent(DubVolume);

    /// <summary>« 100 % » : volume des voix originales de Discord.</summary>
    public string OriginalVoicesVolumeText => Percent(OriginalVoicesVolume);

    private static string Percent(double volume) => Loc.Format("Main.Percent", (int)Math.Round(Math.Clamp(volume, 0, 1) * 100));

    public string HotkeyMute => _settings.Current.HotkeyMute;
    public string HotkeyDirect => _settings.Current.HotkeyDirect;
    public string HotkeyHint => Loc.Format("Main.HotkeyHint", HotkeyMute, HotkeyDirect);

    public string OutboundTitle => Loc.Format("Main.OutboundTitle", OutboundTarget.ToUpperInvariant());
    public string InboundTitle => Loc.Format("Main.InboundTitle", InboundTarget.ToUpperInvariant());

    /// <summary>Ma voix serait « traduite » dans ma propre langue : avertissement ambre dans « Ma voix ».</summary>
    public bool TranslatesIntoOwnLanguage => LanguagePairs.TranslatesIntoOwnLanguage(SourceLanguage, OutboundTarget);

    private AppSettings DisplayedPair => _settings.Current with
    {
        SourceLanguage = SourceLanguage, OutboundTarget = OutboundTarget, InboundTarget = InboundTarget,
    };

    /// <summary>Cibles inversées (ma voix vers ma langue, les autres vers une autre) : correction proposée d'un clic.</summary>
    public bool HasSwappedTargets => LanguagePairs.HasSwappedTargets(DisplayedPair);

    /// <summary>« Corriger : FR → EN / → FR ».</summary>
    public string FixSwappedText
    {
        get
        {
            var f = LanguagePairs.FixSwappedTargets(DisplayedPair);
            return Loc.Format("Main.FixSwapped", f.SourceLanguage.ToUpperInvariant(), f.OutboundTarget.ToUpperInvariant(), f.InboundTarget.ToUpperInvariant());
        }
    }

    /// <summary>Remet les cibles à l'endroit, enregistre et reconstruit le moteur.</summary>
    [RelayCommand]
    private void FixSwappedTargets()
    {
        Log.Info("Cibles inversées corrigées d'un clic");
        ApplySettings(LanguagePairs.FixSwappedTargets);
    }

    public bool IsTranslate { get => RequestedMode == VoiceMode.Translate; set { if (value) SetMode(VoiceMode.Translate); } }
    public bool IsDirect { get => RequestedMode == VoiceMode.Direct; set { if (value) SetMode(VoiceMode.Direct); } }
    public bool IsMute { get => RequestedMode == VoiceMode.Mute; set { if (value) SetMode(VoiceMode.Mute); } }

    /// <summary>Les raccourcis enregistrés ont changé (paramètres) : la fenêtre doit les réenregistrer.</summary>
    public event Action? HotkeysChanged;

    /// <summary>Dernière liste des périphériques actifs (capture et rendu).</summary>
    public IReadOnlyList<AudioDeviceInfo> Devices => _devices;

    /// <summary>La liste des périphériques vient d'être relue (branchement à chaud, retour de l'assistant).</summary>
    public event Action? DevicesRefreshed;

    // ---- Cycle de vie -----------------------------------------------------------------------

    public async void Start()
    {
        Loc.LanguageChanged += OnLanguageChanged;
        _catalog.DevicesChanged += OnDevicesChanged;
        _refreshTimer.Start();
        _costTimer.Start();
        if (_settings.LastSaveFailed) AddWarning(new LocalizedText(SaveFailedKey));
        await RefreshDevicesAsync();
        await RestartEngineAsync();
    }

    private Task? _shutdown;

    /// <summary>
    /// Arrête le moteur et enregistre le coût, une seule fois : les appels suivants (fermeture de la fenêtre après un
    /// arrêt de l'appli) rendent le même arrêt. Thread de l'interface.
    /// </summary>
    public Task ShutdownAsync() => _shutdown ??= ShutdownCoreAsync();

    private async Task ShutdownCoreAsync()
    {
        _shuttingDown = true;
        Loc.LanguageChanged -= OnLanguageChanged;
        _catalog.DevicesChanged -= OnDevicesChanged;
        _refreshTimer.Stop();
        _costTimer.Stop();
        _devicesTimer.Stop();
        _originalVolumeTimer.Stop();
        if (_volumeSaveTimer.IsEnabled)
        {
            _volumeSaveTimer.Stop();
            SaveVolumes();
        }
        await StopEngineAsync();
    }

    public void AddWarning(LocalizedText message)
    {
        if (_warnings.Contains(message)) return;
        _warnings.Add(message);
        Refresh();
    }

    /// <summary>Retire les avertissements de cette clé (ex. raccourcis, avant de les réenregistrer).</summary>
    public void RemoveWarnings(string key)
    {
        if (_warnings.RemoveAll(w => w.Key == key) > 0) Refresh();
    }

    private void OnLanguageChanged()
    {
        foreach (var language in Languages) language.Refresh();
        OnPropertyChanged(nameof(OutboundTitle));
        OnPropertyChanged(nameof(InboundTitle));
        OnPropertyChanged(nameof(FixSwappedText));
        OnPropertyChanged(nameof(HotkeyHint));
        OnPropertyChanged(nameof(DubVolumeText));
        OnPropertyChanged(nameof(OriginalVoicesVolumeText));
        OnPropertyChanged(nameof(IsFrench));
        OnPropertyChanged(nameof(IsEnglish));
        UpdateLastOutboundSentence();
        Translation.OnLanguageChanged();
        Refresh();
    }

    // ---- Modes ------------------------------------------------------------------------------

    // Le ViewModel est la référence du mode demandé : un changement pendant une reconstruction du moteur
    // (y compris le muet d'urgence) n'est jamais perdu. Il est appliqué au moteur en démarrage s'il est déjà
    // publié, sinon lu à sa création (sous le même verrou), puis vérifié une dernière fois après.
    private void SetMode(VoiceMode mode)
    {
        if (!CanChangeMode) return;
        if (_engine is { } engine)
        {
            engine.Controller.SetRequested(mode);
            RequestedMode = engine.Controller.Requested;
            return;
        }
        lock (_modeLock)
        {
            RequestedMode = mode;
            Interlocked.Exchange(ref _desiredMode, (int)mode);
            if (_startingEngine is { } starting) starting.Controller.SetRequested(mode);
        }
    }

    /// <summary>Raccourci : Muet ↔ mode précédent.</summary>
    public void ToggleMute()
    {
        if (!CanChangeMode) return;
        if (_engine is { } engine)
        {
            engine.Controller.ToggleMute();
            RequestedMode = engine.Controller.Requested;
            return;
        }
        SetMode(RequestedMode == VoiceMode.Mute ? _lastNonMute : VoiceMode.Mute);
    }

    /// <summary>Raccourci : Traduire ↔ Direct.</summary>
    public void ToggleDirect()
    {
        if (!CanChangeMode) return;
        if (_engine is { } engine)
        {
            engine.Controller.ToggleDirect();
            RequestedMode = engine.Controller.Requested;
            return;
        }
        SetMode(RequestedMode == VoiceMode.Direct ? VoiceMode.Translate : VoiceMode.Direct);
    }

    partial void OnRequestedModeChanged(VoiceMode value)
    {
        if (value != VoiceMode.Mute) _lastNonMute = value;
        Interlocked.Exchange(ref _desiredMode, (int)value);
    }

    private static string ModeName(VoiceMode mode) => Loc.Get(UiKeys.Mode(mode));

    // ---- Rafraîchissement -------------------------------------------------------------------

    private void Refresh()
    {
        var engine = _engine;
        var problems = _warnings.Select(w => w.ToString()).ToList();
        if (_engineError is not null) problems.Add(_engineError.ToString());

        if (engine is null)
        {
            if (_engineError is null) OutboundStateText = InboundStateText = Loc.Get("Main.Starting");
            MicLevel = DiscordLevel = 0;
            MicDbfs = DiscordDbfs = double.NegativeInfinity;
            UpdateDisplay(null, RequestedMode, RequestedMode, null);
        }
        else
        {
            var controller = engine.Controller;
            RequestedMode = controller.Requested;
            var effective = controller.Effective;
            EffectiveText = effective == RequestedMode ? ""
                : controller.FallbackReason is { } reason ? Loc.Format("Main.EffectiveModeWithReason", ModeName(effective), Loc.Get(reason))
                : Loc.Format("Main.EffectiveMode", ModeName(effective));

            var outbound = Loc.Get(engine.OutboundStateKey);
            OutboundStateText = engine.OutboundLatency is { } l && engine.OutboundState == LaneState.Live
                ? Loc.Format("Main.LaneWithLatency", outbound, l.TotalSeconds)
                : outbound;
            InboundStateText = Loc.Get(engine.InboundStateKey);
            MicDbfs = engine.MicLevelDbfs;
            DiscordDbfs = engine.DiscordLevelDbfs;
            MicLevel = Meter(MicDbfs);
            DiscordLevel = Meter(DiscordDbfs);
            DiscordText = Loc.Get(!engine.InboundEnabled ? "Main.Discord.Disabled"
                : engine.DiscordAttached ? "Main.Discord.Attached" : "Main.Discord.NotAttached");
            KeyOk = !engine.KeyRefused;
            problems.AddRange(engine.DeviceProblems.Select(Loc.Get));
            UpdateDisplay(engine, RequestedMode, effective, controller.FallbackReason);
        }

        var session = _previousEnginesCost + (engine?.SessionCost ?? 0m);
        var total = _settings.Current.CumulativeCostUsd + (engine is null ? 0m : _costPersistence.Pending(engine.SessionCost));
        CostText = Loc.Format("Main.Cost", session, total);
        SessionCostText = Loc.Format("Main.Money", session);
        TotalCostText = Loc.Format("Main.Money", total);
        StatusText = string.Join(Environment.NewLine, problems.Distinct());
    }

    /// <summary>Niveau dBFS ramené sur 0..1 (−60 dBFS = 0).</summary>
    public static double Meter(double dbfs) =>
        double.IsNegativeInfinity(dbfs) || double.IsNaN(dbfs) ? 0 : Math.Clamp((dbfs + 60) / 60, 0, 1);

    private void UpdateLastOutboundSentence() =>
        LastOutboundSentence = Translation.LastOutboundText is { } t ? Loc.Format("Main.Quoted", t) : "—";

    // ---- Périphériques ----------------------------------------------------------------------

    // Thread de fond (catalogue) : anti-rebond sur l'interface.
    private void OnDevicesChanged() => _dispatcher.Post(() =>
    {
        _devicesTimer.Stop();
        _devicesTimer.Start();
    });

    private async Task RefreshDevicesAsync()
    {
        try { (_devices, _headsetDefaults) = await Task.Run(() => (_catalog.List(), DeviceChoice.HeadsetDefaults(_catalog))); }
        catch (Exception e)
        {
            Log.Error(e, "Liste des périphériques impossible");
            return;
        }
        _loading = true;
        try
        {
            Replace(Mics, _devices.Where(d => d.IsCapture && DeviceChoice.IsAllowedForMic(d)));
            Replace(Outputs, _devices.Where(DeviceResolver.IsCableOutput));
            Replace(Headsets, _devices.Where(d => !d.IsCapture && DeviceChoice.IsAllowedForHeadset(d)));
            NoCableOutput = Outputs.Count == 0;
        }
        finally
        {
            _loading = false;
        }
        ForgetNonCableOutput();
        LoadFromSettings();
        DevicesRefreshed?.Invoke();
    }

    /// <summary>
    /// Un « Vers » enregistré qui n'est pas le câble virtuel (un casque choisi par erreur) : la voix traduite irait dans
    /// le casque et Discord n'entendrait rien. Il est ignoré (le câble trouvé le remplace), oublié, et signalé.
    /// </summary>
    private void ForgetNonCableOutput()
    {
        var s = _settings.Current;
        var choice = DeviceResolver.ChooseCable(s.CableDeviceId, s.CableDeviceName, _devices);
        if (!choice.SavedIsNotCable) return;
        var name = s.CableDeviceName ?? s.CableDeviceId ?? "";
        Log.Warn("Sortie « Vers » enregistrée qui n'est pas le câble virtuel ({Device}) : ignorée", name);
        Save(x => x with { CableDeviceId = null, CableDeviceName = null });
        AddWarning(new LocalizedText(choice.Device is null ? "Warn.CableNotVirtualNoCable" : "Warn.CableNotVirtual", name));
    }

    private static void Replace(ObservableCollection<AudioDeviceInfo> target, IEnumerable<AudioDeviceInfo> items)
    {
        target.Clear();
        foreach (var d in items) target.Add(d);
    }

    /// <summary>Recopie les paramètres enregistrés dans l'interface, sans rien réenregistrer ni relancer.</summary>
    private void LoadFromSettings()
    {
        var s = _settings.Current;
        _loading = true;
        try
        {
            SelectedMicId = DeviceChoice.Mic(s, _devices)?.Id;
            SelectedCableId = DeviceChoice.Cable(s, _devices)?.Id;
            SelectedHeadsetId = DeviceChoice.Headset(s, _devices, _headsetDefaults)?.Id;
            SourceLanguage = s.SourceLanguage;
            OutboundTarget = s.OutboundTarget;
            InboundTarget = s.InboundTarget;
            InboundEnabled = s.InboundEnabled;
            TextEnabled = s.TextEnabled;
            DubEnabled = s.DubEnabled;
            DubVolume = s.DubVolume;
            OriginalVoicesVolume = s.OriginalVoicesVolume;
        }
        finally
        {
            _loading = false;
        }
    }

    // ---- Modifications par l'utilisateur ------------------------------------------------------

    partial void OnSelectedMicIdChanged(string? value) =>
        ChangeDevice(value, Mics, s => s.MicDeviceId, (s, d) => s with { MicDeviceId = d.Id, MicDeviceName = d.Name });

    partial void OnSelectedCableIdChanged(string? value) =>
        ChangeDevice(value, Outputs, s => s.CableDeviceId, (s, d) => s with { CableDeviceId = d.Id, CableDeviceName = d.Name });

    partial void OnSelectedHeadsetIdChanged(string? value) =>
        ChangeDevice(value, Headsets, s => s.HeadsetDeviceId, (s, d) => s with { HeadsetDeviceId = d.Id, HeadsetDeviceName = d.Name });

    private void ChangeDevice(
        string? id, IEnumerable<AudioDeviceInfo> pool, Func<AppSettings, string?> current, Func<AppSettings, AudioDeviceInfo, AppSettings> apply)
    {
        if (_loading || id is null || id == current(_settings.Current)) return;
        if (pool.FirstOrDefault(d => d.Id == id) is not { } device) return;
        Log.Info("Périphérique choisi : {Device}", device.Name);
        ApplyAndRestart(s => apply(s, device));
    }

    partial void OnOutboundTargetChanged(string value)
    {
        if (!_loading && !string.IsNullOrEmpty(value) && value != _settings.Current.OutboundTarget)
            ApplyAndRestart(s => s with { OutboundTarget = value });
    }

    partial void OnInboundTargetChanged(string value)
    {
        Translation.RefreshInboundPair();
        if (!_loading && !string.IsNullOrEmpty(value) && value != _settings.Current.InboundTarget)
            ApplyAndRestart(s => s with { InboundTarget = value });
    }

    partial void OnInboundEnabledChanged(bool value)
    {
        if (!_loading) ApplyAndRestart(s => s with { InboundEnabled = value });
    }

    partial void OnDubEnabledChanged(bool value)
    {
        if (!_loading) ApplyAndRestart(s => s with { DubEnabled = value });
    }

    partial void OnTextEnabledChanged(bool value)
    {
        if (!_loading) Save(s => s with { TextEnabled = value });
    }

    partial void OnDubVolumeChanged(double value)
    {
        if (_engine is { } engine) engine.DubVolume = (float)value;
        if (_loading) return;
        _volumeSaveTimer.Stop();
        _volumeSaveTimer.Start();
    }

    partial void OnOriginalVoicesVolumeChanged(double value)
    {
        _originalVolumeTimer.Stop();
        _originalVolumeTimer.Start();
        if (_loading) return;
        _volumeSaveTimer.Stop();
        _volumeSaveTimer.Start();
    }

    private void SaveVolumes() =>
        Save(x => x with { DubVolume = (float)DubVolume, OriginalVoicesVolume = (float)OriginalVoicesVolume });

    private void ApplyAndRestart(Func<AppSettings, AppSettings> change)
    {
        Save(change);
        RestartEngineAsync().Forget(ex => Log.Error(ex, "Redémarrage du moteur en échec"));
    }

    private void Save(Func<AppSettings, AppSettings> change)
    {
        if (!_settings.Update(change)) AddWarning(new LocalizedText(SaveFailedKey));
    }
}
