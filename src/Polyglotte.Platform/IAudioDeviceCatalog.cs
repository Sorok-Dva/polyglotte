using Polyglotte.Core.Platform;

namespace Polyglotte.Platform;

/// <summary>Périphériques audio actifs (capture et rendu), avec notification de changement.</summary>
public interface IAudioDeviceCatalog
{
    /// <summary>Levé sur un thread de fond quand un périphérique apparaît, disparaît ou change d'état.</summary>
    event Action? DevicesChanged;

    IReadOnlyList<AudioDeviceInfo> List();

    /// <summary>Périphériques par défaut du système pour un sens (un par rôle ; null pour un rôle sans périphérique).</summary>
    IReadOnlyList<AudioDeviceInfo?> Defaults(bool capture);
}
