using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Polyglotte.Core.Localization;
using Polyglotte.Core.Platform;

namespace Polyglotte.App.Localization;

/// <summary>
/// Textes de l'interface. Les dictionnaires <c>Localization/Strings.{fr,en}.axaml</c> servent à la fois au XAML
/// (<c>{DynamicResource Clé}</c>, dictionnaire courant fusionné dans les ressources de l'appli) et au code
/// (<see cref="Get"/>, <see cref="Format"/>). <see cref="SetLanguage"/> s'applique à chaud, sans redémarrage.
/// Les journaux restent en français et ne passent pas par ici. Textes propres au système : « Clé.Mac » remplace
/// « Clé » sur macOS (<see cref="PlatformTexts"/>), dans le code comme dans le XAML.
/// </summary>
public static class Loc
{
    private static readonly Dictionary<string, ResourceDictionary> Dictionaries = new();
    private static Localizer _localizer = new(new Dictionary<string, IReadOnlyDictionary<string, string>>());
    private static ResourceDictionary? _merged;

    /// <summary>Levé sur le thread de l'interface après un changement de langue.</summary>
    public static event Action? LanguageChanged;

    public static string Language => _localizer.Language;

    public static CultureInfo Culture => _localizer.Culture;

    /// <summary>Charge les deux dictionnaires et applique la langue. Thread de l'interface, une fois, au démarrage.</summary>
    public static void Init(string? language, PlatformKind platform)
    {
        var tables = new Dictionary<string, IReadOnlyDictionary<string, string>>();
        foreach (var code in UiLanguages.All)
        {
            var uri = new Uri($"avares://Polyglotte/Localization/Strings.{code}.axaml");
            var dictionary = (ResourceDictionary)AvaloniaXamlLoader.Load(uri);
            Dictionaries[code] = dictionary;
            var table = new Dictionary<string, string>();
            foreach (var key in dictionary.Keys.OfType<string>())
                if (dictionary.TryGetResource(key, null, out var value) && value is string text) table[key] = text;
            foreach (var (key, variant) in PlatformTexts.Overrides(table.Keys, platform))
            {
                table[key] = table[variant];
                dictionary[key] = table[variant];
            }
            tables[code] = table;
        }
        _localizer = new Localizer(tables);
        _localizer.SetLanguage(language);
        Apply();
    }

    /// <summary>Change la langue de toute l'interface (thread de l'interface).</summary>
    public static void SetLanguage(string? language)
    {
        if (!_localizer.SetLanguage(language)) return;
        Apply();
        LanguageChanged?.Invoke();
    }

    public static string Get(string key) => _localizer.Get(key);

    public static string Format(string key, params object?[] args) => _localizer.Format(key, args);

    private static void Apply()
    {
        if (Application.Current is not { } app || !Dictionaries.TryGetValue(Language, out var dictionary)) return;
        var merged = app.Resources.MergedDictionaries;
        if (_merged is not null) merged.Remove(_merged);
        merged.Add(dictionary);
        _merged = dictionary;
    }
}
