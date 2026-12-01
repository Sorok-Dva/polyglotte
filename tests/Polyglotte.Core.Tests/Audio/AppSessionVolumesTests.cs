using Polyglotte.Core.Audio;
using Polyglotte.Core.Config;

namespace Polyglotte.Core.Tests.Audio;

/// <summary>
/// Sessions audio de Discord (Windows : une par périphérique de sortie) : on retient le volume d'origine de chacune,
/// on applique le facteur, on restaure, et l'on garde de quoi réparer après un arrêt brutal.
/// </summary>
public class AppSessionVolumesTests
{
    private static AppSession S(string device, string key, float volume) => new(device, key, volume);

    [Fact]
    public void Lower_AppliesTheFactorToTheOriginalOfEachSession()
    {
        var v = new AppSessionVolumes(null);
        var changes = v.Lower([S("casque", "a", 1f), S("cable", "b", 0.5f)], 0.4f);
        Assert.Equal([new VolumeChange("a", 0.4f), new VolumeChange("b", 0.2f)], changes);
        Assert.True(v.IsLowered);
        Assert.Equal(new AppVolumeRestore(1f, 0.4f), v.Journal);
    }

    [Fact]
    public void Lower_Again_KeepsTheFirstOriginal_AndOnlyChangesWhatDiffers()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("d", "a", 1f)], 0.4f);
        Assert.Empty(v.Lower([S("d", "a", 0.4f)], 0.4f)); // déjà au bon volume
        Assert.Equal([new VolumeChange("a", 0.1f)], v.Lower([S("d", "a", 0.4f)], 0.1f)); // pas 0,4 × 0,1
        Assert.Equal(new AppVolumeRestore(1f, 0.1f), v.Journal);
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
        Assert.False(v.IsLowered);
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
    public void SessionGoneWhileLowered_KeepsTheJournalUntilItsDeviceIsRestored()
    {
        // Discord fermé pendant la baisse : Windows retient le volume baissé et le redonnera à la prochaine session.
        var v = new AppSessionVolumes(null);
        v.Lower([S("casque", "a", 1f)], 0.3f);
        Assert.Empty(v.Restore([]));
        Assert.True(v.IsLowered);
        Assert.Equal(new AppVolumeRestore(1f, 0.3f), v.Journal);

        // Discord relancé : nouvelle session, au volume baissé retenu par Windows.
        Assert.Equal([new VolumeChange("a2", 1f)], v.Restore([S("casque", "a2", 0.3f)]));
        Assert.False(v.IsLowered);
        Assert.Null(v.Journal);
    }

    [Fact]
    public void NewSessionAtTheLoweredVolume_WhileLowering_GetsTheJournaledOriginal()
    {
        var v = new AppSessionVolumes(null);
        v.Lower([S("casque", "a", 1f)], 0.3f);
        v.Lower([], 0.3f); // Discord fermé
        Assert.Empty(v.Lower([S("casque", "a2", 0.3f)], 0.3f)); // relancé, déjà baissé par Windows
        Assert.Equal([new VolumeChange("a2", 1f)], v.Restore([S("casque", "a2", 0.3f)]));
        Assert.Null(v.Journal);
    }

    [Fact]
    public void PendingJournalFromACrash_RestoresSessionsStillAtTheAppliedVolume()
    {
        var v = new AppSessionVolumes(new AppVolumeRestore(1f, 0.25f));
        var changes = v.Restore([S("casque", "a", 0.25f), S("cable", "b", 0.6f)]);
        Assert.Equal([new VolumeChange("a", 1f)], changes); // b a été réglée à la main entre-temps : laissée
        Assert.Null(v.Journal);
    }

    [Fact]
    public void PendingJournalFromACrash_IsTheOriginalWhenLoweringAgain()
    {
        var v = new AppSessionVolumes(new AppVolumeRestore(0.9f, 0.25f));
        Assert.Equal([new VolumeChange("a", 0.45f)], v.Lower([S("d", "a", 0.25f)], 0.5f));
        Assert.Equal(new AppVolumeRestore(0.9f, 0.45f), v.Journal);
    }

    [Fact]
    public void Restore_WithNothingLowered_ChangesNothing()
    {
        var v = new AppSessionVolumes(null);
        Assert.Empty(v.Restore([S("d", "a", 0.5f)]));
        Assert.False(v.IsLowered);
    }
}
