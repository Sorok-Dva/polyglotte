using Polyglotte.Core.Modes;
using Polyglotte.Core.Setup;

namespace Polyglotte.Core.Localization;

/// <summary>
/// Clés de texte composées à partir d'une valeur d'énumération. Centralisées ici pour que les tests vérifient chaque
/// valeur (voir aussi <see cref="Lanes.LaneStatusKeys"/>).
/// </summary>
public static class UiKeys
{
    /// <summary>« Mode.Translate », « Mode.Direct », « Mode.Mute ».</summary>
    public static string Mode(VoiceMode mode) => "Mode." + mode;

    /// <summary>« Wizard.ApiKey.Title », « Wizard.Cable.Title »…</summary>
    public static string WizardStepTitle(WizardStep step) => "Wizard." + step + ".Title";
}
