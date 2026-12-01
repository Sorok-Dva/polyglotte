using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.App.Pipelines;
using Polyglotte.Core.Config;
using Polyglotte.Core.Input;
using Polyglotte.Core.Platform;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Fenêtre de paramètres : copie de travail des paramètres, appliquée d'un bloc par « Appliquer » / « OK »
/// (<see cref="MainViewModel.ApplySettings"/> décide s'il faut recréer le moteur). « Annuler » ne change rien.
/// Thread de l'interface ; <see cref="Dispose"/> à la fermeture.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    public const double MinGateDbfs = -70;
    public const double MaxGateDbfs = -20;
    private static readonly int[] StandardIdleMinutes = [1, 2, 3, 5, 10, 15, 30];

    private readonly MainViewModel _main;
    private string? _loadedMicId;
    private string? _loadedHeadsetId;
    private string? _loadedCableId;
    // Dernier nom connu de chaque périphérique (affiché « (absent) » s'il disparaît avant « Appliquer »).
    private readonly Dictionary<string, string> _names = new();

    [ObservableProperty] private string _uiLanguage = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TranslatesIntoOwnLanguage))] private string _sourceLanguage = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TranslatesIntoOwnLanguage))] private string _outboundTarget = "";
    [ObservableProperty] private string _inboundTarget = "";
    [ObservableProperty] private string? _micId;
    [ObservableProperty] private string? _headsetId;
    [ObservableProperty] private string? _cableId;
    [ObservableProperty] private bool _outboundEnabled;
    [ObservableProperty] private bool _inboundEnabled;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(OutboundGateText), nameof(OutboundGatePosition))] private double _outboundGateDbfs;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(InboundGateText), nameof(InboundGatePosition))] private double _inboundGateDbfs;
    [ObservableProperty] private int _idleTimeoutMinutes;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HotkeyError))] [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(OkCommand))]
    private string _hotkeyMute = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HotkeyError))] [NotifyCanExecuteChangedFor(nameof(ApplyCommand), nameof(OkCommand))]
    private string _hotkeyDirect = "";
    [ObservableProperty] private string _glossary = "";
    [ObservableProperty] private bool _dubEnabled;
    [ObservableProperty] private double _dubVolume;
    [ObservableProperty] private bool _freeTier;
    [ObservableProperty] private string? _message;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        main.PropertyChanged += OnMainChanged;
        main.DevicesRefreshed += RefreshDeviceLists;
        Loc.LanguageChanged += OnLanguageChanged;
        Load();
    }

    public IReadOnlyList<UiLanguageOption> UiLanguages { get; } =
        Core.Localization.UiLanguages.All.Select(c => new UiLanguageOption(c, Core.Localization.UiLanguages.NativeName(c))).ToList();

    public IReadOnlyList<LanguageOption> Languages => _main.Languages;
    // Listes propres à la fenêtre (pas celles de la fenêtre principale) : un branchement à chaud ne fait jamais perdre
    // un choix non encore appliqué ; s'il a disparu, il reste proposé, marqué « (absent) ».
    public ObservableCollection<DeviceItem> MicOptions { get; } = new();
    public ObservableCollection<DeviceItem> HeadsetOptions { get; } = new();
    public ObservableCollection<DeviceItem> OutputOptions { get; } = new();

    public IReadOnlyList<int> IdleChoices { get; private set; } = StandardIdleMinutes;

    /// <summary>Ma voix serait « traduite » dans ma propre langue : avertissement.</summary>
    public bool TranslatesIntoOwnLanguage => LanguagePairs.TranslatesIntoOwnLanguage(SourceLanguage, OutboundTarget);

    public string OutboundGateText => Loc.Format("Settings.GateValue", OutboundGateDbfs);
    public string InboundGateText => Loc.Format("Settings.GateValue", InboundGateDbfs);

    /// <summary>Repère du seuil réglé sur le vumètre (0..1), suivi en direct pendant le réglage.</summary>
    public double OutboundGatePosition => MainViewModel.Meter(OutboundGateDbfs);
    public double InboundGatePosition => MainViewModel.Meter(InboundGateDbfs);

    public double MicMeter => MainViewModel.Meter(_main.MicDbfs);
    public double DiscordMeter => MainViewModel.Meter(_main.DiscordDbfs);
    public string MicLevelText => LevelText(_main.MicDbfs);
    public string DiscordLevelText => LevelText(_main.DiscordDbfs);

    /// <summary>Geste valide, et réalisable sur ce système (macOS n'a pas de code de touche pour F21–F24).</summary>
    private static bool IsValidHere(string text, out HotkeyGesture gesture) =>
        HotkeyGesture.TryParse(text, out gesture) && (!OperatingSystem.IsMacOS() || MacHotkeys.KeyCode(gesture.Key) is not null);

    /// <summary>Problème des raccourcis saisis, ou null s'ils sont valides.</summary>
    public string? HotkeyError
    {
        get
        {
            if (!IsValidHere(HotkeyMute, out var mute)) return Loc.Format("Settings.Hotkey.Invalid", HotkeyMute);
            if (!IsValidHere(HotkeyDirect, out var direct)) return Loc.Format("Settings.Hotkey.Invalid", HotkeyDirect);
            return mute == direct ? Loc.Get("Settings.Hotkey.Same") : null;
        }
    }

    /// <summary>La fenêtre doit ouvrir la saisie d'une nouvelle clé API.</summary>
    public event Action? ChangeKeyRequested;

    /// <summary>La fenêtre doit se fermer (OK, ou relance de l'assistant ; « Annuler » ferme directement).</summary>
    public event Action? CloseRequested;

    /// <summary>Vrai si l'utilisateur a demandé à relancer l'assistant (traité par la fenêtre principale).</summary>
    public bool WizardRequested { get; private set; }

    private static string LevelText(double dbfs) =>
        double.IsNegativeInfinity(dbfs) || double.IsNaN(dbfs) ? Loc.Get("Settings.LevelSilent") : Loc.Format("Settings.LevelNow", dbfs);

    /// <summary>Recopie les paramètres enregistrés dans la copie de travail.</summary>
    private void Load()
    {
        var s = _main.Settings.Current;
        UiLanguage = s.UiLanguage;
        _loadingLanguages = true;
        SourceLanguage = s.SourceLanguage;
        _loadingLanguages = false;
        OutboundTarget = s.OutboundTarget;
        InboundTarget = s.InboundTarget;
        Remember(s.MicDeviceId, s.MicDeviceName);
        Remember(s.HeadsetDeviceId, s.HeadsetDeviceName);
        Remember(s.CableDeviceId, s.CableDeviceName);
        // Périphérique retenu par la fenêtre principale ; à défaut (absent), celui enregistré.
        _loadedMicId = _main.SelectedMicId ?? s.MicDeviceId;
        _loadedHeadsetId = _main.SelectedHeadsetId ?? s.HeadsetDeviceId;
        _loadedCableId = _main.SelectedCableId ?? s.CableDeviceId;
        MicId = _loadedMicId;
        HeadsetId = _loadedHeadsetId;
        CableId = _loadedCableId;
        RefreshDeviceLists();
        OutboundEnabled = s.OutboundEnabled;
        InboundEnabled = s.InboundEnabled;
        OutboundGateDbfs = Math.Clamp(Math.Round(s.OutboundGate.ThresholdDbfs), MinGateDbfs, MaxGateDbfs);
        InboundGateDbfs = Math.Clamp(Math.Round(s.InboundGate.ThresholdDbfs), MinGateDbfs, MaxGateDbfs);
        // Une valeur hors liste (settings.json édité à la main) y est ajoutée pour rester sélectionnée.
        IdleChoices = StandardIdleMinutes.Append(Math.Max(1, s.IdleTimeoutMinutes)).Distinct().Order().ToList();
        OnPropertyChanged(nameof(IdleChoices));
        IdleTimeoutMinutes = Math.Max(1, s.IdleTimeoutMinutes);
        HotkeyMute = s.HotkeyMute;
        HotkeyDirect = s.HotkeyDirect;
        Glossary = s.Glossary;
        DubEnabled = s.DubEnabled;
        DubVolume = s.DubVolume;
        FreeTier = s.FreeTier;
    }

    private bool _loadingLanguages;

    // Comme LanguagePairs.WithSourceLanguage, sur la copie de travail : la cible des autres suit ma langue si elle la valait.
    partial void OnSourceLanguageChanged(string? oldValue, string newValue)
    {
        if (!_loadingLanguages && string.Equals(InboundTarget, oldValue, StringComparison.OrdinalIgnoreCase)) InboundTarget = newValue;
    }

    private bool CanApply() => HotkeyError is null;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        var mic = Changed(MicId, _loadedMicId);
        var headset = Changed(HeadsetId, _loadedHeadsetId);
        var cable = Changed(CableId, _loadedCableId);
        var gateOut = OutboundGateDbfs;
        var gateIn = InboundGateDbfs;
        _main.ApplySettings(s => s with
        {
            UiLanguage = UiLanguage,
            SourceLanguage = SourceLanguage,
            OutboundTarget = OutboundTarget,
            InboundTarget = InboundTarget,
            MicDeviceId = mic is { } newMic ? newMic.Id : s.MicDeviceId,
            MicDeviceName = mic is { } namedMic ? namedMic.Name : s.MicDeviceName,
            HeadsetDeviceId = headset is { } newHeadset ? newHeadset.Id : s.HeadsetDeviceId,
            HeadsetDeviceName = headset is { } namedHeadset ? namedHeadset.Name : s.HeadsetDeviceName,
            CableDeviceId = cable is { } newCable ? newCable.Id : s.CableDeviceId,
            CableDeviceName = cable is { } namedCable ? namedCable.Name : s.CableDeviceName,
            OutboundEnabled = OutboundEnabled,
            InboundEnabled = InboundEnabled,
            // Seul le seuil change : pré-roll et queue gardent leur valeur (réglables à la main dans settings.json).
            OutboundGate = s.OutboundGate.ThresholdDbfs == gateOut ? s.OutboundGate : s.OutboundGate with { ThresholdDbfs = gateOut },
            InboundGate = s.InboundGate.ThresholdDbfs == gateIn ? s.InboundGate : s.InboundGate with { ThresholdDbfs = gateIn },
            IdleTimeoutMinutes = IdleTimeoutMinutes,
            HotkeyMute = HotkeyMute,
            HotkeyDirect = HotkeyDirect,
            Glossary = Glossary,
            DubEnabled = DubEnabled,
            DubVolume = (float)DubVolume,
            FreeTier = FreeTier,
        });
        Load();
        Message = _main.Settings.LastSaveFailed ? Loc.Get("Warn.SettingsNotSaved") : Loc.Get("Settings.Applied");
    }

    // Choix modifié (identifiant + dernier nom connu), ou null s'il n'a pas changé.
    private (string Id, string? Name)? Changed(string? id, string? loaded) =>
        id is null || id == loaded ? null : (id, _names.GetValueOrDefault(id));

    private void Remember(string? id, string? name)
    {
        if (id is not null && name is not null) _names[id] = name;
    }

    /// <summary>Reconstruit les listes depuis les périphériques présents en gardant les choix en attente.</summary>
    private void RefreshDeviceLists()
    {
        foreach (var d in _main.Devices) Remember(d.Id, d.Name);
        // Vider une liste remet la sélection liée à null : on la rétablit ensuite.
        var (mic, headset, cable) = (MicId, HeadsetId, CableId);
        Rebuild(MicOptions, _main.Devices.Where(d => d.IsCapture && DeviceChoice.IsAllowedForMic(d)), mic);
        Rebuild(HeadsetOptions, _main.Devices.Where(d => !d.IsCapture && DeviceChoice.IsAllowedForHeadset(d)), headset);
        Rebuild(OutputOptions, _main.Devices.Where(DeviceResolver.IsCableOutput), cable);
        (MicId, HeadsetId, CableId) = (mic, headset, cable);
    }

    private void Rebuild(ObservableCollection<DeviceItem> target, IEnumerable<AudioDeviceInfo> available, string? pending)
    {
        target.Clear();
        var name = pending is null ? null : _names.GetValueOrDefault(pending);
        foreach (var option in DeviceOptions.WithPending(available, pending, name)) target.Add(new DeviceItem(option));
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Ok()
    {
        Apply();
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void ChangeKey() => ChangeKeyRequested?.Invoke();

    /// <summary>Nouvelle clé saisie et enregistrée par la fenêtre.</summary>
    public void OnKeyChanged(bool saved)
    {
        Message = Loc.Get(saved ? "Settings.KeyChanged" : "Warn.SettingsNotSaved");
    }

    [RelayCommand]
    private void RerunWizard()
    {
        WizardRequested = true;
        CloseRequested?.Invoke();
    }

    private void OnMainChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.MicDbfs))
        {
            OnPropertyChanged(nameof(MicMeter));
            OnPropertyChanged(nameof(MicLevelText));
        }
        else if (e.PropertyName == nameof(MainViewModel.DiscordDbfs))
        {
            OnPropertyChanged(nameof(DiscordMeter));
            OnPropertyChanged(nameof(DiscordLevelText));
        }
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(OutboundGateText));
        OnPropertyChanged(nameof(InboundGateText));
        OnPropertyChanged(nameof(HotkeyError));
        OnPropertyChanged(nameof(MicLevelText));
        OnPropertyChanged(nameof(DiscordLevelText));
        RefreshDeviceLists();
        Message = null;
    }

    public void Dispose()
    {
        _main.PropertyChanged -= OnMainChanged;
        _main.DevicesRefreshed -= RefreshDeviceLists;
        Loc.LanguageChanged -= OnLanguageChanged;
    }
}
