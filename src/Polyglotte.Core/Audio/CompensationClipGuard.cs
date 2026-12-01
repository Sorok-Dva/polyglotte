namespace Polyglotte.Core.Audio;

/// <summary>
/// Garde-fou de la compensation de la capture de Discord (<see cref="OriginalVoices.CompensationGain"/>) : si plus de
/// 1 % des échantillons d'une seconde sont écrêtés, le gain est divisé par deux (repli progressif, jusqu'à 1) et un
/// avertissement est émis une fois. Cas visé : la capture ne suivait pas le volume de Discord, la compensation
/// enverrait alors à la traduction une voix saturée. Le repli dure le temps de la capture. Thread de capture seulement.
/// </summary>
public sealed class CompensationClipGuard
{
    /// <summary>Part d'échantillons écrêtés tolérée sur une seconde.</summary>
    public const double MaxClippedRatio = 0.01;

    private readonly int _samplesPerSecond;
    private readonly Action<string>? _warn;
    private long _window;
    private long _clipped;
    private bool _warned;

    /// <param name="samplesPerSecond">Échantillons par seconde, tous canaux confondus.</param>
    /// <param name="warn">Avertissement (une fois), en français.</param>
    public CompensationClipGuard(int samplesPerSecond, Action<string>? warn = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samplesPerSecond, 1);
        _samplesPerSecond = samplesPerSecond;
        _warn = warn;
    }

    /// <summary>Nombre de divisions par deux déjà faites.</summary>
    public int BackOffs { get; private set; }

    /// <summary>Gain réellement appliqué pour un gain de compensation demandé.</summary>
    public float Effective(float gain) => gain <= 1f ? gain : Math.Max(1f, gain / MathF.Pow(2, BackOffs));

    /// <summary>Applique le gain (après repli), écrête à ±1 et mesure l'écrêtage par seconde.</summary>
    public void Process(Span<float> samples, float gain)
    {
        var effective = Effective(gain);
        if (effective == 1f) return;
        _clipped += OriginalVoices.ApplyGain(samples, effective);
        _window += samples.Length;
        if (_window < _samplesPerSecond) return;
        if (_clipped > MaxClippedRatio * _window && effective > 1f)
        {
            BackOffs++;
            if (!_warned)
            {
                _warned = true;
                _warn?.Invoke(
                    $"Capture de Discord : {100.0 * _clipped / _window:0.#} % d'échantillons écrêtés par la compensation " +
                    $"(gain ×{effective:0.#}) : la capture ne suit peut-être pas le volume de Discord. Gain divisé par deux " +
                    "à chaque seconde saturée (jusqu'à ×1). Vérifier avec « Polyglotte.exe --selftest --discord-volume ».");
            }
        }
        _window = 0;
        _clipped = 0;
    }
}
