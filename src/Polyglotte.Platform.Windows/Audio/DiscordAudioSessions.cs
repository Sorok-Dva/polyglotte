using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Polyglotte.Core.Audio;
using Polyglotte.Core.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>
/// Instantané des sessions audio de Discord sur toutes les sorties actives (ce que montre le mélangeur de volume de
/// Windows), avec de quoi changer leur volume. Seules les sessions dont le processus est un processus Discord
/// (<see cref="DiscordProcessLocator.DiscordPids"/>) en font partie : jamais le jeu ni la session des sons système,
/// jamais le volume général d'un périphérique. Thread MTA (pool) ; à libérer après usage.
/// </summary>
internal sealed class DiscordAudioSessions : IAppSessionSnapshot
{
    /// <summary>Source des passes de <see cref="OriginalVolumeController"/>.</summary>
    public sealed class Source(Func<IReadOnlyList<ProcInfo>> lister) : IAppSessionSource
    {
        public IAppSessionSnapshot Take() => DiscordAudioSessions.Take(lister);
    }

    private readonly List<IDisposable> _owned = new();
    private readonly Dictionary<string, SimpleAudioVolume> _volumes = new(StringComparer.Ordinal);

    private DiscordAudioSessions() { }

    private readonly List<AppSession> _sessions = new();

    public IReadOnlyList<AppSession> Sessions => _sessions;

    /// <summary>Pour l'autotest : périphérique, PID et volume de chaque session retenue.</summary>
    public List<(string DeviceName, int Pid, float Volume)> Details { get; } = new();

    /// <summary>Ne lève pas pour un périphérique qui disparaît pendant la lecture (il est ignoré).</summary>
    public static DiscordAudioSessions Take(Func<IReadOnlyList<ProcInfo>> lister)
    {
        var result = new DiscordAudioSessions();
        var pids = DiscordProcessLocator.DiscordPids(lister()).ToHashSet();
        if (pids.Count == 0) return result;
        try
        {
            var enumerator = new MMDeviceEnumerator();
            result._owned.Add(enumerator);
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                result._owned.Add(device);
                try { result.Read(device, pids); }
                catch (COMException) { /* périphérique retiré entre-temps */ }
            }
        }
        catch
        {
            result.Dispose();
            throw;
        }
        return result;
    }

    private void Read(MMDevice device, HashSet<int> pids)
    {
        var sessions = device.AudioSessionManager.Sessions;
        var name = device.FriendlyName;
        for (var i = 0; i < sessions.Count; i++)
        {
            var session = sessions[i];
            _owned.Add(session);
            if (session.IsSystemSoundsSession) continue;
            var pid = (int)session.GetProcessID;
            if (pid == 0 || !pids.Contains(pid)) continue;
            var volume = session.SimpleAudioVolume;
            if (volume is null) continue;
            _owned.Add(volume);
            var key = device.ID + "|" + session.GetSessionInstanceIdentifier;
            var level = volume.Volume;
            _volumes[key] = volume;
            _sessions.Add(new AppSession(device.ID, key, level));
            Details.Add((name, pid, level));
        }
    }

    /// <summary>Applique les changements ; faux si l'un d'eux a été refusé.</summary>
    public bool Apply(IReadOnlyList<VolumeChange> changes)
    {
        var ok = true;
        foreach (var change in changes)
        {
            if (!_volumes.TryGetValue(change.Key, out var volume)) { ok = false; continue; }
            try { volume.Volume = Math.Clamp(change.Volume, 0f, 1f); }
            catch (COMException) { ok = false; /* session terminée entre-temps */ }
        }
        return ok;
    }

    public void Dispose()
    {
        for (var i = _owned.Count - 1; i >= 0; i--)
        {
            try { _owned[i].Dispose(); } catch { }
        }
        _owned.Clear();
        _volumes.Clear();
    }
}
