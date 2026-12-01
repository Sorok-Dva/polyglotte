namespace Polyglotte.Core.Modes;

/// <summary>Sons de notification synthétisés (sinus, mono, float -1..1). Fonction pure et déterministe.</summary>
public static class CueSynth
{
    private const double Amplitude = 0.4;
    private const double FadeSeconds = 0.010;

    public static float[] Render(Cue cue, int sampleRate)
    {
        var notes = cue switch
        {
            Cue.FallbackToDirect => new[] { (880.0, 0.20), (587.0, 0.20) },
            Cue.BackToTranslate => new[] { (587.0, 0.20), (880.0, 0.20) },
            Cue.Muted => new[] { (330.0, 0.25) },
            Cue.Unmuted => new[] { (660.0, 0.25) },
            Cue.ManualDirect => new[] { (880.0, 0.10), (587.0, 0.10) },
            Cue.ManualTranslate => new[] { (587.0, 0.10), (880.0, 0.10) },
            _ => throw new ArgumentOutOfRangeException(nameof(cue)),
        };

        var fade = (int)Math.Round(FadeSeconds * sampleRate);
        var output = new List<float>();
        foreach (var (freq, seconds) in notes)
        {
            var count = (int)Math.Round(seconds * sampleRate);
            for (var i = 0; i < count; i++)
            {
                var env = Math.Min(1.0, Math.Min((double)i / fade, (double)(count - 1 - i) / fade));
                output.Add((float)(Amplitude * env * Math.Sin(2 * Math.PI * freq * i / sampleRate)));
            }
        }
        return output.ToArray();
    }
}
