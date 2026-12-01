namespace Polyglotte.App.Pipelines;

/// <summary>Dernier niveau (dBFS) mesuré ; considéré comme silence s'il est trop ancien (source muette). Thread-safe.</summary>
internal sealed class LevelMeter
{
    private static readonly long StaleMs = 300;
    private double _db = double.NegativeInfinity;
    private long _atMs;

    public void Set(double db)
    {
        Volatile.Write(ref _db, db);
        Volatile.Write(ref _atMs, Environment.TickCount64);
    }

    public double Dbfs =>
        Environment.TickCount64 - Volatile.Read(ref _atMs) > StaleMs ? double.NegativeInfinity : Volatile.Read(ref _db);
}
