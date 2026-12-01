using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.Core.Config;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Localization;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Ui;

namespace Polyglotte.App.ViewModels;

// État d'affichage de la fenêtre principale (contrôle de mode, bannière de repli, pastilles, pied de page). Calculé
// à chaque rafraîchissement, sans rien changer au moteur.
public sealed partial class MainViewModel
{
    [ObservableProperty] private bool _translateOn;
    [ObservableProperty] private bool _directOn;
    [ObservableProperty] private bool _muteOn;
    [ObservableProperty] private string _translateHint = "";
    [ObservableProperty] private string _directHint = "";
    [ObservableProperty] private string _muteHint = "";

    [ObservableProperty] private bool _isFallback;
    [ObservableProperty] private string _fallbackText = "";

    [ObservableProperty] private string _keyChipText = "";
    [ObservableProperty] private StatusTone _keyChipTone = StatusTone.Ok;
    [ObservableProperty] private StatusTone _outboundTone = StatusTone.Idle;
    [ObservableProperty] private StatusTone _inboundTone = StatusTone.Idle;
    [ObservableProperty] private string _inboundStatusText = "";

    [ObservableProperty] private string _sessionCostText = "";
    [ObservableProperty] private string _totalCostText = "";
    [ObservableProperty] private string _latencyText = "";

    /// <summary>Position du seuil de la porte de bruit sur les vumètres (0..1).</summary>
    [ObservableProperty] private double _micGate = -1;
    [ObservableProperty] private double _discordGate = -1;

    /// <summary>Badge de paire de la voie sortante : « FR → EN » (ma langue → cible).</summary>
    public string OutboundPair => LanguagePairs.OutboundBadge(SourceLanguage, OutboundTarget);

    /// <summary>Badge de paire de la voie entrante : « → FR ».</summary>
    public string InboundPair => "→ " + InboundTarget.ToUpperInvariant();

    public bool IsFrench => Loc.Language == UiLanguages.French;
    public bool IsEnglish => Loc.Language == UiLanguages.English;

    /// <summary>Clic sur un segment du contrôle de mode.</summary>
    [RelayCommand]
    private void SelectMode(VoiceMode mode) => SetMode(mode);

    /// <summary>Sélecteur FR | EN de l'en-tête : la langue de l'interface change à chaud et est enregistrée.</summary>
    [RelayCommand]
    private void SetUiLanguage(string code)
    {
        if (UiLanguages.Normalize(code) != Loc.Language) ApplySettings(s => s with { UiLanguage = UiLanguages.Normalize(code) });
    }

    private void UpdateDisplay(Engine? engine, VoiceMode requested, VoiceMode effective, string? fallbackReason)
    {
        var segments = ModeSegments.Describe(requested, effective);
        TranslateOn = segments[VoiceMode.Translate].On;
        DirectOn = segments[VoiceMode.Direct].On;
        MuteOn = segments[VoiceMode.Mute].On;
        TranslateHint = Hint(segments[VoiceMode.Translate].Hint, OutboundPair);
        DirectHint = Hint(segments[VoiceMode.Direct].Hint, HotkeyDirect);
        MuteHint = Hint(segments[VoiceMode.Mute].Hint, HotkeyMute);

        IsFallback = engine is not null && ModeSegments.IsFallback(requested, effective);
        FallbackText = Loc.Get(fallbackReason switch
        {
            LaneStatusKeys.KeyRefused => "Main.Fallback.KeyRefused",
            LaneStatusKeys.InternalError => "Main.Fallback.InternalError",
            _ => "Main.Fallback.Unreachable",
        });

        if (engine?.KeyRefused == true) (KeyChipText, KeyChipTone) = (Loc.Get("Main.Key.Refused"), StatusTone.Error);
        else if (IsFallback) (KeyChipText, KeyChipTone) = (Loc.Get(fallbackReason ?? LaneStatusKeys.Unreachable), StatusTone.Busy);
        else (KeyChipText, KeyChipTone) = (Loc.Get("Main.Key.Ok"), StatusTone.Ok);

        if (engine is null)
        {
            OutboundTone = InboundTone = StatusTone.Idle;
            InboundStatusText = InboundStateText;
            LatencyText = Loc.Get("Main.NoValue");
        }
        else
        {
            OutboundTone = StatusTones.ForLane(engine.OutboundState);
            var inbound = StatusTones.Inbound(engine.InboundEnabled, engine.InboundState, engine.DiscordAttached, engine.InboundFailureKind);
            InboundTone = inbound.Tone;
            InboundStatusText = Loc.Get(inbound.Key);
            LatencyText = engine.OutboundLatency is { } latency ? Loc.Format("Main.Seconds", latency.TotalSeconds) : Loc.Get("Main.NoValue");
        }

        var settings = _settings.Current;
        MicGate = Meter(settings.OutboundGate.ThresholdDbfs);
        DiscordGate = Meter(settings.InboundGate.ThresholdDbfs);
    }

    private static string Hint(SegmentHint hint, string normal) => hint switch
    {
        SegmentHint.Requested => Loc.Get("Mode.Hint.Requested"),
        SegmentHint.Active => Loc.Get("Mode.Hint.Active"),
        SegmentHint.Silenced => Loc.Get("Mode.Hint.Silenced"),
        _ => normal,
    };
}
