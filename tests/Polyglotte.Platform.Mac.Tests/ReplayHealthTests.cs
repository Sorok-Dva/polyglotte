using Polyglotte.Platform.Mac.Audio;

namespace Polyglotte.Platform.Mac.Tests;

/// <summary>
/// Relecture des voix originales (macOS) : Discord n'est coupé que si la relecture joue ; si elle tombe pendant que
/// Discord est coupé, il est rétabli au plus tard après 1 s de grâce ; nouvel essai d'ouverture après 2 s.
/// </summary>
public class ReplayHealthTests
{
    private static readonly DateTime T0 = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(double seconds) => T0.AddSeconds(seconds);

    [Fact]
    public void Initially_NotPlaying_NeverMuted_CanOpen()
    {
        var h = new ReplayHealth();
        Assert.False(h.Playing);
        Assert.False(h.MuteAllowed(tapMuted: false, T0));
        Assert.False(h.MuteAllowed(tapMuted: true, T0));
        Assert.True(h.CanTryOpen(T0));
        Assert.Null(h.GraceRemaining(T0));
    }

    [Fact]
    public void Playing_AllowsMuting()
    {
        var h = new ReplayHealth();
        h.Started();
        Assert.True(h.MuteAllowed(tapMuted: false, T0));
        Assert.True(h.MuteAllowed(tapMuted: true, T0));
        Assert.False(h.CanTryOpen(T0)); // déjà ouverte
    }

    [Fact]
    public void FailureWhileMuted_KeepsTheMuteForTheGraceOnly()
    {
        var h = new ReplayHealth();
        h.Started();
        h.Failed(At(10));
        Assert.True(h.MuteAllowed(tapMuted: true, At(10.5)));
        Assert.Equal(TimeSpan.FromSeconds(0.5), h.GraceRemaining(At(10.5)));
        Assert.False(h.MuteAllowed(tapMuted: true, At(11))); // grâce écoulée : Discord est rétabli
        Assert.Null(h.GraceRemaining(At(11)));
        Assert.False(h.MuteAllowed(tapMuted: false, At(10.5))); // jamais de nouvelle coupure sans relecture
    }

    [Fact]
    public void Failure_BacksOffBeforeTheNextOpen()
    {
        var h = new ReplayHealth();
        h.Failed(At(0));
        Assert.False(h.CanTryOpen(At(1.9)));
        Assert.True(h.CanTryOpen(At(2)));
    }

    [Fact]
    public void RecoveryWithinTheGrace_KeepsDiscordMuted()
    {
        var h = new ReplayHealth();
        h.Started();
        h.Failed(At(0));
        h.Started();
        Assert.True(h.MuteAllowed(tapMuted: true, At(5)));
        Assert.Null(h.GraceRemaining(At(5)));
    }

    [Fact]
    public void RepeatedFailures_DoNotExtendTheGrace()
    {
        var h = new ReplayHealth();
        h.Started();
        h.Failed(At(0));
        h.Failed(At(0.8)); // nouvel essai raté pendant la grâce
        Assert.False(h.MuteAllowed(tapMuted: true, At(1)));
    }

    [Fact]
    public void Stopped_IsNotAFailure()
    {
        var h = new ReplayHealth();
        h.Failed(At(0));
        h.Stopped();
        Assert.True(h.CanTryOpen(At(0.1)));
        Assert.False(h.MuteAllowed(tapMuted: true, At(0.1)));
        Assert.Null(h.GraceRemaining(At(0.1)));
    }
}
