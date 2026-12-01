using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Audio;

/// <summary>
/// Passes de réglage du volume de Discord, sur une source de sessions factice : journal écrit avant d'appliquer une
/// baisse, gain de compensation publié d'après ce qui a vraiment été appliqué, réglage changé pendant une passe,
/// réparation d'une baisse laissée par un arrêt brutal.
/// </summary>
public class OriginalVolumeControllerTests
{
    private sealed class FakeSource : IAppSessionSource
    {
        public List<AppSession> Sessions { get; } = new();
        public List<string> Log { get; } = new();
        public bool FailApply { get; set; }
        public Action? DuringTake { get; set; }
        public int Takes { get; private set; }

        public IAppSessionSnapshot Take()
        {
            Takes++;
            DuringTake?.Invoke();
            return new Snapshot(this, Sessions.ToList());
        }

        private sealed class Snapshot(FakeSource owner, List<AppSession> sessions) : IAppSessionSnapshot
        {
            public IReadOnlyList<AppSession> Sessions => sessions;

            public bool Apply(IReadOnlyList<VolumeChange> changes)
            {
                foreach (var c in changes)
                {
                    owner.Log.Add(FormattableString.Invariant($"apply {c.Key} {c.Volume:0.##}"));
                    if (owner.FailApply) continue;
                    var i = owner.Sessions.FindIndex(s => s.Key == c.Key);
                    if (i >= 0) owner.Sessions[i] = owner.Sessions[i] with { Volume = c.Volume };
                }
                return !owner.FailApply;
            }

            public void Dispose() { }
        }
    }

    private readonly FakeSource _source = new();
    private readonly List<AppVolumeRestore?> _written = new();

    private OriginalVolumeController Controller(AppVolumeRestore? pending = null, bool compensated = true) =>
        new(_source, pending, j => { _written.Add(j); _source.Log.Add(j is null ? "write null" : $"write {j.Entries.Count}"); }, compensated);

    [Fact]
    public void Lower_WritesTheJournalBeforeApplying_ThenPublishesTheGain()
    {
        _source.Sessions.Add(new("casque", "a", 1f));
        var c = Controller();
        Assert.Equal(1f, c.CaptureGain);
        c.SetVolume(0.5f);
        Assert.Equal(1f, c.CaptureGain); // rien d'appliqué encore
        Assert.Null(c.Pass());
        Assert.Equal(["write 1", "apply a 0.5"], _source.Log);
        Assert.Equal(2f, c.CaptureGain);
    }

    [Fact]
    public void FailedApply_KeepsTheGainAtOne()
    {
        _source.Sessions.Add(new("casque", "a", 1f));
        _source.FailApply = true;
        var c = Controller();
        c.SetVolume(0.25f);
        Assert.NotNull(c.Pass());
        Assert.Equal(1f, c.CaptureGain);
    }

    [Fact]
    public void NoDiscordSession_GainStaysAtOne()
    {
        var c = Controller();
        c.SetVolume(0.25f);
        Assert.Null(c.Pass());
        Assert.Equal(1f, c.CaptureGain);
    }

    [Fact]
    public void NotCompensated_GainIsAlwaysOne()
    {
        _source.Sessions.Add(new("casque", "a", 1f));
        var c = Controller(compensated: false);
        c.SetVolume(0f);
        Assert.Null(c.Pass());
        Assert.Equal(["write 1", "apply a 0"], _source.Log);
        Assert.Equal(1f, c.CaptureGain);
    }

    [Fact]
    public void SettingChangedDuringAPass_IsDirty_AndTheNextPassAppliesIt()
    {
        _source.Sessions.Add(new("casque", "a", 1f));
        var c = Controller();
        c.SetVolume(0.5f);
        Assert.True(c.Dirty);
        _source.DuringTake = () => c.SetVolume(0.25f);
        c.Pass();
        _source.DuringTake = null;
        Assert.True(c.Dirty); // à repasser tout de suite
        Assert.Equal(2f, c.CaptureGain); // le gain suit ce qui a été appliqué (50 %), pas la demande (25 %)
        c.Pass();
        Assert.False(c.Dirty);
        Assert.Equal(0.25f, _source.Sessions[0].Volume, 3);
        Assert.Equal(4f, c.CaptureGain);
    }

    [Fact]
    public void BackToFull_RestoresThenClearsTheJournal_GainOne()
    {
        _source.Sessions.Add(new("casque", "a", 0.8f));
        var c = Controller();
        c.SetVolume(0.5f);
        c.Pass();
        _source.Log.Clear();
        c.SetVolume(1f);
        Assert.Null(c.Pass());
        Assert.Equal(["apply a 0.8", "write null"], _source.Log); // restauré, puis journal effacé
        Assert.Equal(1f, c.CaptureGain);
        Assert.False(c.NeedsPass);
    }

    [Fact]
    public void PendingJournal_AtFull_WaitsForDiscord_ThenRestoresAndClears()
    {
        var pending = new AppVolumeRestore([new AppVolumeEntry("casque", 1f, 0.3f)]);
        var c = Controller(pending);
        Assert.True(c.NeedsPass); // même à 100 % : il reste une baisse à réparer

        Assert.Null(c.Pass()); // Discord absent
        Assert.Empty(_written);
        Assert.True(c.NeedsPass);

        _source.Sessions.Add(new("casque", "a", 0.3f)); // Discord lancé, encore baissé par Windows
        Assert.Null(c.Pass());
        Assert.Equal(["apply a 1", "write null"], _source.Log);
        Assert.False(c.NeedsPass);
    }

    [Fact]
    public void NothingToDo_DoesNotTouchTheSessions()
    {
        var c = Controller();
        Assert.False(c.NeedsPass);
        Assert.Null(c.Pass());
        Assert.Equal(0, _source.Takes);
    }

    [Fact]
    public void SourceFailure_IsReported_GainOne()
    {
        var c = new OriginalVolumeController(new ThrowingSource(), null, _ => { }, compensated: true);
        c.SetVolume(0.5f);
        Assert.Contains("boom", c.Pass());
        Assert.Equal(1f, c.CaptureGain);
    }

    private sealed class ThrowingSource : IAppSessionSource
    {
        public IAppSessionSnapshot Take() => throw new InvalidOperationException("boom");
    }
}
