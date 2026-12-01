using System.Runtime.InteropServices;
using Polyglotte.Core.Input;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Input;

/// <summary>
/// Raccourcis globaux via Carbon <c>RegisterEventHotKey</c> (pa_hotkey_register ; aucune autorisation
/// d'accessibilité). Ctrl → Contrôle, Alt → Option, Win → Cmd (voir <see cref="MacHotkeys"/>) : les gestes par défaut
/// sont Ctrl+Option+M et Ctrl+Option+D. À créer, utiliser et libérer sur le thread de l'interface (thread principal) ;
/// le rappel Carbon y arrive aussi, mais l'action est postée (jamais exécutée dans le rappel natif).
/// </summary>
internal sealed unsafe class MacGlobalHotkeys : IGlobalHotkeys
{
    private sealed class Entry(HotkeyGesture gesture, Action action)
    {
        public HotkeyGesture Gesture { get; } = gesture;
        public Action Action { get; } = action;
        public int NativeId { get; set; }
    }

    private readonly SynchronizationContext? _ui;
    private readonly CallbackContext _context;
    private readonly Func<char, ushort?>? _letters;
    private readonly List<Entry> _entries = new();
    private readonly Dictionary<int, Entry> _byNativeId = new();
    private bool _suspended;
    private bool _disposed;
    private bool _unregisterFailed;

    public MacGlobalHotkeys()
    {
        _ui = SynchronizationContext.Current;
        _context = new CallbackContext(this, "Raccourcis globaux");
        _letters = KeyboardLayout.TryCreateLetterLookup();
    }

    public bool Register(string gesture, Action action)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!HotkeyGesture.TryParse(gesture, out var parsed)) return false;
        var entry = new Entry(parsed, action);
        if (!_suspended && !RegisterOne(entry)) return false;
        _entries.Add(entry);
        return true;
    }

    public void Clear()
    {
        if (_disposed) return;
        if (!_suspended)
            foreach (var entry in _entries) UnregisterOne(entry);
        _entries.Clear();
        _suspended = false;
    }

    public void Suspend()
    {
        if (_disposed || _suspended) return;
        foreach (var entry in _entries) UnregisterOne(entry);
        _suspended = true;
    }

    public bool Resume()
    {
        if (_disposed || !_suspended) return true;
        _suspended = false;
        var ok = true;
        foreach (var entry in _entries) ok &= RegisterOne(entry);
        return ok;
    }

    private bool RegisterOne(Entry entry)
    {
        if (MacHotkeys.KeyCode(entry.Gesture.Key, _letters) is not { } keyCode) return false;
        var id = PaNative.HotkeyRegister(keyCode, MacHotkeys.CarbonModifiers(entry.Gesture.Modifiers), &OnHotkey, _context.Pointer);
        if (id <= 0)
        {
            MacDiagnostics.Warn($"Raccourci {entry.Gesture} non enregistré ({(id == -9878 ? "déjà pris par une autre application" : PaNative.Describe(id, PaNative.LastError()))}).");
            return false;
        }
        entry.NativeId = id;
        _byNativeId[id] = entry;
        return true;
    }

    private void UnregisterOne(Entry entry)
    {
        if (entry.NativeId <= 0) return;
        _byNativeId.Remove(entry.NativeId);
        var rc = PaNative.HotkeyUnregister(entry.NativeId);
        entry.NativeId = 0;
        if (rc != PaNative.Ok)
        {
            _unregisterFailed = true;
            _context.KeepForever($"désenregistrement d'un raccourci : {PaNative.Describe(rc, PaNative.LastError())}");
        }
    }

    // Thread principal (rappel Carbon) : on poste l'action, on ne l'exécute pas ici.
    private void Fire(int nativeId)
    {
        void Run()
        {
            if (_disposed || _suspended || !_byNativeId.TryGetValue(nativeId, out var entry)) return;
            entry.Action();
        }
        if (_ui is not null) _ui.Post(static s => ((Action)s!)(), (Action)Run);
        else ThreadPool.QueueUserWorkItem(static s => ((Action)s!)(), (Action)Run);
    }

    [UnmanagedCallersOnly]
    private static void OnHotkey(IntPtr ctx, int id)
    {
        try
        {
            CallbackContext.Target<MacGlobalHotkeys>(ctx)?.Fire(id);
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Clear();
        _disposed = true;
        if (!_unregisterFailed) _context.Free();
    }
}
