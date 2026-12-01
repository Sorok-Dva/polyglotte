using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Audio;

/// <summary>
/// Sessions audio de Discord (Windows : une par périphérique de sortie) : on retient le volume d'origine de chacune,
/// on applique le facteur, on restaure, et l'on garde par périphérique de quoi réparer après un arrêt brutal.
/// </summary>
public class AppSessionVolumesTests
{
    private static AppSession S(string device, string key, float volume) => new(device, key, volume);
    private static AppVolumeEntry E(string device, float original, float applied) => new(device, original, applied);
    private static AppVolumeRestore J(params AppVolumeEntry[] entries) => new(entries);

    [Fact]
    public void Lower_AppliesTheFactorToTheOriginalOfEachSession_AndJournalsEachDevice()
    {
        var v = new AppSessionVolumes(null);
        var changes = v.Lower([S("casque", "a", 1f), S("cable", "b", 0.5f)], 0.4f);
        Assert.Equal([new VolumeChange("a", 0.4f), new VolumeChange("b", 0.2f)], changes);
        Assert.True(v.NeedsWork);
        Assert.Equal(J(E("cable", 0.5f, 0.2f), E("casque", 1f, 0.4f)), v.Journal); // trié par périphérique
    }

    [Fact]
    public void Lower_Again_KeepsTheFirstOriginal_AndOnlyChangesWhatDiffers()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("d", "a", 1f)], 0.4f);
        Assert.Empty(v.Lower([S("d", "a", 0.4f)], 0.4f)); // déjà au bon volume
        Assert.Equal([new VolumeChange("a", 0.1f)], v.Lower([S("d", "a", 0.4f)], 0.1f)); // pas 0,4 × 0,1
        Assert.Equal(J(E("d", 1f, 0.1f)), v.Journal);
    }

    [Fact]
    public void Lower_ReappliesWhenSomeoneMovedTheSession()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("d", "a", 1f)], 0.3f);
        Assert.Equal([new VolumeChange("a", 0.3f)], v.Lower([S("d", "a", 0.9f)], 0.3f));
    }

    [Fact]
    public void Restore_PutsBackTheOriginals_AndClearsTheJournal()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("casque", "a", 0.8f), S("cable", "b", 1f)], 0.5f);
        var changes = v.Restore([S("casque", "a", 0.4f), S("cable", "b", 0.5f)]);
        Assert.Equal([new VolumeChange("a", 0.8f), new VolumeChange("b", 1f)], changes);
        Assert.False(v.NeedsWork);
        Assert.Null(v.Journal);
    }

    [Fact]
    public void Restore_LeavesASessionTheUserMovedSince()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("d", "a", 1f)], 0.5f);
        Assert.Empty(v.Restore([S("d", "a", 0.7f)]));
        Assert.Null(v.Journal);
    }

    [Fact]
    public void SessionGoneWhileLowered_KeepsItsDeviceInTheJournal_UntilASessionThereIsRestored()
    {
        // Discord fermé pendant la baisse : Windows retient le volume baissé et le redonnera à la prochaine session.
        var v = new AppSessionVolumes(null);
        v.Lower([S("casque", "a", 1f)], 0.3f);
        Assert.Empty(v.Restore([]));
        Assert.True(v.NeedsWork);
        Assert.Equal(J(E("casque", 1f, 0.3f)), v.Journal);

        // Discord relancé : nouvelle session, au volume baissé retenu par Windows.
        Assert.Equal([new VolumeChange("a2", 1f)], v.Restore([S("casque", "a2", 0.3f)]));
        Assert.False(v.NeedsWork);
        Assert.Null(v.Journal);
    }

    [Fact]
    public void NewSessionAtTheLoweredVolume_WhileLowering_GetsTheJournaledOriginal()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("casque", "a", 1f)], 0.3f);
        v.Lower([], 0.3f); // Discord fermé
        Assert.Equal(J(E("casque", 1f, 0.3f)), v.Journal);
        Assert.Empty(v.Lower([S("casque", "a2", 0.3f)], 0.3f)); // relancé, déjà baissé par Windows
        Assert.Equal([new VolumeChange("a2", 1f)], v.Restore([S("casque", "a2", 0.3f)]));
        Assert.Null(v.Journal);
    }

    [Fact]
    public void PendingJournalFromACrash_RestoresSessionsStillAtTheAppliedVolume()
    {
        var v = new AppSessionVolumes(J(E("casque", 1f, 0.25f), E("cable", 1f, 0.25f)));
        var changes = v.Restore([S("casque", "a", 0.25f), S("cable", "b", 0.6f)]);
        Assert.Equal([new VolumeChange("a", 1f)], changes); // b a été réglée à la main entre-temps : laissée
        Assert.Null(v.Journal);
    }

    [Fact]
    public void PendingJournal_MixedOriginals_EachDeviceGetsItsOwn()
    {
        // Avant l'arrêt brutal : casque à 80 %, écran à 100 %, baissés à 50 %.
        var before = new AppSessionVolumes(null);
        before.Lower([S("casque", "a", 0.8f), S("ecran", "b", 1f)], 0.5f);
        var crashed = before.Journal;
        Assert.Equal(J(E("casque", 0.8f, 0.4f), E("ecran", 1f, 0.5f)), crashed);

        var v = new AppSessionVolumes(crashed);
        Assert.Equal([new VolumeChange("a2", 0.8f), new VolumeChange("b2", 1f)],
            v.Restore([S("casque", "a2", 0.4f), S("ecran", "b2", 0.5f)]));
        Assert.Null(v.Journal);
    }

    [Fact]
    public void PendingJournal_PartialPresence_KeepsOnlyTheDevicesNotSeenYet()
    {
        var v = new AppSessionVolumes(J(E("casque", 0.8f, 0.4f), E("ecran", 1f, 0.5f)));
        Assert.Equal([new VolumeChange("a", 0.8f)], v.Restore([S("casque", "a", 0.4f)]));
        Assert.True(v.NeedsWork);
        Assert.Equal(J(E("ecran", 1f, 0.5f)), v.Journal);

        Assert.Equal([new VolumeChange("b", 1f)], v.Restore([S("casque", "a", 0.8f), S("ecran", "b", 0.5f)]));
        Assert.False(v.NeedsWork);
        Assert.Null(v.Journal);
    }

    [Fact]
    public void PendingJournal_RestoreWithoutSessions_KeepsItWhole()
    {
        var pending = J(E("casque", 1f, 0.3f));
        var v = new AppSessionVolumes(pending);
        Assert.True(v.NeedsWork);
        Assert.Empty(v.Restore([]));
        Assert.True(v.NeedsWork);
        Assert.Equal(pending, v.Journal);
    }

    [Fact]
    public void PendingJournalFromACrash_IsTheOriginalWhenLoweringAgain()
    {
        var v = new AppSessionVolumes(J(E("d", 0.9f, 0.25f)));
        Assert.Equal([new VolumeChange("a", 0.45f)], v.Lower([S("d", "a", 0.25f)], 0.5f));
        Assert.Equal(J(E("d", 0.9f, 0.45f)), v.Journal);
    }

    [Fact]
    public void PendingJournal_ForAnAbsentDevice_SurvivesLowering()
    {
        var v = new AppSessionVolumes(J(E("ecran", 1f, 0.3f)));
        v.Lower([S("casque", "a", 1f)], 0.5f);
        Assert.Equal(J(E("casque", 1f, 0.5f), E("ecran", 1f, 0.3f)), v.Journal);
    }

    [Fact]
    public void Restore_WithNothingLowered_ChangesNothing()
    {
        var v = new AppSessionVolumes(null);
        Assert.Empty(v.Restore([S("d", "a", 0.5f)]));
        Assert.False(v.NeedsWork);
    }
}
