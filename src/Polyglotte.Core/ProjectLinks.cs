namespace Polyglotte.Core;

/// <summary>
/// Adresses du projet affichées dans la fenêtre « À propos » : la seule liste d'adresses que l'appli ouvre d'elle-même
/// dans le navigateur (<see cref="IsAllowed"/>). Toutes en https.
/// </summary>
public static class ProjectLinks
{
    public const string Portfolio = "https://sorokdva.eu";
    public const string Labs = "https://labs.sorokdva.eu";
    public const string GitHubProfile = "https://github.com/Sorok-Dva";
    public const string Repository = "https://github.com/Sorok-Dva/polyglotte";
    public const string Contributing = "https://github.com/Sorok-Dva/polyglotte/blob/main/CONTRIBUTING.md";
    public const string NewIssue = "https://github.com/Sorok-Dva/polyglotte/issues/new/choose";
    public const string Discord = "https://discord.gg/5DsgkEPMwW";
    public const string GitHubSponsors = "https://github.com/sponsors/Sorok-Dva";
    public const string BuyMeACoffee = "https://buymeacoffee.com/sorokdvadek";
    public const string PayPal = "https://www.paypal.biz/sorokdvalabs";

    /// <summary>Toutes les adresses autorisées.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Portfolio, Labs, GitHubProfile, Repository, Contributing, NewIssue, Discord, GitHubSponsors, BuyMeACoffee, PayPal,
    ];

    /// <summary>Vrai si l'adresse est exactement l'une de la liste (aucune adresse arbitraire n'est ouverte).</summary>
    public static bool IsAllowed(string? url) => url is not null && All.Contains(url, StringComparer.Ordinal);
}
