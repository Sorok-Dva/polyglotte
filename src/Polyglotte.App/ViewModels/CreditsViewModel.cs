using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using Polyglotte.App.Logging;
using Polyglotte.Core;

namespace Polyglotte.App.ViewModels;

/// <summary>
/// Fenêtre « À propos » : version et ouverture des adresses du projet (<see cref="ProjectLinks"/>, liste fermée).
/// Un échec d'ouverture est journalisé, jamais montré.
/// </summary>
public sealed partial class CreditsViewModel(Action<string> openUrl)
{
    /// <summary>Version de l'appli (celle de Directory.Build.props), sans l'identifiant de commit éventuel.</summary>
    public string Version { get; } = ReadVersion();

    [RelayCommand]
    private void Open(string? url)
    {
        if (!ProjectLinks.IsAllowed(url))
        {
            Log.Warn("Adresse refusée (hors liste du projet) : {Url}", url);
            return;
        }
        try { openUrl(url!); }
        catch (Exception e) { Log.Warn("Ouverture de {Url} impossible : {Message}", url, e.Message); }
    }

    private static string ReadVersion()
    {
        var assembly = typeof(CreditsViewModel).Assembly;
        var text = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? assembly.GetName().Version?.ToString(3) ?? "";
        var plus = text.IndexOf('+');
        return plus >= 0 ? text[..plus] : text;
    }
}
