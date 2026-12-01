using Polyglotte.Core.Modes;

namespace Polyglotte.Platform;

/// <summary>
/// Joue les sons d'état sur le casque ; refuse tout câble virtuel (VB-CABLE, BlackHole). Ne lève jamais d'exception.
/// </summary>
public interface ICuePlayer : IDisposable
{
    void Play(Cue cue);

    /// <summary>
    /// Erreur de la dernière lecture, ou null. <see cref="AudioDeviceUnavailableException"/> : casque absent.
    /// </summary>
    Exception? LastError { get; }
}
