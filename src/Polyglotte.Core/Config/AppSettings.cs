using Polyglotte.Core.Audio;

namespace Polyglotte.Core.Config;

/// <summary>Paramètres persistés. Le casque (<c>Headset*</c>) reçoit les signaux sonores et le doublage.</summary>
public sealed record AppSettings
{
    /// <summary>Langue de l'interface (« fr » ou « en »).</summary>
    public string UiLanguage { get; init; } = Localization.UiLanguages.French;

    /// <summary>
    /// Langue que je parle (« Ma langue »). Affichage seulement : badge « FR → EN », avertissement si la cible de ma
    /// voix est ma propre langue ; la cible des autres la suit par défaut (<see cref="LanguagePairs.WithSourceLanguage"/>).
    /// L'API détecte la langue parlée d'elle-même.
    /// </summary>
    public string SourceLanguage { get; init; } = "fr";

    public string OutboundTarget { get; init; } = "en";
    public string InboundTarget { get; init; } = "fr";

    public string? MicDeviceId { get; init; }
    public string? MicDeviceName { get; init; }
    public string? CableDeviceId { get; init; }
    public string? CableDeviceName { get; init; }
    public string? HeadsetDeviceId { get; init; }
    public string? HeadsetDeviceName { get; init; }

    /// <summary>
    /// Partie d'un nom de périphérique (par ex. le modèle du casque) à présélectionner pour le micro et le casque quand
    /// aucun choix n'est enregistré. Vide par défaut : on prend alors le périphérique par défaut du système. Réglable
    /// seulement dans settings.json.
    /// </summary>
    public string? PreferredDeviceHint { get; init; }

    public bool OutboundEnabled { get; init; } = true;
    public bool InboundEnabled { get; init; } = true;
    public bool DubEnabled { get; init; }
    public float DubVolume { get; init; } = 0.8f;

    /// <summary>
    /// Volume des voix originales de Discord entendues dans le casque (0..1 ; 1 : inchangé), appliqué à chaud tant que
    /// la voie des autres est activée. Windows : Discord est baissé dans le mélangeur de volume (plancher de 5 % si la
    /// capture doit être compensée, voir <see cref="Audio.OriginalVoices"/>) ; macOS : Discord est coupé par le tap et
    /// rejoué par Polyglotte à ce volume.
    /// </summary>
    public float OriginalVoicesVolume { get; init; } = 1f;

    /// <summary>Baisse de Discord encore à restaurer (Windows, après un arrêt brutal), sinon null. Tenue par l'appli.</summary>
    public AppVolumeRestore? DiscordVolumeRestore { get; init; }
    public bool TextEnabled { get; init; } = true;

    public GateOptions OutboundGate { get; init; } = new();
    public GateOptions InboundGate { get; init; } = new(-50);

    public int IdleTimeoutMinutes { get; init; } = 5;
    public string HotkeyMute { get; init; } = "Ctrl+Alt+M";
    public string HotkeyDirect { get; init; } = "Ctrl+Alt+D";

    public string Glossary { get; init; } = "";
    public bool FreeTier { get; init; }
    public decimal CumulativeCostUsd { get; init; }

    /// <summary>
    /// Clé API chiffrée par DPAPI (base64), Windows seulement. Sur macOS la clé est dans le Trousseau et ce champ reste
    /// null.
    /// </summary>
    public string? EncryptedApiKey { get; init; }
    public bool WizardCompleted { get; init; }

    /// <summary>La fenêtre « À propos » (crédits, liens, dons) a déjà été montrée au premier lancement.</summary>
    public bool CreditsShown { get; init; }

    public bool TranslationWindowTopmost { get; init; }
    public int TranslationFontSize { get; init; } = 18;

    /// <summary>N'expose ni la clé API ni le glossaire (journaux).</summary>
    public override string ToString() =>
        $"AppSettings {{ OutboundTarget = {OutboundTarget}, InboundTarget = {InboundTarget}, EncryptedApiKey = {(EncryptedApiKey is null ? "(none)" : "***")}, Glossary = ({Glossary?.Length ?? 0} chars) }}";
}
