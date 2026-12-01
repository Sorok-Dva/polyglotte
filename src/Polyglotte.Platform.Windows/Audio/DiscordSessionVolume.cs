using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;
using Polyglotte.Core.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>
/// Baisse Discord dans le mélangeur de volume de Windows (volume de chacune de ses sessions, sur toutes les sorties)
/// et le restaure. Les sessions sont relues toutes les secondes tant que Discord est baissé : Discord en crée de
/// nouvelles en rejoignant un salon vocal (jusqu'à la passe suivante, la capture de cette session est sur-amplifiée,
/// écrêtée à ±1). La baisse en cours est enregistrée (<see cref="OriginalVoicesHost.WriteRestore"/>)
/// pour la restaurer au démarrage suivant après un arrêt brutal.
/// </summary>
internal sealed class DiscordSessionVolume : IDisposable
{
    /// <summary>
    /// La capture « process loopback » reçoit-elle Discord après son volume de session ? Hypothèse retenue (voir le
    /// rapport de la tâche 19 : la mesure n'a pas pu être faite, le câble de test était occupé) : oui, comme la capture
    /// d'application d'OBS, qui suit le mélangeur. La capture est donc compensée (gain 1/facteur) et le facteur a un
    /// plancher de 5 %. L'autotest <c>--selftest --discord-volume</c> mesure l'écart sur Discord en appel.
    /// </summary>
    public const bool CaptureFollowsSessionVolume = true;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly Func<IReadOnlyList<ProcInfo>> _lister;
    private readonly Action<AppVolumeRestore?> _writeRestore;
    private readonly AppSessionVolumes _sessions;
    private readonly object _gate = new();
    private readonly Timer _timer;
    private AppVolumeRestore? _written;
    private float _factor = 1f;
    private bool _disposed;

    public DiscordSessionVolume(Func<IReadOnlyList<ProcInfo>> lister, AppVolumeRestore? pending, Action<AppVolumeRestore?> writeRestore)
    {
        _lister = lister;
        _writeRestore = writeRestore;
        _sessions = new AppSessionVolumes(pending);
        _written = pending;
        _timer = new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Facteur appliqué au volume d'origine de Discord (1 : inchangé). Tout thread.</summary>
    public float Factor => Volatile.Read(ref _factor);

    /// <summary>Gain que la capture applique pour retrouver le niveau d'origine. Tout thread.</summary>
    public float CaptureGain => OriginalVoices.CompensationGain(Factor, CaptureFollowsSessionVolume);

    /// <summary>
    /// Réglage « Voix originales » (0..1). Non bloquant, sans verrou (thread de l'interface) : appliqué sur le pool. Une
    /// passe en cours ne retarde pas le nouveau réglage : le rappel déclenché ici attend la fin de la passe.
    /// </summary>
    public void SetVolume(float volume)
    {
        Volatile.Write(ref _factor, OriginalVoices.Factor(volume, CaptureFollowsSessionVolume));
        try { _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { /* libéré : Discord est déjà restauré */ }
    }

    /// <summary>Passe immédiate, sur le thread appelant (autotest). Faux si elle a échoué.</summary>
    public bool RefreshNow(out string? error)
    {
        lock (_gate)
        {
            error = _disposed ? "libéré" : Pass(Factor);
            return error is null;
        }
    }

    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            var factor = Factor;
            if (Pass(factor) is { } error) WindowsDiagnostics.Warn($"Volume de Discord : {error}");
            // Tant que Discord est (ou reste) baissé : nouvelles sessions à baisser, ou à restaurer s'il est relancé.
            var again = factor < 1f || _sessions.IsLowered;
            _timer.Change(again ? RefreshInterval : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    // Sous _gate. Renvoie le message d'erreur, ou null.
    private string? Pass(float factor)
    {
        try
        {
            if (factor >= 1f && !_sessions.IsLowered) return null;
            using var snapshot = DiscordAudioSessions.Take(_lister);
            snapshot.Apply(factor < 1f ? _sessions.Lower(snapshot.Sessions, factor) : _sessions.Restore(snapshot.Sessions));
            return null;
        }
        catch (Exception e)
        {
            return $"{e.GetType().Name} : {e.Message}";
        }
        finally
        {
            Persist();
        }
    }

    private void Persist()
    {
        var journal = _sessions.Journal;
        if (journal == _written) return;
        try
        {
            _writeRestore(journal);
            _written = journal;
        }
        catch (Exception e)
        {
            WindowsDiagnostics.Warn($"Volume de Discord : enregistrement impossible : {e.Message}");
        }
    }

    /// <summary>Restaure Discord (bloquant, ~100 ms) : hors du thread de l'interface.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer.Dispose();
            if (!_sessions.IsLowered) return;
            try
            {
                using var snapshot = DiscordAudioSessions.Take(_lister);
                snapshot.Apply(_sessions.Restore(snapshot.Sessions));
            }
            catch (Exception e)
            {
                WindowsDiagnostics.Warn($"Volume de Discord : restauration impossible : {e.Message}");
            }
            Persist();
        }
    }

    /// <summary>
    /// Réparation au démarrage (baisse laissée par un arrêt brutal). Vrai si la trace peut être effacée : Discord a été
    /// trouvé (ses sessions encore au volume baissé ont retrouvé leur volume d'origine). Ne lève pas.
    /// </summary>
    public static bool RepairAfterCrash(Func<IReadOnlyList<ProcInfo>> lister, AppVolumeRestore pending)
    {
        try
        {
            using var snapshot = DiscordAudioSessions.Take(lister);
            if (snapshot.Sessions.Count == 0) return false;
            snapshot.Apply(new AppSessionVolumes(pending).Restore(snapshot.Sessions));
            return true;
        }
        catch (Exception e)
        {
            WindowsDiagnostics.Warn($"Volume de Discord : réparation au démarrage impossible : {e.Message}");
            return false;
        }
    }
}
