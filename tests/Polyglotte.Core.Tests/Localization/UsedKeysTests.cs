using System.Text.RegularExpressions;

namespace Polyglotte.Core.Tests.Localization;

/// <summary>
/// Toute clé de texte citée dans le code de l'appli (littéral « Prefixe.Nom » dont le préfixe est celui d'une clé
/// existante, ou <c>{DynamicResource Prefixe.Nom}</c> dans le XAML (.axaml)) existe dans le dictionnaire français.
/// </summary>
public class UsedKeysTests
{
    private static string? FindAppSources()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var app = Path.Combine(dir.FullName, "src", "Polyglotte.App");
            if (File.Exists(Path.Combine(dir.FullName, "Polyglotte.sln")) && Directory.Exists(app)) return app;
        }
        return null;
    }

    [Fact]
    public void KeysUsedByTheApp_AreDefined()
    {
        var app = FindAppSources();
        Assert.NotNull(app);
        var table = StringTablesTests.Load("fr");
        var prefixes = table.Keys.Select(k => k[..k.IndexOf('.')]).Distinct().Select(Regex.Escape);
        var literal = new Regex("\"((?:" + string.Join("|", prefixes) + @")\.[A-Za-z0-9_.]*[A-Za-z0-9_])""");
        var dynamic = new Regex(@"\{DynamicResource\s+([A-Za-z0-9_]+\.[A-Za-z0-9_.]+)\s*\}");

        var used = new SortedSet<string>();
        foreach (var file in Directory.EnumerateFiles(app!, "*.*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(app!, file);
            if (rel.StartsWith("bin") || rel.StartsWith("obj") || rel.StartsWith("Localization")) continue;
            var ext = Path.GetExtension(file);
            if (ext is not (".cs" or ".axaml")) continue;
            var text = File.ReadAllText(file);
            var rx = ext == ".cs" ? literal : dynamic;
            foreach (Match m in rx.Matches(text)) used.Add(m.Groups[1].Value);
        }
        Assert.NotEmpty(used);
        var missing = used.Where(k => !table.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, "Clés absentes de Strings.fr.axaml : " + string.Join(", ", missing));
    }
}
