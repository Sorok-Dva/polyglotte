using System.Reflection;
using Avalonia;
using Polyglotte.Platform.Mac.SelfTest;
using Polyglotte.Platform.Windows.SelfTest;

namespace Polyglotte.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--version", StringComparer.OrdinalIgnoreCase))
        {
            // Sans interface : la version (Directory.Build.props), puis on sort.
            if (OperatingSystem.IsWindows()) ConsoleOutput.Attach(allocateIfNoParent: false);
            Console.WriteLine($"Polyglotte {Version}");
            Console.Out.Flush();
            return 0;
        }
        if (args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
        {
            if (OperatingSystem.IsWindows()) return WindowsSelfTest.RunFromCommandLine(args); // --discord-volume : volume de Discord seul
            if (OperatingSystem.IsMacOS()) return MacSelfTest.RunFromCommandLine(args); // --devices-only : sans audio
            Console.Error.WriteLine("--selftest : pas disponible sur ce système.");
            return 2;
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    /// <summary>Version de l'appli (Directory.Build.props).</summary>
    public static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";

    // Utilisé aussi par l'aperçu du concepteur.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
