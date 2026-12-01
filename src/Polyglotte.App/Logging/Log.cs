using System.IO;
using Serilog;

namespace Polyglotte.App.Logging;

/// <summary>
/// Journal Serilog : polyglotte-AAAAMMJJ.log dans le dossier des journaux du système (Windows :
/// %APPDATA%\Polyglotte\logs), un fichier par jour, 7 gardés.
/// On y écrit les transitions d'état, les erreurs et les changements de périphériques ; jamais d'audio,
/// de texte de transcription ni la clé API.
/// </summary>
public static class Log
{
    /// <summary>Dossier des journaux (connu après <see cref="Init"/>).</summary>
    public static string Directory { get; private set; } = "";

    public static void Init(string directory)
    {
        Directory = directory;
        Serilog.Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(Directory, "polyglotte-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    public static void Info(string template, params object?[] args) => Serilog.Log.Information(template, args);

    public static void Warn(string template, params object?[] args) => Serilog.Log.Warning(template, args);

    public static void Error(Exception? ex, string template, params object?[] args) => Serilog.Log.Error(ex, template, args);

    public static void CloseAndFlush() => Serilog.Log.CloseAndFlush();
}
