namespace Polyglotte.Core.Platform;

public static class DiscordProcessLocator
{
    private static readonly string[] Names = ["Discord", "DiscordPTB", "DiscordCanary"];

    private static bool IsDiscord(ProcInfo p)
    {
        var n = p.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? p.Name[..^4] : p.Name;
        return Names.Any(x => string.Equals(x, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Tous les processus Discord (par leur nom : les autres processus de l'arbre, comme un jeu lancé depuis Discord,
    /// n'en font jamais partie). Ce sont eux dont on règle le volume.
    /// </summary>
    public static IReadOnlyList<int> DiscordPids(IReadOnlyList<ProcInfo> procs) =>
        procs.Where(IsDiscord).Select(p => p.Pid).ToList();

    /// <summary>Processus Discord dont le parent n'est pas Discord (ou n'existe plus) ; le plus petit PID.</summary>
    public static int? FindRoot(IReadOnlyList<ProcInfo> procs)
    {
        var discordPids = procs.Where(IsDiscord).Select(p => p.Pid).ToHashSet();
        var roots = procs.Where(p => IsDiscord(p) && !discordPids.Contains(p.ParentPid)).Select(p => p.Pid).ToList();
        return roots.Count == 0 ? null : roots.Min();
    }
}
