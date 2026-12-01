using Polyglotte.Core.Modes;

namespace Polyglotte.Core.Tests.Modes;

public class CueSynthTests
{
    private const int Rate = 48000;

    [Fact]
    public void CueSynth_AllCuesBoundedAndDistinct()
    {
        foreach (var cue in Enum.GetValues<Cue>())
        {
            var s = CueSynth.Render(cue, Rate);
            Assert.NotEmpty(s);
            Assert.True(s.Length <= 0.6 * Rate, $"{cue} trop long");
            Assert.True(s.Max(Math.Abs) <= 0.5f, $"{cue} trop fort");
            Assert.True(s.Max(Math.Abs) > 0.1f, $"{cue} trop faible");
        }
        Assert.NotEqual(CueSynth.Render(Cue.FallbackToDirect, Rate), CueSynth.Render(Cue.BackToTranslate, Rate));
        Assert.NotEqual(CueSynth.Render(Cue.Muted, Rate), CueSynth.Render(Cue.Unmuted, Rate));
    }

    [Fact]
    public void CueSynth_HasFadesAndNoDiscontinuities_AndIsDeterministic()
    {
        var two = (int)(0.002 * Rate);
        var ten = (int)(0.010 * Rate);
        foreach (var cue in Enum.GetValues<Cue>())
        {
            var s = CueSynth.Render(cue, Rate);
            var peak = s.Max(Math.Abs);
            Assert.True(s.Take(two).Max(Math.Abs) < 0.25f * peak, $"{cue} début sans fondu");
            Assert.True(s.Skip(s.Length - two).Max(Math.Abs) < 0.25f * peak, $"{cue} fin sans fondu");
            Assert.True(s.Skip(ten).Take(s.Length - 2 * ten).Max(Math.Abs) >= 0.95f * peak);
            var maxStep = Enumerable.Range(0, s.Length - 1).Max(i => Math.Abs(s[i + 1] - s[i]));
            Assert.True(maxStep < 0.1f, $"{cue} discontinuité {maxStep}");
            Assert.Equal(s, CueSynth.Render(cue, Rate));
        }
    }

    // Estimation de fréquence par comptage des passages par zéro montants.
    private static double Freq(float[] s, int from, int to)
    {
        var crossings = 0;
        for (var i = from + 1; i < to; i++) if (s[i - 1] < 0 && s[i] >= 0) crossings++;
        return crossings / ((to - from) / (double)Rate);
    }

    [Theory]
    [InlineData(Cue.FallbackToDirect, 880.0, 587.0)]
    [InlineData(Cue.BackToTranslate, 587.0, 880.0)]
    [InlineData(Cue.ManualDirect, 880.0, 587.0)]
    [InlineData(Cue.ManualTranslate, 587.0, 880.0)]
    public void CueSynth_TwoNotes_FrequenciesAndOrder(Cue cue, double f1, double f2)
    {
        var s = CueSynth.Render(cue, Rate);
        var half = s.Length / 2;
        var q = (int)(0.01 * Rate);
        Assert.InRange(Freq(s, q, half - q), f1 * 0.97, f1 * 1.03);
        Assert.InRange(Freq(s, half + q, s.Length - q), f2 * 0.97, f2 * 1.03);
    }

    [Theory]
    [InlineData(Cue.Muted, 330.0)]
    [InlineData(Cue.Unmuted, 660.0)]
    public void CueSynth_SingleNote_Frequency(Cue cue, double f)
    {
        var s = CueSynth.Render(cue, Rate);
        var q = (int)(0.01 * Rate);
        Assert.InRange(Freq(s, q, s.Length - q), f * 0.97, f * 1.03);
    }

    [Fact]
    public void CueSynth_ManualCuesAreHalfDuration()
    {
        Assert.Equal(CueSynth.Render(Cue.FallbackToDirect, Rate).Length / 2, CueSynth.Render(Cue.ManualDirect, Rate).Length);
        Assert.Equal(CueSynth.Render(Cue.BackToTranslate, Rate).Length / 2, CueSynth.Render(Cue.ManualTranslate, Rate).Length);
    }
}
