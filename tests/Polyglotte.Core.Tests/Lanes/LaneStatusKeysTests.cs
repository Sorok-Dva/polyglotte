using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Tests.Lanes;

public class LaneStatusKeysTests
{
    [Theory]
    [InlineData(LaneState.Off, "Lane.State.Off")]
    [InlineData(LaneState.Idle, "Lane.State.Idle")]
    [InlineData(LaneState.Connecting, "Lane.State.Connecting")]
    [InlineData(LaneState.Live, "Lane.State.Live")]
    [InlineData(LaneState.Reconnecting, "Lane.State.Reconnecting")]
    [InlineData(LaneState.Failed, "Lane.State.Failed")]
    public void Label_IsStableKey(LaneState state, string expected) =>
        Assert.Equal(expected, LaneStatusKeys.Label(state));

    [Theory]
    [InlineData(LaneState.Failed, LaneStatusKeys.KeyRefused)]
    [InlineData(LaneState.Reconnecting, LaneStatusKeys.Unreachable)]
    [InlineData(LaneState.Connecting, LaneStatusKeys.Unreachable)] // bloquée en connexion au-delà du délai
    public void FallbackReason_WhenUnhealthy(LaneState state, string expected) =>
        Assert.Equal(expected, LaneStatusKeys.FallbackReason(state, healthy: false));

    [Fact]
    public void InternalFailure_HasItsOwnKeys()
    {
        Assert.Equal(LaneStatusKeys.FailedInternalLabel, LaneStatusKeys.Label(LaneState.Failed, LaneFailureKind.Internal));
        Assert.Equal("Lane.State.Failed", LaneStatusKeys.Label(LaneState.Failed, LaneFailureKind.AuthRejected));
        Assert.Equal(LaneStatusKeys.InternalError, LaneStatusKeys.FallbackReason(LaneState.Failed, false, LaneFailureKind.Internal));
        Assert.Equal(LaneStatusKeys.KeyRefused, LaneStatusKeys.FallbackReason(LaneState.Failed, false, LaneFailureKind.AuthRejected));
    }

    [Theory]
    [InlineData(LaneState.Off)]
    [InlineData(LaneState.Idle)]
    [InlineData(LaneState.Connecting)]
    [InlineData(LaneState.Live)]
    public void FallbackReason_NullWhenHealthy(LaneState state) =>
        Assert.Null(LaneStatusKeys.FallbackReason(state, healthy: true));
}
