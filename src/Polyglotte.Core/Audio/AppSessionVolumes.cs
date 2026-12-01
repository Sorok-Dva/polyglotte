using Polyglotte.Core.Config;

namespace Polyglotte.Core.Audio;

/// <summary>Une session audio de l'application (Windows : une par périphérique de sortie) et son volume actuel.</summary>
/// <param name="Device">Périphérique de la session (identifiant).</param>
/// <param name="Key">Identifiant unique de cette instance de session.</param>
public readonly record struct AppSession(string Device, string Key, float Volume);

/// <summary>Volume à donner à une session.</summary>
public readonly record struct VolumeChange(string Key, float Volume);

/// <summary>
/// Baisse et restauration du volume des sessions d'une application (Discord), sans accès au système : on retient le
/// volume d'origine de chaque session au premier passage, on lui applique le facteur, puis on rétablit l'origine.
/// </summary>
/// <remarks>
/// Windows retient le volume d'une application, par périphérique, d'un lancement à l'autre : une session disparue
/// pendant la baisse (Discord fermé), ou une baisse laissée par un arrêt brutal, reviendra baissée. Le périphérique
/// reste alors « à réparer » (entrée du <see cref="Journal"/>) jusqu'à ce qu'une session de Discord y soit vue : elle
/// est restaurée si elle est encore au volume appliqué, sinon laissée telle quelle (réglée autrement entre-temps).
/// Non thread-safe.
/// </remarks>
public sealed class AppSessionVolumes
{
    private readonly Dictionary<string, Tracked> _tracked = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();
    private readonly Dictionary<string, AppVolumeEntry> _pending = new(StringComparer.Ordinal);

    /// <param name="pending">Baisses non restaurées d'une exécution précédente (arrêt brutal), ou null.</param>
    public AppSessionVolumes(AppVolumeRestore? pending)
    {
        foreach (var e in pending?.Entries ?? []) _pending[e.Device] = e;
    }

    /// <summary>Une session est baissée, ou un périphérique attend d'être réparé : des passes restent à faire.</summary>
    public bool NeedsWork => _tracked.Count > 0 || _pending.Count > 0;

    /// <summary>À enregistrer pour réparer après un arrêt brutal (une entrée par périphérique) ; null si rien.</summary>
    public AppVolumeRestore? Journal
    {
        get
        {
            var byDevice = new SortedDictionary<string, AppVolumeEntry>(StringComparer.Ordinal);
            foreach (var key in _order)
            {
                var t = _tracked[key];
                byDevice.TryAdd(t.Device, new AppVolumeEntry(t.Device, t.Original, t.Applied));
            }
            foreach (var (device, entry) in _pending) byDevice.TryAdd(device, entry);
            return byDevice.Count == 0 ? null : new AppVolumeRestore(byDevice.Values.ToList());
        }
    }

    /// <summary>Applique <paramref name="factor"/> au volume d'origine de chaque session présente.</summary>
    public IReadOnlyList<VolumeChange> Lower(IReadOnlyList<AppSession> sessions, float factor)
    {
        factor = OriginalVoices.Normalize(factor);
        var changes = new List<VolumeChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in sessions)
        {
            seen.Add(s.Key);
            if (!_tracked.TryGetValue(s.Key, out var t))
            {
                t = new Tracked(s.Device, OriginalVoices.OriginalFor(s.Volume, _pending.GetValueOrDefault(s.Device)));
                _tracked[s.Key] = t;
                _order.Add(s.Key);
            }
            t.Applied = t.Original * factor;
            if (!OriginalVoices.Same(s.Volume, t.Applied)) changes.Add(new VolumeChange(s.Key, t.Applied));
        }
        // Une session suivie sur le périphérique remplace son entrée à réparer.
        foreach (var s in sessions) _pending.Remove(s.Device);
        ForgetMissing(seen, seenDevices: null);
        return changes;
    }

    /// <summary>Rend leur volume d'origine aux sessions présentes que Polyglotte avait baissées.</summary>
    public IReadOnlyList<VolumeChange> Restore(IReadOnlyList<AppSession> sessions)
    {
        var changes = new List<VolumeChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var seenDevices = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in sessions)
        {
            seen.Add(s.Key);
            seenDevices.Add(s.Device);
            var (original, applied) = _tracked.TryGetValue(s.Key, out var t) ? (t.Original, t.Applied)
                : _pending.TryGetValue(s.Device, out var e) ? (e.Original, e.Applied)
                : (float.NaN, float.NaN);
            if (float.IsNaN(original)) continue;
            if (OriginalVoices.Same(s.Volume, applied) && !OriginalVoices.Same(s.Volume, original))
                changes.Add(new VolumeChange(s.Key, original));
        }
        foreach (var device in seenDevices) _pending.Remove(device);
        ForgetMissing(seen, seenDevices);
        _tracked.Clear();
        _order.Clear();
        return changes;
    }

    // Sessions suivies qui ont disparu : leur périphérique est à réparer (Windows y a retenu le volume baissé), sauf si
    // une autre session de Discord y est présente (Lower : encore suivie ; Restore : restaurée).
    private void ForgetMissing(HashSet<string> seen, HashSet<string>? seenDevices)
    {
        foreach (var key in _order.Where(k => !seen.Contains(k)).ToList())
        {
            var t = _tracked[key];
            _tracked.Remove(key);
            _order.Remove(key);
            var covered = seenDevices?.Contains(t.Device) ?? _tracked.Values.Any(x => x.Device == t.Device);
            if (!covered) _pending.TryAdd(t.Device, new AppVolumeEntry(t.Device, t.Original, t.Applied));
        }
    }

    private sealed class Tracked(string device, float original)
    {
        public string Device { get; } = device;
        public float Original { get; } = original;
        public float Applied { get; set; } = original;
    }
}
