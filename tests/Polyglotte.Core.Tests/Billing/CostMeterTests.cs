using Polyglotte.Core.Billing;
using Polyglotte.Core.Lanes;

namespace Polyglotte.Core.Tests.Billing;

public class CostMeterTests
{
    [Fact]
    public void Cost_DurationBased()
    {
        var m = new CostMeter(false);
        m.AddSent(LaneId.Outbound, TimeSpan.FromSeconds(60));
        m.AddReceived(LaneId.Outbound, TimeSpan.FromSeconds(60));
        Assert.Equal(0.0368m, m.LaneCost(LaneId.Outbound));
        Assert.Equal(0m, m.LaneCost(LaneId.Inbound));
        Assert.Equal(0.0368m, m.SessionCost);
    }

    [Fact]
    public void Cost_UsageOverridesDuration_ForThatLaneOnly()
    {
        var m = new CostMeter(false);
        m.AddSent(LaneId.Outbound, TimeSpan.FromSeconds(60));
        m.AddSent(LaneId.Inbound, TimeSpan.FromSeconds(60));
        m.AddUsage(LaneId.Outbound, 400_000, 400_000);
        m.AddUsage(LaneId.Outbound, 600_000, 600_000); // deltas cumulés
        Assert.Equal(24.50m, m.LaneCost(LaneId.Outbound));
        Assert.Equal(0.0053m, m.LaneCost(LaneId.Inbound));
        Assert.Equal(24.5053m, m.SessionCost);
    }

    [Fact]
    public void Cost_FreeTier_IsZero()
    {
        var m = new CostMeter(true);
        m.AddSent(LaneId.Outbound, TimeSpan.FromSeconds(60));
        m.AddUsage(LaneId.Inbound, 1_000_000, 1_000_000);
        Assert.Equal(0m, m.LaneCost(LaneId.Outbound));
        Assert.Equal(0m, m.LaneCost(LaneId.Inbound));
        Assert.Equal(0m, m.SessionCost);
    }

    [Fact]
    public void Cost_ConcurrentAdds_AreNotLost()
    {
        var m = new CostMeter(false);
        Parallel.For(0, 1000, _ =>
        {
            m.AddUsage(LaneId.Outbound, 1000, 0);
            m.AddUsage(LaneId.Inbound, 1000, 0);
        });
        Assert.Equal(2m * 1000 * 1000 * 3.50m / 1_000_000m, m.SessionCost);
    }
}
