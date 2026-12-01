using Polyglotte.Core.Localization;
using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Tests.Localization;

/// <summary>
/// Textes propres à un système : « Clé.Mac » remplace « Clé » sur macOS (la clé de base reste le texte Windows).
/// </summary>
public class PlatformTextsTests
{
    [Fact]
    public void Overrides_MacVariantsReplaceBaseKeys_OnMacOnly()
    {
        string[] keys = ["A.Intro", "A.Intro.Mac", "B.Step", "B.Step.Windows", "C.Plain"];
        Assert.Equal([("A.Intro", "A.Intro.Mac")], PlatformTexts.Overrides(keys, PlatformKind.Mac));
        Assert.Equal([("B.Step", "B.Step.Windows")], PlatformTexts.Overrides(keys, PlatformKind.Windows));
    }

    [Fact]
    public void Overrides_IgnoreVariantsWithoutBaseKey()
    {
        string[] keys = ["Orphan.Mac", "Mac"];
        Assert.Empty(PlatformTexts.Overrides(keys, PlatformKind.Mac));
    }

    [Fact]
    public void Apply_ReplacesInPlace()
    {
        var table = new Dictionary<string, string> { ["A"] = "Windows", ["A.Mac"] = "macOS", ["B"] = "commun" };
        PlatformTexts.Apply(table, PlatformKind.Mac);
        Assert.Equal("macOS", table["A"]);
        Assert.Equal("commun", table["B"]);
        Assert.Equal("macOS", table["A.Mac"]);
    }

    [Theory]
    [InlineData("Wizard.Cable.Intro.Mac", true)]
    [InlineData("Wizard.Cable.Intro.Windows", true)]
    [InlineData("Wizard.Cable.Intro", false)]
    [InlineData("Machine.Name", false)]
    public void IsPlatformVariant(string key, bool expected) => Assert.Equal(expected, PlatformTexts.IsPlatformVariant(key));

    // ---- Dictionnaires réels ----------------------------------------------------------------

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void EveryVariant_HasItsBaseKey(string language)
    {
        var table = StringTablesTests.Load(language);
        var orphans = table.Keys.Where(PlatformTexts.IsPlatformVariant)
            .Where(k => !table.ContainsKey(k[..k.LastIndexOf('.')])).ToList();
        Assert.True(orphans.Count == 0, "Variantes sans clé de base : " + string.Join(", ", orphans));
    }

    /// <summary>Tout texte qui parle de Windows ou de VB-CABLE a sa variante macOS (BlackHole, Réglages Système).</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void WindowsSpecificTexts_HaveAMacVariant(string language)
    {
        var table = StringTablesTests.Load(language);
        var missing = table.Where(p => !PlatformTexts.IsPlatformVariant(p.Key) && IsWindowsSpecific(p.Value))
            .Select(p => p.Key).Where(k => !table.ContainsKey(k + ".Mac")).ToList();
        Assert.True(missing.Count == 0, "Textes Windows sans variante .Mac : " + string.Join(", ", missing));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void MacVariants_DoNotMentionWindowsOrVbCable(string language)
    {
        var table = StringTablesTests.Load(language);
        var wrong = table.Where(p => p.Key.EndsWith(".Mac", StringComparison.Ordinal) && IsWindowsSpecific(p.Value))
            .Select(p => p.Key).ToList();
        Assert.True(wrong.Count == 0, "Variantes .Mac qui parlent de Windows : " + string.Join(", ", wrong));
    }

    private static bool IsWindowsSpecific(string text) =>
        text.Contains("Windows", StringComparison.Ordinal) || text.Contains("CABLE", StringComparison.Ordinal)
        || text.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) || text.Contains("vb-audio", StringComparison.OrdinalIgnoreCase);
}
