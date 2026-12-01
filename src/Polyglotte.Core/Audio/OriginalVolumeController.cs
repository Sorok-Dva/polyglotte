using Polyglotte.Core.Config;

namespace Polyglotte.Core.Audio;

/// <summary>Accès aux sessions audio de l'application (Windows : mélangeur de volume).</summary>
public interface IAppSessionSource
{
    /// <summary>Sessions présentes et de quoi régler leur volume ; à libérer après la passe.</summary>
    IAppSessionSnapshot Take();
}

/// <summary>Instantané des sessions d'une passe.</summary>
public interface IAppSessionSnapshot : IDisposable
{
    IReadOnlyList<AppSession> Sessions { get; }

    /// <summary>Applique les changements ; faux si l'un d'eux a échoué (une session disparue n'est pas un échec).</summary>
    bool Apply(IReadOnlyList<VolumeChange> changes);
}

/// <summary>
/// Réglage du volume des voix originales de Discord, passe par passe (l'appelant sérialise les passes et les
/// planifie) : baisse, restauration, réparation d'une baisse laissée par un arrêt brutal.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Le journal est écrit <b>avant</b> d'appliquer une baisse (un arrêt brutal juste après reste réparable), et
/// après une restauration.</item>
/// <item><see cref="CaptureGain"/> suit ce que la dernière passe a réellement appliqué à toutes les sessions de Discord,
/// jamais le réglage demandé : 1 tant que rien n'est baissé, si une passe a échoué ou pendant une restauration.</item>
/// <item>Un réglage changé pendant une passe la rend « sale » (<see cref="Dirty"/>) : l'appelant repasse aussitôt.</item>
/// </list>
/// </remarks>
public sealed class OriginalVolumeController
{
    private readonly IAppSessionSource _source;
    private readonly Action<AppVolumeRestore?> _write;
    private readonly bool _compensated;
    private readonly AppSessionVolumes _sessions;
    private AppVolumeRestore? _written;
    private float _factor = 1f;
    private float _gain = 1f;
    private int _requested;
    private int _passed;

    /// <param name="pending">Baisses à réparer d'une exécution précédente, ou null.</param>
    /// <param name="write">Enregistre le journal (null : rien à réparer). Ne doit pas lever.</param>
    /// <param name="compensated">La capture suit le volume des sessions : gain de compensation et plancher de 5 %.</param>
    public OriginalVolumeController(IAppSessionSource source, AppVolumeRestore? pending, Action<AppVolumeRestore?> write, bool compensated)
    {
        _source = source;
        _write = write;
        _compensated = compensated;
        _sessions = new AppSessionVolumes(pending);
        _written = pending;
    }

    /// <summary>Facteur demandé (1 : volume d'origine). Tout thread.</summary>
    public float Factor => Volatile.Read(ref _factor);

    /// <summary>Gain à appliquer à la capture, d'après ce qui a été appliqué. Tout thread.</summary>
    public float CaptureGain => Volatile.Read(ref _gain);

    /// <summary>Le réglage a changé depuis le début de la dernière passe. Tout thread.</summary>
    public bool Dirty => Volatile.Read(ref _requested) != Volatile.Read(ref _passed);

    /// <summary>Des passes restent à faire : baisse demandée, session baissée ou périphérique à réparer.</summary>
    public bool NeedsPass => Dirty || Factor < 1f || _sessions.NeedsWork;

    /// <summary>Réglage « Voix originales » (0..1). Tout thread, sans verrou ; appliqué à la prochaine passe.</summary>
    public void SetVolume(float slider)
    {
        Volatile.Write(ref _factor, OriginalVoices.Factor(slider, _compensated));
        Interlocked.Increment(ref _requested);
    }

    /// <summary>Une passe (appels sérialisés par l'appelant). Ne lève pas : renvoie le message d'erreur, ou null.</summary>
    public string? Pass()
    {
        Volatile.Write(ref _passed, Volatile.Read(ref _requested));
        var factor = Factor;
        try
        {
            if (factor >= 1f && !_sessions.NeedsWork)
            {
                Volatile.Write(ref _gain, 1f);
                return null;
            }
            using var snapshot = _source.Take();
            if (factor < 1f)
            {
                var changes = _sessions.Lower(snapshot.Sessions, factor);
                Persist(); // avant d'appliquer
                var ok = snapshot.Apply(changes);
                Volatile.Write(ref _gain, ok && snapshot.Sessions.Count > 0 ? OriginalVoices.CompensationGain(factor, _compensated) : 1f);
                return ok ? null : "volume d'une session non appliqué";
            }
            Volatile.Write(ref _gain, 1f); // Discord remonte : plus de compensation
            var restored = snapshot.Apply(_sessions.Restore(snapshot.Sessions));
            Persist();
            return restored ? null : "volume d'origine d'une session non rétabli";
        }
        catch (Exception e)
        {
            Volatile.Write(ref _gain, 1f);
            return $"{e.GetType().Name} : {e.Message}";
        }
    }

    private void Persist()
    {
        var journal = _sessions.Journal;
        if (Equals(journal, _written)) return;
        _write(journal);
        _written = journal;
    }
}
