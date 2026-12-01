using System.Text.Json;
using System.Text.Json.Serialization;

namespace Polyglotte.Core.Config;

public sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Message (français) du dernier échec de lecture, sinon null.</summary>
    public string? LastLoadError { get; private set; }

    /// <summary>Vrai tant que <see cref="Save"/> risquerait d'écraser un fichier non lu ou non sauvegardé.</summary>
    public bool SaveBlocked { get; private set; }

    /// <summary>
    /// Ne lève jamais. Absent → défauts ; contenu corrompu → renommé en .bak puis défauts ;
    /// lecture impossible → fichier intact, défauts, <see cref="SaveBlocked"/>.
    /// </summary>
    public AppSettings Load()
    {
        LastLoadError = null;
        SaveBlocked = false;
        if (!File.Exists(path)) return new AppSettings();

        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Blocked($"Impossible de lire les paramètres : {e.Message}");
        }

        AppSettings? settings = null;
        try { settings = JsonSerializer.Deserialize<AppSettings>(text, Options); }
        catch (Exception e) when (e is JsonException or NotSupportedException) { }
        if (settings is not null) return Normalize(settings);

        try { File.Move(path, path + ".bak", overwrite: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Blocked($"Paramètres corrompus et sauvegarde impossible : {e.Message}");
        }
        return new AppSettings();
    }

    /// <summary>Écriture atomique. Faux (sans lever) si bloquée ou en cas d'échec d'E/S.</summary>
    public bool Save(AppSettings s)
    {
        if (SaveBlocked) return false;
        var tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(tmp); } catch (Exception) { }
            return false;
        }
    }

    private AppSettings Blocked(string error)
    {
        LastLoadError = error;
        SaveBlocked = true;
        return new AppSettings();
    }

    /// <summary>
    /// Remet aux valeurs par défaut les champs null (ou inconnus, pour la langue) d'un JSON édité à la main ; ramène les
    /// volumes de Discord sur 0..1.
    /// </summary>
    /// <summary>Entrées sans périphérique retirées, volumes ramenés sur 0..1 ; null s'il ne reste rien.</summary>
    private static AppVolumeRestore? NormalizeRestore(AppVolumeRestore? r)
    {
        var entries = (r?.Entries ?? [])
            .Where(e => e is not null && !string.IsNullOrEmpty(e.Device))
            .Select(e => new AppVolumeEntry(e.Device, Audio.OriginalVoices.Normalize(e.Original), Audio.OriginalVoices.Normalize(e.Applied)))
            .ToList();
        return entries.Count == 0 ? null : new AppVolumeRestore(entries);
    }

    private static AppSettings Normalize(AppSettings s)
    {
        var d = new AppSettings();
        return s with
        {
            UiLanguage = Localization.UiLanguages.Normalize(s.UiLanguage),
            SourceLanguage = string.IsNullOrWhiteSpace(s.SourceLanguage) ? d.SourceLanguage : s.SourceLanguage,
            OutboundTarget = s.OutboundTarget ?? d.OutboundTarget,
            InboundTarget = s.InboundTarget ?? d.InboundTarget,
            HotkeyMute = s.HotkeyMute ?? d.HotkeyMute,
            HotkeyDirect = s.HotkeyDirect ?? d.HotkeyDirect,
            Glossary = s.Glossary ?? d.Glossary,
            OutboundGate = s.OutboundGate ?? d.OutboundGate,
            InboundGate = s.InboundGate ?? d.InboundGate,
            OriginalVoicesVolume = Audio.OriginalVoices.Normalize(s.OriginalVoicesVolume),
            DiscordVolumeRestore = NormalizeRestore(s.DiscordVolumeRestore),
        };
    }
}
