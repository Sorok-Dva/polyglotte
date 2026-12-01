using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Config;

public class LanguagePairsTests
{
    [Theory]
    [InlineData("fr", "fr", true)]
    [InlineData("fr", "FR", true)]
    [InlineData("pt-BR", "pt-br", true)]
    [InlineData("fr", "en", false)]
    [InlineData("pt-BR", "es", false)]
    public void TranslatesIntoOwnLanguage(string source, string target, bool expected) =>
        Assert.Equal(expected, LanguagePairs.TranslatesIntoOwnLanguage(source, target));

    [Fact]
    public void OutboundBadge_ShowsSourceAndTarget() =>
        Assert.Equal("FR → EN", LanguagePairs.OutboundBadge("fr", "en"));

    [Fact]
    public void WithSourceLanguage_InboundTargetFollowsWhenItWasTheOldSource()
    {
        var s = new AppSettings { SourceLanguage = "fr", InboundTarget = "fr", OutboundTarget = "en" };
        var changed = LanguagePairs.WithSourceLanguage(s, "de");
        Assert.Equal("de", changed.SourceLanguage);
        Assert.Equal("de", changed.InboundTarget);
        Assert.Equal("en", changed.OutboundTarget);
    }

    [Fact]
    public void WithSourceLanguage_KeepsAnInboundTargetChosenSeparately()
    {
        var s = new AppSettings { SourceLanguage = "fr", InboundTarget = "en" };
        var changed = LanguagePairs.WithSourceLanguage(s, "de");
        Assert.Equal("de", changed.SourceLanguage);
        Assert.Equal("en", changed.InboundTarget);
    }

    [Fact]
    public void WithSourceLanguage_SameLanguage_ChangesNothing()
    {
        var s = new AppSettings { SourceLanguage = "fr", InboundTarget = "en" };
        Assert.Same(s, LanguagePairs.WithSourceLanguage(s, "fr"));
    }
}
