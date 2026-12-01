using Polyglotte.App.Logging;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;
using Polyglotte.Platform.Mac;
using Polyglotte.Platform.Windows;

namespace Polyglotte.App.Services;

/// <summary>Choisit les services du système au démarrage : Windows ou macOS.</summary>
public static class PlatformSelector
{
    /// <summary>Système courant (connu avant la création des services : textes propres au système).</summary>
    public static PlatformKind Kind => OperatingSystem.IsMacOS() ? PlatformKind.Mac : PlatformKind.Windows;

    /// <summary>Dossier des journaux, connu avant la création des services (pour journaliser leur échec).</summary>
    public static string LogsDirectory =>
        OperatingSystem.IsWindows() ? WindowsPlatformServices.DefaultLogsDirectory
        : OperatingSystem.IsMacOS() ? MacPlatformServices.DefaultLogsDirectory
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Polyglotte", "logs");

    /// <summary>Crée les services ; bloquant (périphériques) : hors du thread de l'interface.</summary>
    /// <exception cref="PlatformNotSupportedException">Système non pris en charge.</exception>
    /// <exception cref="PlatformLibraryException">macOS : bibliothèque native absente ou d'une autre version.</exception>
    public static IPlatformServices Create()
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsDiagnostics.Warning += message => Log.Warn("Windows : {Message}", message);
            return new WindowsPlatformServices();
        }
        if (OperatingSystem.IsMacOS())
        {
            if (!OperatingSystem.IsMacOSVersionAtLeast(14, 2))
                throw new PlatformNotSupportedException($"macOS 14.2 ou plus récent requis ({Environment.OSVersion}).");
            MacDiagnostics.Warning += message => Log.Warn("macOS : {Message}", message);
            return new MacPlatformServices();
        }
        throw new PlatformNotSupportedException($"Système non pris en charge : {Environment.OSVersion}.");
    }
}
