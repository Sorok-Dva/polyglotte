using System.Runtime.InteropServices;
using Polyglotte.Core.Input;
using Polyglotte.Platform;

namespace Polyglotte.Platform.Windows.Input;

/// <summary>
/// Raccourcis clavier globaux (actifs même quand le jeu a le focus) via <c>RegisterHotKey</c> sur une fenêtre
/// « message seulement » propre. À créer, utiliser et libérer sur le thread de l'interface : les actions y
/// s'exécutent (boucle de messages de ce thread).
/// </summary>
public sealed class GlobalHotkeys : IGlobalHotkeys
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NOREPEAT = 0x4000;

    private sealed record Entry(HotkeyGesture Gesture, Action Action);

    private readonly MessageWindow _window;
    private readonly Dictionary<int, Entry> _entries = new();
    private int _nextId = 1;
    private bool _suspended;
    private bool _disposed;

    public GlobalHotkeys() => _window = new MessageWindow(OnMessage);

    public bool Register(string gesture, Action action)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!HotkeyGesture.TryParse(gesture, out var parsed)) return false;
        var id = _nextId++;
        if (!_suspended && !RegisterOne(id, parsed)) return false;
        _entries[id] = new Entry(parsed, action);
        return true;
    }

    public void Clear()
    {
        if (_disposed) return;
        if (!_suspended)
            foreach (var id in _entries.Keys) UnregisterHotKey(_window.Handle, id);
        _entries.Clear();
        _suspended = false;
    }

    public void Suspend()
    {
        if (_disposed || _suspended) return;
        foreach (var id in _entries.Keys) UnregisterHotKey(_window.Handle, id);
        _suspended = true;
    }

    public bool Resume()
    {
        if (_disposed || !_suspended) return true;
        _suspended = false;
        var ok = true;
        foreach (var (id, entry) in _entries) ok &= RegisterOne(id, entry.Gesture);
        return ok;
    }

    private bool RegisterOne(int id, HotkeyGesture gesture) =>
        RegisterHotKey(_window.Handle, id, (uint)gesture.Modifiers | MOD_NOREPEAT, HotkeyGesture.WindowsVirtualKey(gesture.Key));

    private bool OnMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg != WM_HOTKEY || _suspended || !_entries.TryGetValue(wParam.ToInt32(), out var entry)) return false;
        entry.Action();
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Clear();
        _disposed = true;
        _window.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
