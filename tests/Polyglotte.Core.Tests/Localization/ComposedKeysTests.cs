using Polyglotte.Core.Lanes;
using Polyglotte.Core.Localization;
using Polyglotte.Core.Modes;
using Polyglotte.Core.Platform;
using Polyglotte.Core.Setup;
using Polyglotte.Core.Ui;

namespace Polyglotte.Core.Tests.Localization;

/// <summary>
/// Clés composées à partir d'une valeur d'énumération (invisibles pour <see cref="UsedKeysTests"/>) : chaque valeur
/// a son texte dans les deux langues.
/// </summary>
public class ComposedKeysTests
{
    public static TheoryData<string, string> Keys()
    {
        var data = new TheoryData<string, string>();
        var keys = Enum.GetValues<VoiceMode>().Select(UiKeys.Mode)
            .Concat(Enum.GetValues<WizardStep>().Select(UiKeys.WizardStepTitle))
            .Concat(Enum.GetValues<LaneState>().Select(LaneStatusKeys.Label))
            .Append(LaneStatusKeys.KeyRefused).Append(LaneStatusKeys.Unreachable).Append(LaneStatusKeys.InternalError).Append(LaneStatusKeys.FailedInternalLabel)
            .Append(StatusTones.DiscordDisabled).Append(StatusTones.DiscordAttached).Append(StatusTones.DiscordNotAttached)
            .Concat(PlatformProblemKeys.All);
        foreach (var language in UiLanguages.All)
            foreach (var key in keys)
                data.Add(language, key);
        return data;
    }

    [Theory]
    [MemberData(nameof(Keys))]
    public void ComposedKey_IsTranslated(string language, string key) =>
        Assert.True(StringTablesTests.Load(language).ContainsKey(key), $"{key} absente de Strings.{language}.axaml");

    [Fact]
    public void Keys_HaveExpectedShape()
    {
        Assert.Equal("Mode.Mute", UiKeys.Mode(VoiceMode.Mute));
        Assert.Equal("Wizard.Devices.Title", UiKeys.WizardStepTitle(WizardStep.Devices));
    }
}
