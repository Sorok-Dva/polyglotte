using Polyglotte.Core.Localization;

namespace Polyglotte.Core.Tests.Localization;

public class LocalizerTests
{
    private static Localizer Create() => new(new Dictionary<string, IReadOnlyDictionary<string, string>>
    {
        ["fr"] = new Dictionary<string, string>
        {
            ["Hello"] = "Bonjour",
            ["OnlyFr"] = "Seulement en français",
            ["Cost"] = "Coût : {0:0.00} $",
        },
        ["en"] = new Dictionary<string, string>
        {
            ["Hello"] = "Hello",
            ["Cost"] = "Cost: ${0:0.00}",
        },
    });

    [Fact]
    public void Defaults_ToFrench()
    {
        var loc = Create();
        Assert.Equal("fr", loc.Language);
        Assert.Equal("Bonjour", loc.Get("Hello"));
    }

    [Fact]
    public void SetLanguage_SwitchesLookups_AndRaisesOnce()
    {
        var loc = Create();
        var raised = 0;
        loc.LanguageChanged += () => raised++;
        Assert.True(loc.SetLanguage("en"));
        Assert.Equal("Hello", loc.Get("Hello"));
        Assert.False(loc.SetLanguage("EN"));
        Assert.Equal(1, raised);
    }

    [Fact]
    public void MissingInCurrent_FallsBackToFrench_ThenToKey()
    {
        var loc = Create();
        loc.SetLanguage("en");
        Assert.Equal("Seulement en français", loc.Get("OnlyFr"));
        Assert.Equal("Nope.Missing", loc.Get("Nope.Missing"));
    }

    [Fact]
    public void UnknownLanguage_NormalizedToFrench()
    {
        var loc = Create();
        loc.SetLanguage("en");
        Assert.True(loc.SetLanguage("de"));
        Assert.Equal("fr", loc.Language);
    }

    [Fact]
    public void Format_UsesLanguageCulture()
    {
        var loc = Create();
        Assert.Equal("Coût : 0,42 $", loc.Format("Cost", 0.42m));
        loc.SetLanguage("en");
        Assert.Equal("Cost: $0.42", loc.Format("Cost", 0.42m));
    }

    [Fact]
    public void Format_BadTemplate_ReturnsTemplateInsteadOfThrowing()
    {
        var loc = new Localizer(new Dictionary<string, IReadOnlyDictionary<string, string>>
        {
            ["fr"] = new Dictionary<string, string> { ["Bad"] = "valeur {1}" },
        });
        Assert.Equal("valeur {1}", loc.Format("Bad", "x"));
    }

    [Theory]
    [InlineData(null, "fr")]
    [InlineData("", "fr")]
    [InlineData("fr", "fr")]
    [InlineData("en", "en")]
    [InlineData(" EN ", "en")]
    [InlineData("de", "fr")]
    public void UiLanguages_Normalize(string? code, string expected) =>
        Assert.Equal(expected, UiLanguages.Normalize(code));

    [Fact]
    public void UiLanguages_NativeNames()
    {
        Assert.Equal(["fr", "en"], UiLanguages.All);
        Assert.Equal("Français", UiLanguages.NativeName("fr"));
        Assert.Equal("English", UiLanguages.NativeName("en"));
    }
}
