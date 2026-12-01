namespace Polyglotte.Core.Config;

/// <summary>Quels changements de paramètres imposent de recréer le moteur (voies, périphériques, coût).</summary>
public static class EngineSettings
{
    /// <summary>
    /// Vrai si un champ lu à la construction du moteur a changé. Les champs appliqués à chaud (langue de l'interface,
    /// « ma langue », fenêtre de traduction, volumes du doublage et des voix originales, texte, raccourcis) et la tenue
    /// des comptes (coût cumulé, assistant, baisse de Discord à restaurer) n'en font pas partie ; la clé API est
    /// transmise à part. Tout nouveau champ compte par défaut.
    /// </summary>
    public static bool RequiresRestart(AppSettings before, AppSettings after) =>
        EngineView(before) != EngineView(after);

    private static AppSettings EngineView(AppSettings s) => s with
    {
        UiLanguage = "",
        SourceLanguage = "",
        TranslationWindowTopmost = false,
        TranslationFontSize = 0,
        DubVolume = 0,
        OriginalVoicesVolume = 0,
        DiscordVolumeRestore = null,
        TextEnabled = false,
        HotkeyMute = "",
        HotkeyDirect = "",
        CumulativeCostUsd = 0,
        WizardCompleted = false,
        CreditsShown = false,
        EncryptedApiKey = null,
    };
}
