using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;
using Polyglotte.Core.Platform;

namespace Polyglotte.Platform.Windows.Audio;

/// <summary>
/// Baisse Discord dans le mélangeur de volume de Windows (volume de chacune de ses sessions, sur toutes les sorties)
/// et le restaure : passes de <see cref="OriginalVolumeController"/> sur le pool, sérialisées. Les sessions sont relues
/// toutes les secondes tant qu'il reste quelque chose à faire (baisse demandée, session baissée, périphérique à réparer
/// après un arrêt brutal) : Discord en crée de nouvelles en rejoignant un salon vocal, et revient baissé par Windows
/// s'il a été relancé pendant une baisse. Un réglage changé pendant une passe est appliqué juste après.
/// </summary>
internal sealed class DiscordSessionVolume : IDisposable
{
    /// <summary>
    /// La capture « process loopback » reçoit-elle Discord après son volume de session ? Hypothèse retenue (voir le
    /// rapport de la tâche 19 : la mesure n'a pas pu être faite, le câble de test était occupé) : oui, comme la capture
    /// d'application d'OBS, qui suit le mélangeur. La capture est donc compensée (gain 1/facteur, garde-fou
    /// <see cref="CompensationClipGuard"/>) et le facteur a un plancher de 5 %. L'autotest
    /// <c>--selftest --discord-volume</c> mesure l'écart sur Discord en appel.
    /// </summary>
    public const bool CaptureFollowsSessionVolume = true;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private readonly OriginalVolumeController _controller;
    private readonly object _gate = new();
    private readonly Timer _timer;
    private bool _disposed;

    /// <param name="pending">Baisses laissées par une exécution précédente : réparées dès que Discord est trouvé.</param>
    /// <param name="writeRestore">Enregistre le journal (appelé sur le pool, avant d'appliquer une baisse).</param>
    public DiscordSessionVolume(Func<IReadOnlyList<ProcInfo>> lister, AppVolumeRestore? pending, Action<AppVolumeRestore?> writeRestore)
    {
        _controller = new OriginalVolumeController(new DiscordAudioSessions.Source(lister), pending, j =>
        {
            try { writeRestore(j); }
            catch (Exception e) { WindowsDiagnostics.Warn($"Volume de Discord : enregistrement impossible : {e.Message}"); }
        }, CaptureFollowsSessionVolume);
        _timer = new Timer(_ => Refresh(), null, Timeout.Infinite, Timeout.Infinite);
        if (pending is not null) _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan); // réparer même à 100 %
    }

    /// <summary>Facteur demandé (1 : inchangé). Tout thread.</summary>
    public float Factor => _controller.Factor;

    /// <summary>Gain que la capture applique, d'après ce qui a vraiment été appliqué à Discord. Tout thread.</summary>
    public float CaptureGain => _controller.CaptureGain;

    /// <summary>
    /// Réglage « Voix originales » (0..1). Non bloquant, sans verrou (thread de l'interface) : appliqué sur le pool.
    /// </summary>
    public void SetVolume(float volume)
    {
        _controller.SetVolume(volume);
        try { _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan); }
        catch (ObjectDisposedException) { /* libéré : Discord est déjà restauré */ }
    }

    /// <summary>Passe immédiate, sur le thread appelant (autotest). Faux si elle a échoué.</summary>
    public bool RefreshNow(out string? error)
    {
        lock (_gate)
        {
            error = _disposed ? "libéré" : _controller.Pass();
            return error is null;
        }
    }

    private void Refresh()
    {
        lock (_gate)
        {
            if (_disposed) return;
            if (_controller.Pass() is { } error) WindowsDiagnostics.Warn($"Volume de Discord : {error}");
            // Réglage changé pendant la passe : on repasse aussitôt (sinon la passe suivante l'appliquera dans 1 s).
            var next = _controller.Dirty ? TimeSpan.Zero
                : _controller.NeedsPass ? RefreshInterval
                : Timeout.InfiniteTimeSpan;
            _timer.Change(next, Timeout.InfiniteTimeSpan);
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
            _controller.SetVolume(1f);
            if (_controller.NeedsPass && _controller.Pass() is { } error)
                WindowsDiagnostics.Warn($"Volume de Discord : restauration incomplète : {error}");
        }
    }

    /// <summary>
    /// Réparation au démarrage (baisses laissées par un arrêt brutal) : chaque périphérique où une session de Discord
    /// est vue est réparé. Renvoie ce qui reste à réparer (null : rien). Ne lève pas.
    /// </summary>
    public static AppVolumeRestore? RepairAfterCrash(Func<IReadOnlyList<ProcInfo>> lister, AppVolumeRestore pending)
    {
        try
        {
            using var snapshot = DiscordAudioSessions.Take(lister);
            var sessions = new AppSessionVolumes(pending);
            if (!snapshot.Apply(sessions.Restore(snapshot.Sessions))) return pending; // à refaire en entier
            return sessions.Journal;
        }
        catch (Exception e)
        {
            WindowsDiagnostics.Warn($"Volume de Discord : réparation au démarrage impossible : {e.Message}");
            return pending;
        }
    }
}
