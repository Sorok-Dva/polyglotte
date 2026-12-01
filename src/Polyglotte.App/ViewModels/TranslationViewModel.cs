using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.App.Services;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Transcripts;
using Polyglotte.Core.Ui;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Fenêtre de traduction : lignes en mémoire uniquement (500 au plus), jamais écrites sur disque. Mode compact :
/// superposition sans bordure qui ne montre que les <see cref="RecentCount"/> dernières lignes.
/// À utiliser sur le thread de l'interface.
/// </summary>
public sealed partial class TranslationViewModel : ObservableObject
{
    public const int Capacity = 500;
    public const int RecentCount = 3;

    private readonly SettingsService _settings;
    private readonly TranscriptLog _log = new(Capacity);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveTopmost))]
    private bool _topmost;

    /// <summary>Mode compact (non enregistré : la fenêtre rouvre toujours en mode normal).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EffectiveTopmost))]
    private bool _isCompact;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmallFontSize))]
    private int _fontSize;

    [ObservableProperty]
    private string? _message;

    public TranslationViewModel(SettingsService settings)
    {
        _settings = settings;
        _topmost = settings.Current.TranslationWindowTopmost;
        _fontSize = Math.Clamp(settings.Current.TranslationFontSize, 10, 48);
        // Une taille enregistrée hors de la liste (settings.json édité à la main) y est ajoutée pour rester sélectionnée.
        FontSizes = StandardFontSizes.Append(_fontSize).Distinct().Order().ToList();
    }

    public ObservableCollection<TranscriptItemViewModel> Items { get; } = new();

    /// <summary>Dernières lignes (mode compact).</summary>
    public ObservableCollection<TranscriptItemViewModel> Recent { get; } = new();

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Langue cible des autres, en badge (« → FR »).</summary>
    public string InboundPair => "→ " + _settings.Current.InboundTarget.ToUpperInvariant();

    /// <summary>La langue cible des autres a changé.</summary>
    public void RefreshInboundPair() => OnPropertyChanged(nameof(InboundPair));

    /// <summary>Toujours au premier plan : choix de l'utilisateur, et toujours en mode compact (posé sur le jeu).</summary>
    public bool EffectiveTopmost => Topmost || IsCompact;

    /// <summary>Écrit dans le presse-papiers (fourni par la fenêtre ouverte) ; null tant qu'aucune fenêtre ne l'a fourni.</summary>
    public Func<string, Task>? ClipboardWriter { get; set; }

    private static readonly int[] StandardFontSizes = [12, 14, 16, 18, 20, 24, 28, 32, 40];

    public IReadOnlyList<int> FontSizes { get; }

    public double SmallFontSize => Math.Max(10, Math.Round(FontSize * 0.65));

    /// <summary>Texte de la dernière phrase sortante (traduction, sinon original), ou null.</summary>
    public string? LastOutboundText
    {
        get
        {
            if (_log.LastLine(LaneId.Outbound) is not { } line) return null;
            var text = line.Translated.Trim();
            return text.Length > 0 ? text : line.Original.Trim();
        }
    }

    public void Apply(TranscriptLine line, bool closed)
    {
        var change = closed ? _log.Close(line) : _log.Update(line);
        switch (change.Kind)
        {
            case TranscriptChangeKind.Added:
                Items.Add(new TranscriptItemViewModel(line) { IsLive = !closed });
                for (var i = 0; i < change.RemovedFromStart && Items.Count > 0; i++) Items.RemoveAt(0);
                SyncRecent();
                break;
            case TranscriptChangeKind.Updated:
                Items[change.Index].Line = line;
                Items[change.Index].IsLive = !closed;
                break;
        }
        if (line.Lane == LaneId.Outbound && change.Kind != TranscriptChangeKind.Ignored)
            OnPropertyChanged(nameof(LastOutboundText));
    }

    private void SyncRecent()
    {
        var wanted = Items.Skip(Math.Max(0, Items.Count - RecentCount)).ToList();
        if (wanted.SequenceEqual(Recent)) return;
        Recent.Clear();
        foreach (var item in wanted) Recent.Add(item);
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task CopyAsync()
    {
        var text = new StringBuilder();
        foreach (var item in Items)
            text.AppendLine($"[{item.Time}] {item.Who} : {item.Translated}").AppendLine($"    {item.Original}");
        try
        {
            if (ClipboardWriter is not { } write) throw new InvalidOperationException("Presse-papiers indisponible.");
            await write(text.ToString());
            Message = Loc.Format("Translation.Copied", Items.Count);
        }
        catch (Exception e)
        {
            Message = Loc.Get("Translation.CopyFailed");
            Log.Warn("Copie dans le presse-papiers impossible : {Message}", e.Message);
        }
    }

    /// <summary>La langue de l'interface a changé : libellés des lignes retraduits, message effacé.</summary>
    public void OnLanguageChanged()
    {
        foreach (var item in Items) item.RefreshTexts();
        Message = null;
    }

    [RelayCommand]
    private void Clear()
    {
        _log.Clear();
        Items.Clear();
        SyncRecent();
        Message = null;
        OnPropertyChanged(nameof(LastOutboundText));
    }

    [RelayCommand]
    private void SmallerFont() => FontSize = FontSizeSteps.Step(FontSizes, FontSize, -1);

    [RelayCommand]
    private void LargerFont() => FontSize = FontSizeSteps.Step(FontSizes, FontSize, +1);

    [RelayCommand]
    private void ToggleCompact() => IsCompact = !IsCompact;

    partial void OnTopmostChanged(bool value) => _settings.Update(s => s with { TranslationWindowTopmost = value });

    partial void OnFontSizeChanged(int value) => _settings.Update(s => s with { TranslationFontSize = value });
}
