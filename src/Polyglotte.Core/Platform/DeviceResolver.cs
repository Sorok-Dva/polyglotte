namespace Polyglotte.Core.Platform;

public static class DeviceResolver
{
    private const StringComparison Ci = StringComparison.OrdinalIgnoreCase;

    /// <summary>Identifiant d'abord, puis nom exact ; restreint au même sens (capture/rendu).</summary>
    public static AudioDeviceInfo? Resolve(string? id, string? name, bool isCapture, IReadOnlyList<AudioDeviceInfo> devices)
    {
        var pool = devices.Where(d => d.IsCapture == isCapture).ToList();
        if (id is not null && pool.FirstOrDefault(d => d.Id == id) is { } byId) return byId;
        if (name is not null && pool.FirstOrDefault(d => string.Equals(d.Name, name, Ci)) is { } byName) return byName;
        return null;
    }

    /// <summary>
    /// Entrée du câble virtuel (sortie de rendu). Windows : « CABLE Input » d'abord, sinon « VB-Audio Virtual Cable »,
    /// jamais la variante « 16 ch » (avec ou sans espace). macOS : « BlackHole 2ch » d'abord, sinon un autre BlackHole.
    /// </summary>
    public static AudioDeviceInfo? FindCableInput(IReadOnlyList<AudioDeviceInfo> devices)
    {
        var outputs = devices.Where(d => !d.IsCapture).ToList();
        var vbCable = outputs.Where(d => !SixteenCh.IsMatch(d.Name)).ToList();
        return vbCable.FirstOrDefault(d => d.Name.Contains("CABLE Input", Ci))
            ?? vbCable.FirstOrDefault(d => d.Name.Contains("VB-Audio Virtual Cable", Ci))
            ?? outputs.FirstOrDefault(d => string.Equals(d.Name.Trim(), BlackHole2ch, Ci))
            ?? outputs.FirstOrDefault(d => IsBlackHole(d.Name));
    }

    private const string BlackHole2ch = "BlackHole 2ch";

