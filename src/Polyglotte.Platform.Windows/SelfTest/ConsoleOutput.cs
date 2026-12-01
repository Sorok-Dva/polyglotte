using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Polyglotte.Core.Platform;

namespace Polyglotte.Platform.Windows.SelfTest;

/// <summary>
/// L'appli est une application fenêtrée (pas de console) : pour l'autotest et --version, chaque flux (sortie, erreur)
/// va dans sa redirection héritée si c'est un fichier ou un tube (« > log.txt », « | », PowerShell, WSL) ; sinon on
/// s'attache à la console du terminal qui l'a lancée et on écrit dans CONOUT$, en UTF-8. Sans terminal parent, une
/// console n'est ouverte que si <c>allocateIfNoParent</c> (autotest ; pas pour --version).
/// </summary>
public static class ConsoleOutput
{
    private const int ATTACH_PARENT_PROCESS = -1;
    private const int STD_OUTPUT_HANDLE = -11;
    private const int STD_ERROR_HANDLE = -12;

    public static void Attach(bool allocateIfNoParent = true)
    {
        var outRedirected = IsRedirected(STD_OUTPUT_HANDLE);
        var errRedirected = IsRedirected(STD_ERROR_HANDLE);
        if (outRedirected) Console.SetOut(Writer(Console.OpenStandardOutput()));
        if (errRedirected) Console.SetError(Writer(Console.OpenStandardError()));
        if (outRedirected && errRedirected) return;

        if (GetConsoleWindow() == IntPtr.Zero && !AttachConsole(ATTACH_PARENT_PROCESS))
        {
            if (!allocateIfNoParent) return;
            AllocConsole();
        }
        SetConsoleOutputCP(65001);
        if (!outRedirected && OpenConsoleOutput() is { } output) Console.SetOut(Writer(output));
        if (!errRedirected && OpenConsoleOutput() is { } error) Console.SetError(Writer(error));
    }

    private static bool IsRedirected(int stdHandle)
    {
        var handle = GetStdHandle(stdHandle);
        var value = handle.ToInt64();
        return StandardHandle.IsRedirected(value, value is 0 or -1 ? StandardHandle.FileTypeUnknown : GetFileType(handle));
    }

    private static FileStream? OpenConsoleOutput()
    {
        var handle = CreateFile("CONOUT$", 0x40000000 /* GENERIC_WRITE */, 0x3 /* READ|WRITE share */, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return new FileStream(handle, FileAccess.Write);
        handle.Dispose();
        return null;
    }

    private static StreamWriter Writer(Stream stream) => new(stream, new UTF8Encoding(false)) { AutoFlush = true };

    [DllImport("kernel32.dll")] private static extern bool AttachConsole(int processId);
    [DllImport("kernel32.dll")] private static extern bool AllocConsole();
    [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
    [DllImport("kernel32.dll")] private static extern bool SetConsoleOutputCP(uint codePage);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int stdHandle);
    [DllImport("kernel32.dll")] private static extern uint GetFileType(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string fileName, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
