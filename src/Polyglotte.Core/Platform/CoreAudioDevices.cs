using System.Text.Json;

namespace Polyglotte.Core.Platform;

/// <summary>Périphériques de Core Audio (macOS) et périphériques par défaut du système.</summary>
public sealed record CoreAudioDeviceList(IReadOnlyList<AudioDeviceInfo> Devices, AudioDeviceInfo? DefaultInput, AudioDeviceInfo? DefaultOutput)
{
    public static CoreAudioDeviceList Empty { get; } = new([], null, null);
}

/// <summary>
/// Lit la liste JSON de <c>pa_devices_json</c> (bibliothèque native macOS, ABI 3). Un périphérique d'entrée et de
/// sortie (BlackHole 2ch) donne deux entrées de même identifiant (UID), une par sens : entrées d'abord, comme sous
/// Windows. Un agrégat ou un périphérique à sortie multiple (<c>transportType</c> « aggregate », <c>subDeviceUids</c>)
/// porte les noms de ses sous-périphériques, résolus dans la même liste : un agrégat qui contient BlackHole est un câble.
/// </summary>
public static class CoreAudioDevices
{
    private sealed record Raw(
        string Uid, string Name, bool Input, bool Output, bool DefaultInput, bool DefaultOutput, bool Aggregate,
        IReadOnlyList<string> SubUids);

    /// <summary>Liste lue ; vide si le JSON est invalide (jamais d'exception). Les entrées sans UID sont ignorées.</summary>
    public static CoreAudioDeviceList Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return CoreAudioDeviceList.Empty;
        List<Raw> raws;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return CoreAudioDeviceList.Empty;
            raws = doc.RootElement.EnumerateArray().Select(Read).OfType<Raw>().ToList();
        }
        catch (JsonException)
        {
            return CoreAudioDeviceList.Empty;
        }

        var byUid = new Dictionary<string, Raw>(StringComparer.Ordinal);
        foreach (var r in raws) byUid.TryAdd(r.Uid, r);

        var inputs = new List<AudioDeviceInfo>();
        var outputs = new List<AudioDeviceInfo>();
        AudioDeviceInfo? defaultInput = null, defaultOutput = null;
        foreach (var r in raws)
        {
            var (subNames, unknown) = r.SubUids.Count == 0 ? (Array.Empty<string>(), r.Aggregate) : SubDevices(r, byUid);
            if (r.Input)
            {
                var d = new AudioDeviceInfo(r.Uid, r.Name, true)
                    { IsAggregate = r.Aggregate, SubDeviceNames = subNames, SubDevicesUnknown = unknown };
                inputs.Add(d);
                if (r.DefaultInput) defaultInput ??= d;
            }
            if (r.Output)
            {
                var d = new AudioDeviceInfo(r.Uid, r.Name, false)
                    { IsAggregate = r.Aggregate, SubDeviceNames = subNames, SubDevicesUnknown = unknown };
                outputs.Add(d);
                if (r.DefaultOutput) defaultOutput ??= d;
            }
        }
        return new CoreAudioDeviceList([.. inputs, .. outputs], defaultInput, defaultOutput);
    }

    /// <summary>
    /// Noms des sous-périphériques, agrégats imbriqués aplatis (chaque UID une fois, jamais l'agrégat lui-même), et
    /// « contenu inconnu » si un agrégat imbriqué ne liste aucun sous-périphérique.
    /// </summary>
    private static (string[] Names, bool Unknown) SubDevices(Raw aggregate, IReadOnlyDictionary<string, Raw> byUid)
    {
        var names = new List<string>();
        var unknown = false;
        var visited = new HashSet<string>(StringComparer.Ordinal) { aggregate.Uid };
        void Walk(IEnumerable<string> uids)
        {
            foreach (var uid in uids)
            {
                if (!visited.Add(uid)) continue;
                if (byUid.TryGetValue(uid, out var sub))
                {
                    names.Add(sub.Name);
                    if (sub.Aggregate && sub.SubUids.Count == 0) unknown = true;
                    Walk(sub.SubUids);
                }
                else
                {
                    names.Add(uid); // absent de la liste : l'UID (ex. « BlackHole2ch_UID ») reste reconnaissable
                }
            }
        }
        Walk(aggregate.SubUids);
        return (names.ToArray(), unknown);
    }

    private static Raw? Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || String(e, "uid") is not { Length: > 0 } uid) return null;
        var name = String(e, "name") is { Length: > 0 } n ? n : uid;
        var subs = e.TryGetProperty("subDeviceUids", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => x.Length > 0).ToList()
            : [];
        var aggregate = String(e, "transportType") == "aggregate" || subs.Count > 0;
        return new Raw(uid, name, Has(e, "isInput", "inputChannels"), Has(e, "isOutput", "outputChannels"),
            Bool(e, "isDefaultInput"), Bool(e, "isDefaultOutput"), aggregate, subs);
    }

    /// <summary>Sens présent : drapeau vrai, et au moins un canal si le nombre de canaux est donné.</summary>
    private static bool Has(JsonElement e, string flag, string channels) =>
        Bool(e, flag) && (!e.TryGetProperty(channels, out var c) || c.ValueKind != JsonValueKind.Number || c.GetDouble() > 0);

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
