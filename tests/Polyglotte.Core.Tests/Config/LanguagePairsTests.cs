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

    [Fact]
    public void SwappedTargets_AreDetected_AndFixed()
    {
        // Réglages réels de l'essai : ma langue fr, ma voix → fr, les autres → en.
        var s = new AppSettings { SourceLanguage = "fr", OutboundTarget = "fr", InboundTarget = "en" };
        Assert.True(LanguagePairs.HasSwappedTargets(s));
        var fixedPair = LanguagePairs.FixSwappedTargets(s);
        Assert.Equal("en", fixedPair.OutboundTarget);
        Assert.Equal("fr", fixedPair.InboundTarget);
        Assert.False(LanguagePairs.HasSwappedTargets(fixedPair));
    }

    [Theory]
    [InlineData("fr", "en", "fr")] // normal
    [InlineData("fr", "fr", "fr")] // même langue partout : pas une inversion, l'avertissement suffit
    [InlineData("fr", "de", "en")] // cibles choisies à part
    public void SwappedTargets_NotDetected(string source, string outbound, string inbound) =>
        Assert.False(LanguagePairs.HasSwappedTargets(new AppSettings { SourceLanguage = source, OutboundTarget = outbound, InboundTarget = inbound }));

    [Fact]
    public void FixSwappedTargets_SwappedPairLabel()
    {
        var s = new AppSettings { SourceLanguage = "fr", OutboundTarget = "fr", InboundTarget = "de" };
        var f = LanguagePairs.FixSwappedTargets(s);
        Assert.Equal(("de", "fr"), (f.OutboundTarget, f.InboundTarget));
    }
}
