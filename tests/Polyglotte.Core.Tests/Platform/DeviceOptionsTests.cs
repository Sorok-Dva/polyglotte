using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Tests.Platform;

public class DeviceOptionsTests
{
    private static readonly AudioDeviceInfo A = new("a", "Micro A", true);
    private static readonly AudioDeviceInfo B = new("b", "Micro B", true);

    [Fact]
    public void PendingPresent_ListUnchanged()
    {
        var list = DeviceOptions.WithPending([A, B], "b", "ancien nom");
        Assert.Equal([new DeviceOption("a", "Micro A", false), new DeviceOption("b", "Micro B", false)], list);
    }

    [Fact]
    public void PendingGone_KeptAtEnd_MarkedMissing()
    {
        var list = DeviceOptions.WithPending([A], "b", "Micro B");
        Assert.Equal([new DeviceOption("a", "Micro A", false), new DeviceOption("b", "Micro B", true)], list);
    }

    [Fact]
    public void PendingGone_WithoutName_UsesId()
    {
        var list = DeviceOptions.WithPending([], "{id}", null);
        Assert.Equal([new DeviceOption("{id}", "{id}", true)], list);
    }

    [Fact]
    public void NoPending_OnlyAvailable() =>
        Assert.Equal([new DeviceOption("a", "Micro A", false)], DeviceOptions.WithPending([A], null, "x"));
}
