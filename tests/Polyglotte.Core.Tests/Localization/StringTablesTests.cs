using System.Xml.Linq;

namespace Polyglotte.Core.Tests.Localization;

/// <summary>
/// Les dictionnaires de l'interface (src/Polyglotte.App/Localization/Strings.*.axaml, copiés à côté des tests)
/// ont exactement les mêmes clés, sans valeur vide.
/// </summary>
public class StringTablesTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    internal static Dictionary<string, string> Load(string language)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Localization", $"Strings.{language}.axaml");
        var doc = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        var result = new Dictionary<string, string>();
        foreach (var e in doc.Root!.Elements())
        {
            var key = (string?)e.Attribute(X + "Key");
            Assert.False(string.IsNullOrWhiteSpace(key), $"Entrée sans x:Key dans Strings.{language}.axaml");
            Assert.True(result.TryAdd(key!, e.Value), $"Clé en double dans Strings.{language}.axaml : {key}");
        }
        return result;
    }

    [Fact]
    public void FrenchAndEnglish_HaveSameKeys()
    {
        var fr = Load("fr");
        var en = Load("en");
        Assert.NotEmpty(fr);
        Assert.Empty(fr.Keys.Except(en.Keys).Select(k => "manque en anglais : " + k));
        Assert.Empty(en.Keys.Except(fr.Keys).Select(k => "manque en français : " + k));
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void NoEmptyValues(string language) =>
        Assert.Empty(Load(language).Where(p => string.IsNullOrWhiteSpace(p.Value)).Select(p => p.Key));

    [Fact]
    public void FormatPlaceholders_MatchBetweenLanguages()
    {
        var fr = Load("fr");
        var en = Load("en");
        foreach (var (key, value) in fr)
        {
            if (!en.TryGetValue(key, out var other)) continue;
            Assert.True(Placeholders(value).SetEquals(Placeholders(other)), $"Arguments différents pour {key}");
        }
    }

    private static HashSet<int> Placeholders(string s) =>
        System.Text.RegularExpressions.Regex.Matches(s, @"\{(\d+)[:,}]").Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
}
