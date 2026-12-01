using CommunityToolkit.Mvvm.ComponentModel;
using Polyglotte.App.Localization;
using Polyglotte.Core.Lanes;
using Polyglotte.Core.Transcripts;

namespace Polyglotte.App.ViewModels;

/// <summary>Une ligne de la fenêtre de traduction (texte rogné pour l'affichage).</summary>
public sealed partial class TranscriptItemViewModel(TranscriptLine line) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Translated), nameof(Original), nameof(OriginalText), nameof(Language), nameof(HasLanguage))]
    private TranscriptLine _line = line;

    /// <summary>Phrase en cours (pas encore terminée) : affichée atténuée, avec un curseur.</summary>
    [ObservableProperty]
    private bool _isLive;

    public string Time => Line.Time.ToLocalTime().ToString("HH:mm:ss");

    /// <summary>Heure affichée dans la fenêtre (« 21:42 »).</summary>
    public string ShortTime => Line.Time.ToLocalTime().ToString("HH:mm");

    /// <summary>Langue détectée de l'original (« DE »), ou null.</summary>
    public string? Language => Line.Language is { Length: > 0 } lang ? lang.ToUpperInvariant() : null;

    public bool HasLanguage => Language is not null;

    /// <summary>Texte d'origine seul (le badge de langue est affiché à part).</summary>
    public string OriginalText => Line.Original.Trim();

    public bool IsOutbound => Line.Lane == LaneId.Outbound;

    public string Who => Loc.Get(IsOutbound ? "Translation.Me" : "Translation.Them");

    /// <summary>La langue de l'interface a changé.</summary>
    public void RefreshTexts() => OnPropertyChanged(nameof(Who));

    public string Translated => Line.Translated.Trim() is { Length: > 0 } t ? t : "…";

    /// <summary>Texte d'origine précédé de la langue détectée, par ex. « DE · Hallo zusammen ».</summary>
    public string Original
    {
        get
        {
            var text = Line.Original.Trim();
            return Line.Language is { Length: > 0 } lang ? $"{lang.ToUpperInvariant()} · {text}" : text;
        }
    }
}
