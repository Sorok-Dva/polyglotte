using System.Runtime.InteropServices;

namespace Polyglotte.Platform.Windows.Input;

/// <summary>
/// Fenêtre Win32 invisible « message seulement » (parent HWND_MESSAGE), indépendante de toute bibliothèque
/// d'interface : elle reçoit les messages (WM_HOTKEY…) par la boucle de messages du thread qui l'a créée. À créer et
/// libérer sur ce thread (celui de l'interface).
/// </summary>
internal sealed class MessageWindow : IDisposable
{
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly WndProc _proc; // gardé en vie tant que la fenêtre existe (pointeur passé à Windows)
    private readonly Func<uint, IntPtr, IntPtr, bool> _handler;
    private readonly string _className;
    private readonly IntPtr _instance;
    private bool _disposed;

    /// <param name="handler">Message, wParam, lParam ; vrai s'il est traité.</param>
    public MessageWindow(Func<uint, IntPtr, IntPtr, bool> handler)
    {
        _handler = handler;
        _proc = Proc;
        _instance = GetModuleHandleW(null);
        _className = "Polyglotte.Messages." + Guid.NewGuid().ToString("N");
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = _instance,
            lpszClassName = _className,
        };
        if (RegisterClassExW(ref wc) == 0)
            throw new InvalidOperationException($"RegisterClassEx a échoué (erreur {Marshal.GetLastWin32Error()}).");
        Handle = CreateWindowExW(0, _className, "Polyglotte", 0, 0, 0, 0, 0, HwndMessage, IntPtr.Zero, _instance, IntPtr.Zero);
        if (Handle == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            UnregisterClassW(_className, _instance);
            throw new InvalidOperationException($"CreateWindowEx a échoué (erreur {error}).");
        }
    }

    public IntPtr Handle { get; }

    private IntPtr Proc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam) =>
        _handler(msg, wParam, lParam) ? IntPtr.Zero : DefWindowProcW(hwnd, msg, wParam, lParam);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DestroyWindow(Handle);
        UnregisterClassW(_className, _instance);
    }

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClassW(string className, IntPtr instance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(
        uint exStyle, string className, string windowName, uint style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? moduleName);
}
