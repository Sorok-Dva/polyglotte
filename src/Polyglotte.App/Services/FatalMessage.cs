using System.Runtime.InteropServices;
using Polyglotte.Platform;

namespace Polyglotte.App.Services;

/// <summary>
/// Message d'erreur fatale qui ne dépend pas de l'interface Avalonia, ni des services du système quand ils n'ont pas
/// pu être construits : toujours sur la sortie d'erreur, puis la boîte native des services s'ils existent, sinon
/// <c>MessageBoxW</c> sous Windows (macOS : la sortie d'erreur seule). Depuis n'importe quel thread ; ne lève jamais.
/// </summary>
public static class FatalMessage
{
    public static void Show(IPlatformServices? platform, string title, string message)
    {
        try { Console.Error.WriteLine($"{title} : {message}"); }
        catch { }
        try
        {
            if (platform is not null) platform.ShowFatalError(title, message);
            else if (OperatingSystem.IsWindows()) MessageBoxW(IntPtr.Zero, message, title, 0x10 /* MB_ICONERROR */ | 0x40000 /* MB_TOPMOST */);
        }
        catch { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
