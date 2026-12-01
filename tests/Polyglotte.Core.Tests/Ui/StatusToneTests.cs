using Polyglotte.Core.Lanes;
using Polyglotte.Core.Ui;

namespace Polyglotte.Core.Tests.Ui;

public class StatusToneTests
{
    [Theory]
    [InlineData(LaneState.Live, StatusTone.Ok)]
    [InlineData(LaneState.Connecting, StatusTone.Busy)]
    [InlineData(LaneState.Reconnecting, StatusTone.Busy)]
    [InlineData(LaneState.Failed, StatusTone.Error)]
    [InlineData(LaneState.Idle, StatusTone.Idle)]
    [InlineData(LaneState.Off, StatusTone.Idle)]
    public void Lane_MapsToTone(LaneState state, StatusTone tone) => Assert.Equal(tone, StatusTones.ForLane(state));

    [Fact]
    public void EveryLaneState_HasATone()
    {
        foreach (var state in Enum.GetValues<LaneState>()) _ = StatusTones.ForLane(state);
    }

    [Fact]
    public void Inbound_Disabled()
    {
        var s = StatusTones.Inbound(enabled: false, LaneState.Off, discordAttached: false);
        Assert.Equal(("Main.Discord.Disabled", StatusTone.Idle), (s.Key, s.Tone));
    }

    [Theory]
    [InlineData(LaneState.Connecting)]
    [InlineData(LaneState.Reconnecting)]
    [InlineData(LaneState.Failed)]
    public void Inbound_LaneProblemOrTransition_ShowsLaneState(LaneState state)
    {
        var s = StatusTones.Inbound(enabled: true, state, discordAttached: true);
        Assert.Equal(LaneStatusKeys.Label(state), s.Key);
        Assert.Equal(StatusTones.ForLane(state), s.Tone);
    }

    [Theory]
    [InlineData(LaneState.Idle)]
    [InlineData(LaneState.Live)]
    public void Inbound_Healthy_ShowsDiscordDetection(LaneState state)
    {
        Assert.Equal(("Main.Discord.Attached", StatusTone.Ok),
            Tuple(StatusTones.Inbound(enabled: true, state, discordAttached: true)));
        Assert.Equal(("Main.Discord.NotAttached", StatusTone.Busy),
            Tuple(StatusTones.Inbound(enabled: true, state, discordAttached: false)));
    }

    private static (string, StatusTone) Tuple(StatusText s) => (s.Key, s.Tone);
}
