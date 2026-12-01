using Polyglotte.Core.Platform;

namespace Polyglotte.Core.Setup;

/// <summary>Résultat : le câble virtuel est-il devenu un périphérique par défaut du système ?</summary>
public sealed record DefaultDeviceStatus(bool OutputIsCable, bool InputIsCable)
{
    public bool HasProblem => OutputIsCable || InputIsCable;
}

/// <summary>
/// L'installateur de VB-CABLE peut faire de « CABLE Input » la sortie par défaut et de « CABLE Output » l'entrée par
/// défaut de Windows : on n'entend alors plus rien (Discord, jeu) et le micro par défaut devient le câble. Sur macOS,
/// même problème si BlackHole, ou un agrégat / une sortie multiple qui le contient, devient la sortie ou l'entrée
/// par défaut (Réglages Système › Son).
/// </summary>
public static class DefaultDeviceCheck
{
    private const StringComparison Ci = StringComparison.OrdinalIgnoreCase;

    /// <summary>Description du pilote VB-CABLE, entre parenthèses dans le nom Windows de ses deux points de terminaison.</summary>
    private const string VbCableDriver = "(VB-Audio Virtual Cable)";

    /// <param name="defaultOutputs">Sorties par défaut (rôles Console et Multimédia ; null si aucune).</param>
    /// <param name="defaultInputs">Entrées par défaut (mêmes rôles ; null si aucune).</param>
    public static DefaultDeviceStatus Evaluate(IEnumerable<AudioDeviceInfo?> defaultOutputs, IEnumerable<AudioDeviceInfo?> defaultInputs) =>
        new(defaultOutputs.Any(d => d is not null && Names(d).Any(n => IsVbCableInput(n) || DeviceResolver.IsBlackHole(n))),
            defaultInputs.Any(d => d is not null && Names(d).Any(n => IsVbCableOutput(n) || DeviceResolver.IsBlackHole(n))));

    /// <summary>Nom du périphérique, puis ceux de ses sous-périphériques (agrégat ou sortie multiple contenant le câble).</summary>
    private static IEnumerable<string> Names(AudioDeviceInfo d) => d.SubDeviceNames.Prepend(d.Name);

    /// <summary>
    /// Entrée de VB-CABLE (rendu) : « CABLE Input… » ou « CABLE In 16… », ou tout point du pilote VB-CABLE (Windows
    /// français : « Haut-parleurs (VB-Audio Virtual Cable) »). Pas VoiceMeeter, Hi-Fi Cable ni CABLE-A/B.
    /// </summary>
    public static bool IsVbCableInput(string name) =>
        name.StartsWith("CABLE Input", Ci) || name.StartsWith("CABLE In 16", Ci) || name.Contains(VbCableDriver, Ci);

    /// <summary>Sortie de VB-CABLE (capture) : « CABLE Output… », ou tout point du pilote VB-CABLE.</summary>
    public static bool IsVbCableOutput(string name) =>
        name.StartsWith("CABLE Output", Ci) || name.Contains(VbCableDriver, Ci);
}
