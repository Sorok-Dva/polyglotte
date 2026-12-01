using Polyglotte.Core.Config;

namespace Polyglotte.Core.Audio;

/// <summary>
/// Volume des voix originales de Discord (réglage « Voix originales ») : facteur appliqué au volume d'origine de ses
/// sessions et compensation de la capture.
/// </summary>
/// <remarks>
/// Si la capture de Discord suit le volume de ses sessions (<c>compensated</c>), la traduction recevrait une voix
/// baissée : la capture est alors multipliée par l'inverse du facteur. Le facteur ne descend pas sous
/// <see cref="MinCompensatedFactor"/> (5 %) : au-delà d'un gain de 20, la capture ne serait plus que du bruit
/// amplifié. « 0 % » laisse donc Discord à 5 % de son volume. Sans compensation, 0 % coupe Discord.
/// </remarks>
public static class OriginalVoices
{
    /// <summary>Plancher du facteur quand la capture est compensée (gain maximal : 20).</summary>
    public const float MinCompensatedFactor = 0.05f;

    /// <summary>Écart en dessous duquel deux volumes de session sont tenus pour égaux.</summary>
    public const float Tolerance = 0.005f;

    /// <summary>Réglage ramené sur 0..1 ; une valeur non finie vaut 1 (inchangé).</summary>
    public static float Normalize(float volume) =>
        float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1f) : 1f;

    /// <summary>Facteur appliqué au volume d'origine des sessions de Discord pour ce réglage.</summary>
    public static float Factor(float slider, bool compensated)
    {
        var v = Normalize(slider);
        return compensated ? Math.Max(v, MinCompensatedFactor) : v;
    }

    /// <summary>Gain à appliquer à la capture pour retrouver le niveau d'avant la baisse (1 sans compensation).</summary>
    public static float CompensationGain(float factor, bool compensated) =>
        compensated ? 1f / Math.Max(Normalize(factor), MinCompensatedFactor) : 1f;

    /// <summary>
    /// Multiplie les échantillons (float, pleine échelle ±1) par <paramref name="gain"/>, écrêtés à ±1. Renvoie le
    /// nombre d'échantillons écrêtés.
    /// </summary>
    public static int ApplyGain(Span<float> samples, float gain)
    {
        if (gain == 1f) return 0;
        var clipped = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var v = samples[i] * gain;
            if (v > 1f) { v = 1f; clipped++; }
            else if (v < -1f) { v = -1f; clipped++; }
            samples[i] = v;
        }
        return clipped;
    }

    /// <summary>
    /// Volume d'origine d'une session vue pour la première fois : celui retenu pour son périphérique
    /// (<paramref name="journal"/>) si la session est encore au volume que Polyglotte avait appliqué (baisse non
    /// restaurée), sinon son volume actuel.
    /// </summary>
    public static float OriginalFor(float current, AppVolumeEntry? journal) =>
        journal is { } j && Same(current, j.Applied) ? j.Original : current;

    /// <summary>Deux volumes égaux à <see cref="Tolerance"/> près.</summary>
    public static bool Same(float a, float b) => Math.Abs(a - b) <= Tolerance;
}
