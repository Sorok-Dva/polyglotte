using Polyglotte.Core.Billing;

namespace Polyglotte.Core.Tests.Billing;

public class CostPersistenceTests
{
    [Fact]
    public void TakeDelta_ReturnsOnlyWhatWasNotPersisted()
    {
        var p = new CostPersistence();
        Assert.Equal(0.10m, p.TakeDelta(0.10m));
        Assert.Equal(0.15m, p.TakeDelta(0.25m));
        Assert.Equal(0m, p.TakeDelta(0.25m)); // ex. persistance périodique puis fermeture : pas de double comptage
    }

    [Fact]
    public void Pending_DoesNotConsume()
    {
        var p = new CostPersistence();
        p.TakeDelta(0.25m);
        Assert.Equal(0.05m, p.Pending(0.30m));
        Assert.Equal(0.05m, p.Pending(0.30m));
        Assert.Equal(0.05m, p.TakeDelta(0.30m));
        Assert.Equal(0m, p.Pending(0.30m));
    }

    [Fact]
    public void SessionCostCorrectedDownward_GivesNegativeDelta()
    {
        // CostMeter passe des durées aux tokens au premier usageMetadata : l'estimation peut baisser.
        var p = new CostPersistence();
        p.TakeDelta(0.30m);
        Assert.Equal(-0.10m, p.TakeDelta(0.20m));
    }

    [Fact]
    public void Sum_OfDeltas_EqualsFinalSessionCost()
    {
        var p = new CostPersistence();
        var total = 1.00m;
        foreach (var session in new[] { 0.01m, 0.05m, 0.04m, 0.09m, 0.09m, 0.12m })
            total += p.TakeDelta(session);
        Assert.Equal(1.12m, total);
    }
}
