namespace Polyglotte.Core.Localization;

/// <summary>Langues de l'interface. Toute valeur inconnue (ou absente) revient au français.</summary>
public static class UiLanguages
{
    public const string French = "fr";
    public const string English = "en";

    public static IReadOnlyList<string> All { get; } = [French, English];

    /// <summary>Nom de la langue dans cette langue (« Français », « English ») : identique quelle que soit l'interface.</summary>
    public static string NativeName(string code) => Normalize(code) == English ? "English" : "Français";

    public static string Normalize(string? code)
    {
        var c = code?.Trim().ToLowerInvariant();
        return c == English ? English : French;
    }
}
