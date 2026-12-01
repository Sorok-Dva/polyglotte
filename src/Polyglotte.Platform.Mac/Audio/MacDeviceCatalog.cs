using System.Runtime.InteropServices;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Native;

namespace Polyglotte.Platform.Mac.Audio;

/// <summary>
/// Périphériques Core Audio (pa_devices_json) et notification de changement (pa_set_devices_changed_callback, déjà
/// regroupée sur ~150 ms par la bibliothèque ; l'appli ajoute son propre anti-rebond). Un seul catalogue enregistré
/// à la fois par processus (la bibliothèque n'accepte qu'un rappel de changement).
/// </summary>
internal sealed unsafe class MacDeviceCatalog : IAudioDeviceCatalog, IDisposable
{
    private readonly CallbackContext _context;
    private int _disposed;

    public MacDeviceCatalog()
    {
        _context = new CallbackContext(this, "Catalogue des périphériques");
        var rc = PaNative.SetDevicesChangedCallback(&OnDevicesChanged, _context.Pointer);
        if (rc != PaNative.Ok)
            MacDiagnostics.Warn($"Catalogue : remplacement du rappel précédent : {PaNative.Describe(rc, PaNative.LastError())}");
    }

    /// <summary>Levé sur un thread du pool quand un périphérique apparaît, disparaît ou que le défaut change.</summary>
    public event Action? DevicesChanged;

    public IReadOnlyList<AudioDeviceInfo> List() => Snapshot().Devices;

    /// <summary>Entrée ou sortie par défaut de macOS (une seule ; null si aucune).</summary>
    public IReadOnlyList<AudioDeviceInfo?> Defaults(bool capture)
    {
        var list = Snapshot();
        return [capture ? list.DefaultInput : list.DefaultOutput];
    }

    public IReadOnlyList<AudioDeviceInfo?> HeadsetDefaults() => [Snapshot().DefaultOutput];

    /// <summary>Liste et périphériques par défaut lus en une fois.</summary>
    public static CoreAudioDeviceList Snapshot() => CoreAudioDevices.Parse(PaNative.DevicesJson());

    /// <summary>Périphérique actif de ce sens et de cet identifiant (UID), ou null.</summary>
    public AudioDeviceInfo? Find(string uid, bool capture) =>
        List().FirstOrDefault(d => d.IsCapture == capture && d.Id == uid);

    [UnmanagedCallersOnly]
    private static void OnDevicesChanged(IntPtr ctx)
    {
        try
        {
            if (CallbackContext.Target<MacDeviceCatalog>(ctx) is not { } catalog || Volatile.Read(ref catalog._disposed) != 0) return;
            var handler = catalog.DevicesChanged;
            // File privée de la bibliothèque : on n'y exécute pas le code de l'appli.
            if (handler is not null) ThreadPool.UnsafeQueueUserWorkItem(static h => { try { h(); } catch { } }, handler, false);
        }
        catch
        {
            // Rien ne doit traverser la frontière native.
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _context.OnClosed(PaNative.SetDevicesChangedCallback(null, IntPtr.Zero));
    }
}
