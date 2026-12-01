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

    /// <summary>
    /// Cibles inversées : ma voix part vers ma propre langue alors que celle des autres est une autre langue (réglage
    /// fait à l'envers). Corrigeable d'un clic (<see cref="FixSwappedTargets"/>).
    /// </summary>
    public static bool HasSwappedTargets(AppSettings s) =>
        TranslatesIntoOwnLanguage(s.SourceLanguage, s.OutboundTarget)
        && !string.Equals(s.InboundTarget, s.SourceLanguage, StringComparison.OrdinalIgnoreCase);

    /// <summary>Remet les cibles à l'endroit : ma voix vers l'ancienne cible des autres (sinon l'anglais), les autres vers ma langue.</summary>
    public static AppSettings FixSwappedTargets(AppSettings s)
    {
        var outbound = string.Equals(s.InboundTarget, s.SourceLanguage, StringComparison.OrdinalIgnoreCase) ? "en" : s.InboundTarget;
        return s with { OutboundTarget = outbound, InboundTarget = s.SourceLanguage };
    }
}