    private static readonly System.Text.RegularExpressions.Regex SixteenCh =
        new(@"16\s*ch", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Vrai pour les périphériques du câble virtuel, dans un sens comme dans l'autre : VB-Audio / CABLE (Windows),
    /// BlackHole (macOS). Les sons, le micro et le casque n'y vont jamais.
    /// </summary>
    public static bool IsVirtualCable(string friendlyName) =>
        friendlyName.Contains("VB-Audio", Ci) || friendlyName.Contains("CABLE", Ci) || IsBlackHole(friendlyName);

    /// <summary>
    /// Vrai pour le câble virtuel lui-même, et pour un agrégat ou un périphérique à sortie multiple (macOS) qui le
    /// contient : un son ou un doublage envoyé là partirait aussi dans Discord. À utiliser partout où l'on a la fiche
    /// du périphérique (sons, casque, micro, périphériques par défaut).
    /// </summary>
    public static bool IsVirtualCable(AudioDeviceInfo device) =>
        IsVirtualCable(device.Name) || device.SubDeviceNames.Any(IsVirtualCable);

    /// <summary>
    /// Vrai si l'on peut y jouer les sons, le casque ou le doublage : ni le câble, ni un agrégat qui le contient, ni un
    /// agrégat dont le contenu est inconnu (requête des sous-périphériques échouée ou vide), qui le contient peut-être.
    /// Le micro n'est pas concerné : seul un câble avéré y est exclu (<see cref="IsVirtualCable(AudioDeviceInfo)"/>).
    /// </summary>
    public static bool IsSafeForSounds(AudioDeviceInfo device) =>
        !IsVirtualCable(device)
        && !(device.IsAggregate && (device.SubDevicesUnknown || device.SubDeviceNames.Count == 0));

    /// <summary>Pilote BlackHole (macOS), quel que soit son nombre de canaux.</summary>
    public static bool IsBlackHole(string friendlyName) => friendlyName.Contains("BlackHole", Ci);

    /// <summary>
    /// Premier micro dont le nom contient <paramref name="hint"/> (<see cref="Config.AppSettings.PreferredDeviceHint"/>),
    /// sans tenir compte de la casse ; null si l'indice est vide ou ne correspond à rien.
    /// </summary>
    public static AudioDeviceInfo? FindPreferredMic(IReadOnlyList<AudioDeviceInfo> devices, string? hint) =>
        FindByHint(devices, hint, isCapture: true);

    /// <summary>Premier périphérique de sortie dont le nom contient <paramref name="hint"/> ; null si l'indice est vide.</summary>
    public static AudioDeviceInfo? FindPreferredHeadset(IReadOnlyList<AudioDeviceInfo> devices, string? hint) =>
        FindByHint(devices, hint, isCapture: false);

    private static AudioDeviceInfo? FindByHint(IReadOnlyList<AudioDeviceInfo> devices, string? hint, bool isCapture)
    {
        if (string.IsNullOrWhiteSpace(hint)) return null;
        var h = hint.Trim();
        return devices.FirstOrDefault(d => d.IsCapture == isCapture && d.Name.Contains(h, Ci));
    }

    /// <summary>
    /// Casque proposé quand aucun choix n'est enregistré : le premier des périphériques par défaut du système
    /// (<paramref name="systemDefaults"/>, par ordre de préférence : Windows, communications puis multimédia ; macOS,
    /// la sortie par défaut) qui est présent et sûr pour les sons, sinon la première sortie sûre. Jamais le câble.
    /// </summary>
    public static AudioDeviceInfo? DefaultHeadset(IReadOnlyList<AudioDeviceInfo> devices, IEnumerable<AudioDeviceInfo?> systemDefaults)
    {
        var safe = devices.Where(d => !d.IsCapture && IsSafeForSounds(d)).ToList();
        foreach (var d in systemDefaults)
            if (d is not null && safe.FirstOrDefault(s => s.Id == d.Id) is { } found) return found;
        return safe.FirstOrDefault();
    }

    /// <summary>Sortie proposée pour la voix traduite (« Vers ») : seulement le câble virtuel, ou un agrégat qui le contient.</summary>
    public static bool IsCableOutput(AudioDeviceInfo device) => !device.IsCapture && IsVirtualCable(device);

    /// <summary>
    /// Câble retenu pour la voix traduite. Un choix enregistré absent reste introuvable (jamais remplacé en silence : son
    /// nom ne prouve rien, un agrégat macOS qui contient BlackHole a un nom quelconque). Présent, il est gardé s'il est
    /// le câble ou un agrégat qui le contient. Présent et sûrement pas un câble (contenu connu, sans câble : un casque
    /// choisi par erreur) : ignoré au profit de <see cref="FindCableInput"/>, et <see cref="CableChoice.SavedIsNotCable"/>
    /// demande de l'oublier. Agrégat au contenu inconnu : la voix part dans <see cref="FindCableInput"/>, mais le choix
    /// n'est ni oublié ni signalé.
    /// </summary>
    public static CableChoice ChooseCable(string? id, string? name, IReadOnlyList<AudioDeviceInfo> devices)
    {
        if (id is null && name is null) return new CableChoice(FindCableInput(devices), false);
        var saved = Resolve(id, name, false, devices);
        if (saved is null || IsVirtualCable(saved)) return new CableChoice(saved, false);
        var unknownContent = saved.IsAggregate && (saved.SubDevicesUnknown || saved.SubDeviceNames.Count == 0);
        return new CableChoice(FindCableInput(devices), !unknownContent);
    }
}

/// <summary>Câble retenu ; <paramref name="SavedIsNotCable"/> : le choix enregistré, présent, n'est sûrement pas un câble (à oublier).</summary>
public sealed record CableChoice(AudioDeviceInfo? Device, bool SavedIsNotCable);
