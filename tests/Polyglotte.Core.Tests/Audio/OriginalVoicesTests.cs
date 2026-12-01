using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Audio;

/// <summary>Volume des voix originales de Discord : facteur appliqué, plancher, compensation de la capture.</summary>
public class OriginalVoicesTests
{
    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(1.5f, 1f)]
    [InlineData(-0.2f, 0f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(float.PositiveInfinity, 1f)]
    public void Normalize_ClampsAndRejectsNonFinite(float value, float expected) =>
        Assert.Equal(expected, OriginalVoices.Normalize(value));

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(0.6f, 0.6f)]
    [InlineData(0.05f, 0.05f)]
    [InlineData(0.01f, 0.05f)]
    [InlineData(0f, 0.05f)]
    public void Factor_Compensated_HasAFivePercentFloor(float slider, float expected) =>
        Assert.Equal(expected, OriginalVoices.Factor(slider, compensated: true), 4);

    [Theory]
    [InlineData(1f, 1f)]
    [InlineData(0.6f, 0.6f)]
    [InlineData(0f, 0f)]
    public void Factor_NotCompensated_AllowsSilence(float slider, float expected) =>
        Assert.Equal(expected, OriginalVoices.Factor(slider, compensated: false), 4);

    [Theory]
    [InlineData(1f, true, 1f)]
    [InlineData(0.5f, true, 2f)]
    [InlineData(0.05f, true, 20f)]
    [InlineData(0f, true, 20f)] // plancher : jamais de division par zéro
    [InlineData(0.25f, false, 1f)]
    [InlineData(0f, false, 1f)]
    public void CompensationGain_IsTheInverseOfTheFactor(float factor, bool compensated, float expected) =>
        Assert.Equal(expected, OriginalVoices.CompensationGain(factor, compensated), 3);

    [Fact]
    public void ApplyGain_MultipliesClampsToFullScale_AndCountsClippedSamples()
    {
        float[] samples = [0.01f, -0.02f, 0.2f, -0.5f, 0f, 0.3f];
        Assert.Equal(2, OriginalVoices.ApplyGain(samples, 4f));
        Assert.Equal([0.04f, -0.08f, 0.8f, -1f, 0f, 1f], samples);
    }

    [Fact]
    public void ApplyGain_One_LeavesSamplesUntouched()
    {
        float[] samples = [0.3f, -1.5f];
        Assert.Equal(0, OriginalVoices.ApplyGain(samples, 1f));
        Assert.Equal([0.3f, -1.5f], samples);
    }

    [Fact]
    public void OriginalFor_NoJournal_IsTheCurrentVolume() =>
        Assert.Equal(0.7f, OriginalVoices.OriginalFor(0.7f, null));

    [Fact]
    public void OriginalFor_SessionStillAtTheVolumeWeApplied_IsTheJournaledOriginal() =>
        Assert.Equal(0.9f, OriginalVoices.OriginalFor(0.3f, new AppVolumeEntry("d", 0.9f, 0.3f)));

    [Fact]
    public void OriginalFor_SessionChangedSince_IsKeptAsIs() =>
        Assert.Equal(0.6f, OriginalVoices.OriginalFor(0.6f, new AppVolumeEntry("d", 1f, 0.3f)));
}
