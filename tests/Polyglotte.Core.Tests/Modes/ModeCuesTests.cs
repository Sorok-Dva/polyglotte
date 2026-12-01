using Polyglotte.Core.Modes;

namespace Polyglotte.Core.Tests.Modes;

public class ModeCuesTests
{
    [Theory]
    [InlineData(VoiceMode.Translate, VoiceMode.Mute, Cue.Muted)]
    [InlineData(VoiceMode.Direct, VoiceMode.Mute, Cue.Muted)]
    [InlineData(VoiceMode.Translate, VoiceMode.Direct, Cue.ManualDirect)]
    [InlineData(VoiceMode.Mute, VoiceMode.Direct, Cue.ManualDirect)]
    [InlineData(VoiceMode.Direct, VoiceMode.Translate, Cue.ManualTranslate)]
    [InlineData(VoiceMode.Mute, VoiceMode.Translate, Cue.Unmuted)]
    public void For_Change_GivesManualCue(VoiceMode from, VoiceMode to, Cue expected) =>
        Assert.Equal(expected, ModeCues.For(from, to));

    [Theory]
    [InlineData(VoiceMode.Translate)]
    [InlineData(VoiceMode.Direct)]
    [InlineData(VoiceMode.Mute)]
    public void For_NoChange_IsNull(VoiceMode mode) => Assert.Null(ModeCues.For(mode, mode));
}
