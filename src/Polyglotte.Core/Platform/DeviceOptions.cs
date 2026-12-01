namespace Polyglotte.Core.Platform;

/// <summary>Périphérique proposé dans une liste ; <see cref="Missing"/> : choisi mais absent pour l'instant.</summary>
public sealed record DeviceOption(string Id, string Name, bool Missing);

public static class DeviceOptions
{
    /// <summary>
    /// Périphériques présents, plus le choix en attente s'il a disparu (branchement à chaud) : il reste sélectionnable,
    /// marqué absent, en fin de liste, pour qu'un choix non encore appliqué ne soit jamais perdu en silence.
    /// </summary>
    public static IReadOnlyList<DeviceOption> WithPending(IEnumerable<AudioDeviceInfo> available, string? pendingId, string? pendingName)
    {
        var list = available.Select(d => new DeviceOption(d.Id, d.Name, false)).ToList();
        if (pendingId is not null && list.All(o => o.Id != pendingId))
            list.Add(new DeviceOption(pendingId, pendingName ?? pendingId, true));
        return list;
    }
}
