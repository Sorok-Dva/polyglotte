namespace Polyglotte.Core.Config;

/// <summary>Paires de langues affichées : ma langue (<see cref="AppSettings.SourceLanguage"/>) et les cibles.</summary>
public static class LanguagePairs
{
    /// <summary>Vrai si ma voix serait « traduite » dans ma propre langue (réglage presque toujours erroné).</summary>
    public static bool TranslatesIntoOwnLanguage(string source, string outboundTarget) =>
        string.Equals(source, outboundTarget, StringComparison.OrdinalIgnoreCase);

    /// <summary>Badge de la voie sortante : « FR → EN ».</summary>
    public static string OutboundBadge(string source, string outboundTarget) =>
        $"{source.ToUpperInvariant()} → {outboundTarget.ToUpperInvariant()}";

    /// <summary>
    /// Change ma langue. La cible des autres la suit si elle valait l'ancienne (réglage par défaut) ; une cible choisie
    /// à part est gardée.
    /// </summary>
    public static AppSettings WithSourceLanguage(AppSettings s, string source)
    {
        if (string.Equals(s.SourceLanguage, source, StringComparison.OrdinalIgnoreCase)) return s;
        var followed = string.Equals(s.InboundTarget, s.SourceLanguage, StringComparison.OrdinalIgnoreCase);
        return s with { SourceLanguage = source, InboundTarget = followed ? source : s.InboundTarget };
    }
}
