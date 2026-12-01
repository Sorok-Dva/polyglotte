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
/// Windows retient le volume d'une application d'un lancement à l'autre : une session disparue pendant la baisse
/// (Discord fermé) reviendra baissée. Son périphérique reste « à réparer » et <see cref="Journal"/> reste non nul
/// tant qu'une nouvelle session de ce périphérique n'a pas été restaurée. Une session réglée à la main entre-temps
/// (volume différent de celui appliqué) est laissée telle quelle à la restauration. Non thread-safe.
/// </remarks>
public sealed class AppSessionVolumes
{
    private readonly Dictionary<string, Tracked> _tracked = new(StringComparer.Ordinal);
    private readonly HashSet<string> _devicesToRepair = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();

    /// <param name="pending">Baisse non restaurée d'une exécution précédente (arrêt brutal), ou null.</param>
    public AppSessionVolumes(AppVolumeRestore? pending) => Journal = pending;

    /// <summary>À enregistrer pour réparer après un arrêt brutal ; null quand rien n'est (ou ne reste) baissé.</summary>
    public AppVolumeRestore? Journal { get; private set; }

    /// <summary>Une session est baissée, ou un périphérique attend qu'une session y soit restaurée.</summary>
    public bool IsLowered => _tracked.Count > 0 || _devicesToRepair.Count > 0;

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
                t = new Tracked(s.Device, OriginalVoices.OriginalFor(s.Volume, Journal));
                _tracked[s.Key] = t;
                _order.Add(s.Key);
            }
            t.Applied = t.Original * factor;
            _devicesToRepair.Remove(s.Device);
            if (!OriginalVoices.Same(s.Volume, t.Applied)) changes.Add(new VolumeChange(s.Key, t.Applied));
        }
        ForgetMissing(seen);
        // Sans session présente (Discord fermé), le journal garde le volume que Windows a retenu.
        if (_order.Count > 0)
        {
            var first = _tracked[_order[0]];
            Journal = new AppVolumeRestore(first.Original, first.Applied);
        }
        return changes;
    }

    /// <summary>Rend leur volume d'origine aux sessions présentes que Polyglotte avait baissées.</summary>
    public IReadOnlyList<VolumeChange> Restore(IReadOnlyList<AppSession> sessions)
    {
        var changes = new List<VolumeChange>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in sessions)
        {
            seen.Add(s.Key);
            if (_tracked.TryGetValue(s.Key, out var t))
            {
                if (OriginalVoices.Same(s.Volume, t.Applied) && !OriginalVoices.Same(s.Volume, t.Original))
                    changes.Add(new VolumeChange(s.Key, t.Original));
                _devicesToRepair.Remove(s.Device);
            }
            else if (Journal is { } j && OriginalVoices.Same(s.Volume, j.Applied) && !OriginalVoices.Same(j.Applied, j.Original))
            {
                changes.Add(new VolumeChange(s.Key, j.Original));
                _devicesToRepair.Remove(s.Device);
            }
        }
        ForgetMissing(seen);
        _tracked.Clear();
        _order.Clear();
        if (_devicesToRepair.Count == 0) Journal = null;
        return changes;
    }

    // Sessions suivies qui ont disparu : leur périphérique est à réparer (Windows y a retenu le volume baissé).
    private void ForgetMissing(HashSet<string> seen)
    {
        foreach (var key in _order.Where(k => !seen.Contains(k)).ToList())
        {
            _devicesToRepair.Add(_tracked[key].Device);
            _tracked.Remove(key);
            _order.Remove(key);
        }
    }

    private sealed class Tracked(string device, float original)
    {
        public string Device { get; } = device;
        public float Original { get; } = original;
        public float Applied { get; set; } = original;
    }
}
