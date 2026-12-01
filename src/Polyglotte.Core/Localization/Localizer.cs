using System.Globalization;

namespace Polyglotte.Core.Localization;

/// <summary>
/// Textes de l'interface par langue. Recherche : langue courante, puis français, puis la clé elle-même (visible,
/// donc repérable). Les formats utilisent la culture de la langue (nombres, monnaie). Lectures thread-safe.
/// </summary>
public sealed class Localizer
{
    private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _tables;
    private volatile string _language = UiLanguages.French;

    /// <param name="tables">Textes par code de langue (« fr », « en »).</param>
    public Localizer(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        _tables = tables;
    }

    public string Language => _language;

    public CultureInfo Culture => CultureFor(_language);

    /// <summary>Levé (sur le thread appelant) après un changement effectif de langue.</summary>
    public event Action? LanguageChanged;

    /// <summary>Change la langue (normalisée) ; vrai si elle a changé.</summary>
    public bool SetLanguage(string? code)
    {
        var language = UiLanguages.Normalize(code);
        if (language == _language) return false;
        _language = language;
        LanguageChanged?.Invoke();
        return true;
    }

    public string Get(string key)
    {
        if (_tables.TryGetValue(_language, out var table) && table.TryGetValue(key, out var text)) return text;
        if (_tables.TryGetValue(UiLanguages.French, out var fr) && fr.TryGetValue(key, out var frText)) return frText;
        return key;
    }

    /// <summary>Texte formaté dans la culture de la langue ; un modèle invalide est rendu tel quel (jamais d'exception).</summary>
    public string Format(string key, params object?[] args)
    {
        var template = Get(key);
        try { return string.Format(Culture, template, args); }
        catch (FormatException) { return template; }
    }

    public static CultureInfo CultureFor(string language) =>
        CultureInfo.GetCultureInfo(UiLanguages.Normalize(language) == UiLanguages.English ? "en-US" : "fr-FR");
}
