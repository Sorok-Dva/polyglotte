using Polyglotte.Core.Config;
using Polyglotte.Core.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>
/// Périphérique retenu pour chaque rôle. Un choix enregistré (identifiant ou nom) n'est jamais remplacé par
/// un autre : s'il est absent, le rôle est « introuvable ». Sans choix enregistré, on prend celui que désigne
/// <see cref="AppSettings.PreferredDeviceHint"/>, s'il y en a un.
/// Le micro et le casque ne sont jamais le câble virtuel (boucle, sons ou doublage envoyés dans Discord) ; le casque
/// n'est pas non plus un agrégat (macOS) dont le contenu est inconnu, qui contient peut-être le câble.
/// </summary>
public static class DeviceChoice
{
    public static AudioDeviceInfo? Mic(AppSettings s, IReadOnlyList<AudioDeviceInfo> devices) =>
        Allowed(Pick(s.MicDeviceId, s.MicDeviceName, true, devices, d => DeviceResolver.FindPreferredMic(d, s.PreferredDeviceHint)), IsAllowedForMic);

    public static AudioDeviceInfo? Cable(AppSettings s, IReadOnlyList<AudioDeviceInfo> devices) =>
        Pick(s.CableDeviceId, s.CableDeviceName, false, devices, DeviceResolver.FindCableInput);

    public static AudioDeviceInfo? Headset(AppSettings s, IReadOnlyList<AudioDeviceInfo> devices) =>
        Allowed(Pick(s.HeadsetDeviceId, s.HeadsetDeviceName, false, devices, d => DeviceResolver.FindPreferredHeadset(d, s.PreferredDeviceHint)), IsAllowedForHeadset);

    /// <summary>Candidats proposés pour le micro : le câble virtuel est exclu, ainsi que tout agrégat (macOS) qui le contient.</summary>
    public static bool IsAllowedForMic(AudioDeviceInfo d) => !DeviceResolver.IsVirtualCable(d);

    /// <summary>
    /// Candidats proposés pour le casque (sons et doublage) : ni le câble, ni un agrégat ou une sortie multiple (macOS)
    /// qui le contient, ni un agrégat dont le contenu est inconnu.
    /// </summary>
    public static bool IsAllowedForHeadset(AudioDeviceInfo d) => DeviceResolver.IsSafeForSounds(d);

    private static AudioDeviceInfo? Pick(
        string? id, string? name, bool isCapture, IReadOnlyList<AudioDeviceInfo> devices,
        Func<IReadOnlyList<AudioDeviceInfo>, AudioDeviceInfo?> preferred)
    {
        if (id is not null || name is not null) return DeviceResolver.Resolve(id, name, isCapture, devices);
        return preferred(devices);
    }

    private static AudioDeviceInfo? Allowed(AudioDeviceInfo? d, Func<AudioDeviceInfo, bool> allowed) =>
        d is not null && allowed(d) ? d : null;
}
