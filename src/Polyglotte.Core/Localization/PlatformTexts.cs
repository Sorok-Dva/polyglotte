using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Localization;

/// <summary>
/// Textes propres à un système : la clé de base porte le texte Windows ; « Clé.Mac » le remplace sur macOS (et
/// « Clé.Windows », s'il existe, sur Windows). Le XAML garde ainsi <c>{DynamicResource Clé}</c> sur tous les systèmes.
/// </summary>
public static class PlatformTexts
{
    private static readonly string[] Suffixes = Enum.GetValues<PlatformKind>().Select(Suffix).ToArray();

    /// <summary>« .Windows », « .Mac ».</summary>
    public static string Suffix(PlatformKind kind) => "." + kind;

    /// <summary>Vrai pour une variante propre à un système (« Wizard.Cable.Intro.Mac »).</summary>
    public static bool IsPlatformVariant(string key) =>
        Suffixes.Any(s => key.Length > s.Length && key.EndsWith(s, StringComparison.Ordinal));

    /// <summary>Paires (clé de base, variante) à appliquer sur ce système ; les variantes sans clé de base sont ignorées.</summary>
    public static IReadOnlyList<(string Key, string Variant)> Overrides(IEnumerable<string> keys, PlatformKind kind)
    {
        var all = keys.ToHashSet(StringComparer.Ordinal);
        var suffix = Suffix(kind);
        return all.Where(k => k.Length > suffix.Length && k.EndsWith(suffix, StringComparison.Ordinal))
            .Select(k => (Key: k[..^suffix.Length], Variant: k))
            .Where(p => all.Contains(p.Key))
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Remplace sur place chaque clé de base par sa variante pour ce système.</summary>
    public static void Apply(IDictionary<string, string> table, PlatformKind kind)
    {
        foreach (var (key, variant) in Overrides(table.Keys, kind)) table[key] = table[variant];
    }
}
