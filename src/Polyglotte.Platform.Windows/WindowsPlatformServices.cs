using System.Diagnostics;
using NAudio.Wave;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Windows.Audio;
using Polyglotte.Platform.Windows.Input;
using Polyglotte.Platform.Windows.Security;

namespace Polyglotte.Platform.Windows;

/// <summary>
/// Services Windows : WASAPI (NAudio), capture de Discord par processus, DPAPI, RegisterHotKey. Paramètres et
/// journaux dans %APPDATA%\Polyglotte. Créer hors du thread de l'interface (le catalogue est un objet COM MTA).
/// </summary>
public sealed class WindowsPlatformServices : IPlatformServices
{
    private const string HeadsetMissing = "Casque introuvable";
    private readonly WindowsDeviceCatalog _catalog;

    public WindowsPlatformServices() => _catalog = new WindowsDeviceCatalog();

    /// <summary>%APPDATA%\Polyglotte.</summary>
    public static string DefaultSettingsDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Polyglotte");

    /// <summary>%APPDATA%\Polyglotte\logs (connu avant la création des services, pour journaliser leur échec).</summary>
    public static string DefaultLogsDirectory { get; } = Path.Combine(DefaultSettingsDirectory, "logs");

    public PlatformKind Kind => PlatformKind.Windows;

    public string SettingsDirectory => DefaultSettingsDirectory;

    public string LogsDirectory => DefaultLogsDirectory;

    public string CableDownloadUrl => "https://vb-audio.com/Cable/";

    public IAudioDeviceCatalog Devices => _catalog;

    /// <summary>Jamais levé : Windows ne demande pas d'autorisation d'accès au micro à l'appli.</summary>
    public event Action? PermissionChanged { add { } remove { } }

    public IMicCapture OpenMic(string deviceId) =>
        new MicCapture(_catalog.Open(deviceId) ?? throw Missing(deviceId), ownsDevice: true);

    public IRenderOutput OpenRender(string deviceId, IWaveProvider source, float volume)
    {
        var device = _catalog.Open(deviceId) ?? throw Missing(deviceId);
        try
        {
            return new RenderOutput(device, source, volume, ownsDevice: true);
        }
        catch
        {
            try { device.Dispose(); } catch { }
            throw;
        }
    }

    public IAppAudioCapture CreateDiscordCapture(OriginalVoicesHost? originalVoices = null) =>
        new DiscordCapture(ProcessLister.Snapshot, originalVoices);

    public Polyglotte.Core.Config.AppVolumeRestore? RestoreDiscordVolume(Polyglotte.Core.Config.AppVolumeRestore pending) =>
        DiscordSessionVolume.RepairAfterCrash(ProcessLister.Snapshot, pending);

    public ICuePlayer CreateCuePlayer(Func<string?> headsetId) => new CuePlayer(() =>
    {
        var id = headsetId() ?? throw new AudioDeviceUnavailableException(HeadsetMissing);
        return _catalog.Open(id) ?? throw new AudioDeviceUnavailableException(HeadsetMissing);
    });

    public ISecretStore CreateSecretStore(Func<string?> readBlob, Func<string?, bool> writeBlob) =>
        new DpapiSecretStore(readBlob, writeBlob);

    public IGlobalHotkeys CreateGlobalHotkeys() => new GlobalHotkeys();

    public void ShowFatalError(string title, string message) =>
        MessageBoxW(IntPtr.Zero, message, title, 0x10 /* MB_ICONERROR */ | 0x40000 /* MB_TOPMOST */);

    public void OpenSoundSettings() =>
        Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true })?.Dispose();

    public void OpenUrl(string url)
    {
        if (!Polyglotte.Core.ProjectLinks.IsAllowed(url)) throw new ArgumentException("Adresse non autorisée.", nameof(url));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }

    private static AudioDeviceUnavailableException Missing(string deviceId) =>
        new($"Périphérique introuvable ou inactif ({deviceId}).");

    public void Dispose() => _catalog.Dispose();

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr owner, string text, string caption, uint type);
}
