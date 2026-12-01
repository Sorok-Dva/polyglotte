using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Config;

public class EngineSettingsTests
{
    private static readonly AppSettings Base = new();

    public static TheoryData<string, AppSettings> EngineChanges => new()
    {
        { "OutboundTarget", Base with { OutboundTarget = "de" } },
        { "InboundTarget", Base with { InboundTarget = "pl" } },
        { "MicDeviceId", Base with { MicDeviceId = "m" } },
        { "MicDeviceName", Base with { MicDeviceName = "Micro" } },
        { "CableDeviceId", Base with { CableDeviceId = "c" } },
        { "HeadsetDeviceName", Base with { HeadsetDeviceName = "Casque" } },
        { "PreferredDeviceHint", Base with { PreferredDeviceHint = "Headset" } },
        { "OutboundEnabled", Base with { OutboundEnabled = false } },
        { "InboundEnabled", Base with { InboundEnabled = false } },
        { "DubEnabled", Base with { DubEnabled = true } },
        { "OutboundGate", Base with { OutboundGate = new GateOptions(-30) } },
        { "InboundGate", Base with { InboundGate = new GateOptions(-40) } },
        { "IdleTimeoutMinutes", Base with { IdleTimeoutMinutes = 9 } },
        { "Glossary", Base with { Glossary = "Dragonspire" } },
        { "FreeTier", Base with { FreeTier = true } },
    };

    public static TheoryData<string, AppSettings> LiveChanges => new()
    {
        { "UiLanguage", Base with { UiLanguage = "en" } },
        { "SourceLanguage", Base with { SourceLanguage = "de" } }, // affichage seulement (badges, avertissement)
        { "TranslationWindowTopmost", Base with { TranslationWindowTopmost = true } },
        { "TranslationFontSize", Base with { TranslationFontSize = 30 } },
        { "DubVolume", Base with { DubVolume = 0.2f } },
        { "OriginalVoicesVolume", Base with { OriginalVoicesVolume = 0.3f } },
        { "DiscordVolumeRestore", Base with { DiscordVolumeRestore = new AppVolumeRestore([new AppVolumeEntry("d", 1f, 0.3f)]) } }, // tenue des comptes
        { "TextEnabled", Base with { TextEnabled = false } },
        { "HotkeyMute", Base with { HotkeyMute = "Ctrl+Shift+M" } },
        { "HotkeyDirect", Base with { HotkeyDirect = "Ctrl+Shift+D" } },
        { "CumulativeCostUsd", Base with { CumulativeCostUsd = 3m } },
        { "WizardCompleted", Base with { WizardCompleted = true } },
        { "CreditsShown", Base with { CreditsShown = true } },
        { "EncryptedApiKey", Base with { EncryptedApiKey = "AAA" } }, // la clé est passée à part au moteur
    };

    [Theory]
    [MemberData(nameof(EngineChanges))]
    public void EngineField_RequiresRestart(string field, AppSettings changed) =>
        Assert.True(EngineSettings.RequiresRestart(Base, changed), field);

    [Theory]
    [MemberData(nameof(LiveChanges))]
    public void LiveField_DoesNotRequireRestart(string field, AppSettings changed) =>
        Assert.False(EngineSettings.RequiresRestart(Base, changed), field);

    [Fact]
    public void Identical_NoRestart() =>
        Assert.False(EngineSettings.RequiresRestart(Base, Base with { OutboundGate = new GateOptions() }));
}
