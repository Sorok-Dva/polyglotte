using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>Catalogue des périphériques audio actifs (capture + rendu) avec notification de changement.</summary>
public sealed class WindowsDeviceCatalog : IAudioDeviceCatalog, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private readonly Notifier _notifier;
    private int _disposed;

    public WindowsDeviceCatalog()
    {
        _notifier = new Notifier(this);
        _enumerator.RegisterEndpointNotificationCallback(_notifier);
    }

    /// <summary>Levé sur un thread d'arrière-plan quand un périphérique apparaît, disparaît ou change d'état.</summary>
    public event Action? DevicesChanged;

    public IReadOnlyList<AudioDeviceInfo> List()
    {
        var result = new List<AudioDeviceInfo>();
        foreach (var flow in new[] { DataFlow.Capture, DataFlow.Render })
        {
            foreach (var d in _enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active))
            {
                using (d) result.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, flow == DataFlow.Capture));
            }
        }
        return result;
    }

    /// <summary>
    /// Périphériques par défaut de Windows (rôles Console et Multimédia) pour un sens ; null pour un rôle sans
    /// périphérique par défaut.
    /// </summary>
    public IReadOnlyList<AudioDeviceInfo?> Defaults(bool capture) => DefaultsFor(capture, Role.Console, Role.Multimedia);

    /// <summary>
    /// Sorties par défaut pour le casque : le périphérique de communication (souvent le casque de jeu, quand le
    /// périphérique par défaut est une console de mixage ou des enceintes), puis le multimédia.
    /// </summary>
    public IReadOnlyList<AudioDeviceInfo?> HeadsetDefaults() => DefaultsFor(false, Role.Communications, Role.Multimedia);

    private List<AudioDeviceInfo?> DefaultsFor(bool capture, params Role[] roles)
    {
        var flow = capture ? DataFlow.Capture : DataFlow.Render;
        var result = new List<AudioDeviceInfo?>(roles.Length);
        foreach (var role in roles)
        {
            try
            {
                using var d = _enumerator.GetDefaultAudioEndpoint(flow, role);
                result.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, capture));
            }
            catch (Exception) // aucun périphérique par défaut pour ce rôle
            {
                result.Add(null);
            }
        }
        return result;
    }

    /// <summary>Ouvre un périphérique par identifiant ; l'appelant doit le libérer. Null s'il n'existe plus.</summary>
    public MMDevice? Open(string id)
    {
        try
        {
            var d = _enumerator.GetDevice(id);
            return d.State == DeviceState.Active ? d : null;
        }
        catch { return null; }
    }

    private void Raise()
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        var handler = DevicesChanged;
        if (handler is not null) Task.Run(() => { try { handler(); } catch { /* handler abonné */ } });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _enumerator.UnregisterEndpointNotificationCallback(_notifier); } catch { }
        _enumerator.Dispose();
    }

    private sealed class Notifier(WindowsDeviceCatalog owner) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) => owner.Raise();
        public void OnDeviceAdded(string pwstrDeviceId) => owner.Raise();
        public void OnDeviceRemoved(string deviceId) => owner.Raise();
        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
