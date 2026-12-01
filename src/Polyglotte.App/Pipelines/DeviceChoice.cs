using Polyglotte.App.Logging;
using Polyglotte.Core.Config;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;

namespace Polyglotte.App.Pipelines;

/// <summary>
/// Périphérique retenu pour chaque rôle. Un choix enregistré (identifiant ou nom) n'est jamais remplacé par
/// un autre : s'il est absent, le rôle est « introuvable ». Sans choix enregistré, on prend celui que désigne
/// <see cref="AppSettings.PreferredDeviceHint"/>, s'il y en a un ; pour le casque, sinon, le périphérique par défaut du
/// système (<see cref="DeviceResolver.DefaultHeadset"/>). Un choix enregistré impossible pour son rôle (un casque
/// comme câble, le câble comme casque) est ignoré comme s'il n'y en avait pas.
/// Le micro et le casque ne sont jamais le câble virtuel (boucle, sons ou doublage envoyés dans Discord) ; le casque
/// n'est pas non plus un agrégat (macOS) dont le contenu est inconnu, qui contient peut-être le câble.
/// </summary>
public static class DeviceChoice
{
    public static AudioDeviceInfo? Mic(AppSettings s, IReadOnlyList<AudioDeviceInfo> devices) =>
        Allowed(Pick(s.MicDeviceId, s.MicDeviceName, true, devices, d => DeviceResolver.FindPreferredMic(d, s.PreferredDeviceHint)), IsAllowedForMic);

    /// <summary>Le câble virtuel seulement : un choix enregistré qui n'en est pas un est ignoré (voir <see cref="DeviceResolver.ChooseCable"/>).</summary>
    public static AudioDeviceInfo? Cable(AppSettings s, IReadOnlyList<AudioDeviceInfo> devices) =>
        DeviceResolver.ChooseCable(s.CableDeviceId, s.CableDeviceName, devices).Device;

    /// <param name="systemDefaults">Sorties par défaut du système, par préférence (<see cref="HeadsetDefaults"/>).</param>
    public static AudioDeviceInfo? Headset(AppSettings s, IReadOnlyList<AudioDeviceInfo> devices, IReadOnlyList<AudioDeviceInfo?> systemDefaults)
    {
        if (s.HeadsetDeviceId is not null || s.HeadsetDeviceName is not null)
        {
            var saved = DeviceResolver.Resolve(s.HeadsetDeviceId, s.HeadsetDeviceName, false, devices);
            if (saved is null) return null;
            if (IsAllowedForHeadset(saved)) return saved;
        }
        return Allowed(DeviceResolver.FindPreferredHeadset(devices, s.PreferredDeviceHint), IsAllowedForHeadset)
            ?? DeviceResolver.DefaultHeadset(devices, systemDefaults);
    }

    /// <summary>Sorties par défaut du système pour le casque ; vide si le système ne les donne pas.</summary>
    public static IReadOnlyList<AudioDeviceInfo?> HeadsetDefaults(IAudioDeviceCatalog catalog)
    {
        try { return catalog.HeadsetDefaults(); }
        catch (Exception e)
        {
            Log.Warn("Sorties par défaut du système illisibles : {Message}", e.Message);
            return [];
        }
    }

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
