using Polyglotte.Core.Modes;
using Polyglotte.Core.Ui;

namespace Polyglotte.Core.Tests.Ui;

public class ModeSegmentsTests
{
    [Theory]
    [InlineData(VoiceMode.Translate)]
    [InlineData(VoiceMode.Direct)]
    public void Normal_OnlyEffectiveIsOn_HintsAreDefault(VoiceMode mode)
    {
        var s = ModeSegments.Describe(mode, mode);
        foreach (var m in Enum.GetValues<VoiceMode>())
        {
            Assert.Equal(m == mode, s[m].On);
            Assert.Equal(SegmentHint.Default, s[m].Hint);
        }
    }

    [Fact]
    public void Muted_MuteIsOn_WithSilencedHint()
    {
        var s = ModeSegments.Describe(VoiceMode.Mute, VoiceMode.Mute);
        Assert.True(s[VoiceMode.Mute].On);
        Assert.Equal(SegmentHint.Silenced, s[VoiceMode.Mute].Hint);
        Assert.False(s[VoiceMode.Translate].On);
        Assert.Equal(SegmentHint.Default, s[VoiceMode.Translate].Hint);
        Assert.Equal(SegmentHint.Default, s[VoiceMode.Direct].Hint);
    }

    [Fact]
    public void Fallback_EffectiveIsOnAndActive_RequestedIsMarkedRequested()
    {
        var s = ModeSegments.Describe(VoiceMode.Translate, VoiceMode.Direct);
        Assert.True(s[VoiceMode.Direct].On);
        Assert.Equal(SegmentHint.Active, s[VoiceMode.Direct].Hint);
        Assert.False(s[VoiceMode.Translate].On);
        Assert.Equal(SegmentHint.Requested, s[VoiceMode.Translate].Hint);
        Assert.False(s[VoiceMode.Mute].On);
        Assert.Equal(SegmentHint.Default, s[VoiceMode.Mute].Hint);
    }

    [Theory]
    [InlineData(VoiceMode.Translate, VoiceMode.Direct, true)]
    [InlineData(VoiceMode.Translate, VoiceMode.Translate, false)]
    [InlineData(VoiceMode.Mute, VoiceMode.Mute, false)]
    public void IsFallback_WhenEffectiveDiffers(VoiceMode requested, VoiceMode effective, bool expected) =>
        Assert.Equal(expected, ModeSegments.IsFallback(requested, effective));
}
