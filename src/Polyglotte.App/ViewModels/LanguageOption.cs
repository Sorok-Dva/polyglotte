using CommunityToolkit.Mvvm.ComponentModel;
using Polyglotte.App.Localization;
using Polyglotte.Core.Config;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Langue cible proposée dans une liste. Le nom suit la langue de l'interface ; l'instance reste la même (une liste
/// remplacée ferait perdre la sélection, voire repousserait null vers la cible).
/// </summary>
public sealed partial class LanguageOption(LanguageInfo info) : ObservableObject
{
    public string Code => info.Code;

    public string Name => info.Name(Loc.Language);

    /// <summary>Badge de paire : « → EN ».</summary>
    public string Pair => "→ " + info.Code.ToUpperInvariant();

    public void Refresh() => OnPropertyChanged(nameof(Name));

    /// <summary>Toutes les langues cibles, dans l'ordre de <see cref="Languages.All"/>.</summary>
    public static IReadOnlyList<LanguageOption> CreateAll() => Languages.All.Select(l => new LanguageOption(l)).ToList();
}
