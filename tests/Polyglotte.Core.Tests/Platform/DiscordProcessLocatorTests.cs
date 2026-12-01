using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Tests.Platform;

public class DiscordProcessLocatorTests
{
    [Fact]
    public void FindRoot_PicksRootAmongChildren()
    {
        ProcInfo[] p =
        [
            new(1, 0, "explorer.exe"), new(100, 1, "Discord.exe"),
            new(101, 100, "Discord.exe"), new(102, 100, "Discord.exe"), new(200, 100, "game.exe"),
        ];
        Assert.Equal(100, DiscordProcessLocator.FindRoot(p));
    }

    [Fact]
    public void FindRoot_NoDiscord_ReturnsNull() =>
        Assert.Null(DiscordProcessLocator.FindRoot([new(1, 0, "explorer.exe"), new(2, 1, "chrome.exe")]));

    [Fact]
    public void FindRoot_SeveralRoots_LowestPid_NamesCaseInsensitive_MissingParent()
    {
        ProcInfo[] p = [new(300, 999, "discordptb"), new(50, 1, "DiscordCanary.exe"), new(60, 50, "DiscordCanary.exe"), new(70, 1, "DiscordHelper.exe")];
        Assert.Equal(50, DiscordProcessLocator.FindRoot(p));
        Assert.Equal(300, DiscordProcessLocator.FindRoot([p[0]]));
    }
}

public class DiscordProcessLocatorPidsTests
{
    [Fact]
    public void DiscordPids_EveryDiscordNamedProcess_NeverOthers()
    {
        ProcInfo[] p =
        [
            new(1, 0, "explorer.exe"), new(100, 1, "Discord.exe"), new(101, 100, "Discord"),
            new(200, 100, "game.exe"), new(300, 1, "DiscordPTB.exe"), new(400, 100, "DiscordSystemHelper.exe"),
        ];
        Assert.Equal([100, 101, 300], DiscordProcessLocator.DiscordPids(p).Order());
    }

    [Fact]
    public void DiscordPids_NoDiscord_IsEmpty() =>
        Assert.Empty(DiscordProcessLocator.DiscordPids([new(1, 0, "explorer.exe")]));
}
