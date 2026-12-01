using Polyglotte.Core.Localization;

namespace Polyglotte.Core.Config;

/// <summary>Langue cible de traduction, avec son nom en français et en anglais (langue de l'interface).</summary>
public sealed record LanguageInfo(string Code, string NameFr, string NameEn)
{
    public string Name(string uiLanguage) => UiLanguages.Normalize(uiLanguage) == UiLanguages.English ? NameEn : NameFr;
}

public static class Languages
{
    public static IReadOnlyList<LanguageInfo> All { get; } =
    [
        new("en", "Anglais", "English"), new("fr", "Français", "French"), new("de", "Allemand", "German"),
        new("pl", "Polonais", "Polish"), new("es", "Espagnol", "Spanish"), new("it", "Italien", "Italian"),
        new("pt-BR", "Portugais (Brésil)", "Portuguese (Brazil)"), new("ru", "Russe", "Russian"),
        new("uk", "Ukrainien", "Ukrainian"), new("nl", "Néerlandais", "Dutch"), new("cs", "Tchèque", "Czech"),
        new("sv", "Suédois", "Swedish"), new("tr", "Turc", "Turkish"),
    ];
}
