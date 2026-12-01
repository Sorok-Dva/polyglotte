using Polyglotte.Core;
using System.Diagnostics;
using NAudio.Wave;
using Polyglotte.Core.Platform;
using Polyglotte.Platform.Mac.Audio;
using Polyglotte.Platform.Mac.Input;
using Polyglotte.Platform.Mac.Native;
using Polyglotte.Platform.Mac.Security;

namespace Polyglotte.Platform.Mac;

/// <summary>
/// Services macOS (14.2+) : Core Audio via libPolyglotteAudioMac.dylib (micro, sorties, capture de Discord par process
/// tap), Trousseau, raccourcis Carbon. Paramètres dans ~/Library/Application Support/Polyglotte, journaux dans
/// ~/Library/Logs/Polyglotte. Câble virtuel : BlackHole 2ch. Le constructeur charge la dylib et vérifie son ABI
/// (<see cref="PlatformLibraryException"/> sinon).
/// </summary>
public sealed class MacPlatformServices : IPlatformServices
{
    private readonly MacDeviceCatalog _catalog;

    /// <exception cref="PlatformLibraryException">Dylib absente ou d'une autre version.</exception>
    public MacPlatformServices()
    {
        PaLibrary.EnsureLoaded();
        _catalog = new MacDeviceCatalog();
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>~/Library/Application Support/Polyglotte.</summary>
    public static string DefaultSettingsDirectory { get; } = Path.Combine(Home, "Library", "Application Support", "Polyglotte");

    /// <summary>~/Library/Logs/Polyglotte (connu avant la création des services, pour journaliser leur échec).</summary>
    public static string DefaultLogsDirectory { get; } = Path.Combine(Home, "Library", "Logs", "Polyglotte");

    public PlatformKind Kind => PlatformKind.Mac;

    public string SettingsDirectory => DefaultSettingsDirectory;

    public string LogsDirectory => DefaultLogsDirectory;

    public string CableDownloadUrl => "https://existential.audio/blackhole/";

    public IAudioDeviceCatalog Devices => _catalog;

    /// <summary>Réponse reçue à la demande d'accès au micro (accordé ou refusé). Levé sur un thread du pool.</summary>
    public event Action? PermissionChanged;

    /// <summary>
    /// Ne bloque jamais sur l'autorisation : si elle n'est pas encore décidée, la demande de macOS est lancée et
    /// <see cref="AudioPermissionDeniedException"/> (clé « en attente ») est levée aussitôt ; à la réponse,
    /// <see cref="PermissionChanged"/> fait rouvrir le micro par l'appli.
    /// </summary>
    public IMicCapture OpenMic(string deviceId)
    {
        _ = _catalog.Find(deviceId, capture: true) ?? throw Missing(deviceId);
        var status = MicPermission.Status();
        if (status == PaNative.PermissionUnknown)
        {
            var request = MicPermission.RequestAsync(out var started);
            if (started)
                request.ContinueWith(OnMicPermissionAnswered, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default)
                    .Forget(e => MacDiagnostics.Warn($"Micro : réponse à la demande d'autorisation en échec : {e.Message}"));
            // Réponse déjà connue (rappel immédiat) : on continue sans attendre.
            status = request.IsCompletedSuccessfully ? request.Result : PaNative.PermissionUnknown;
        }
        return status switch
        {
            PaNative.PermissionAuthorized => new MacMicCapture(deviceId),
            PaNative.PermissionDenied => throw MicPermission.Denied(),
            _ => throw MicPermission.Pending(),
        };
    }

    private void OnMicPermissionAnswered(Task<int> answer)
    {
        MacDiagnostics.Warn($"Autorisation du micro : {(answer.Result == PaNative.PermissionAuthorized ? "accordée" : "refusée ou inconnue")} ({answer.Result}).");
        try { PermissionChanged?.Invoke(); }
        catch (Exception e) { MacDiagnostics.Warn($"PermissionChanged : {e.Message}"); }
    }

    public IRenderOutput OpenRender(string deviceId, IWaveProvider source, float volume)
    {
        _ = _catalog.Find(deviceId, capture: false) ?? throw Missing(deviceId);
        return new MacRenderOutput(deviceId, source, volume);
    }

    public IAppAudioCapture CreateDiscordCapture(OriginalVoicesHost? originalVoices = null) =>
        new MacDiscordCapture(originalVoices is null ? null : new MacOriginalReplay(originalVoices.HeadsetId, _catalog));

    /// <summary>
    /// Rien à restaurer : le tap privé qui coupe Discord appartient au processus de Polyglotte et disparaît avec lui.
    /// </summary>
    public Polyglotte.Core.Config.AppVolumeRestore? RestoreDiscordVolume(Polyglotte.Core.Config.AppVolumeRestore pending) => null;

    public ICuePlayer CreateCuePlayer(Func<string?> headsetId) => new MacCuePlayer(headsetId, _catalog);

    /// <summary>Trousseau : les délégués du blob chiffré des paramètres sont ignorés (EncryptedApiKey reste null).</summary>
    public ISecretStore CreateSecretStore(Func<string?> readBlob, Func<string?, bool> writeBlob) => new KeychainSecretStore();

    public IGlobalHotkeys CreateGlobalHotkeys() => new MacGlobalHotkeys();

    /// <summary>Alerte native (osascript), bloquante, depuis n'importe quel thread.</summary>
    public void ShowFatalError(string title, string message)
    {
        var info = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false };
        foreach (var arg in new[] { "-e", "on run argv", "-e", "display alert (item 1 of argv) message (item 2 of argv) as critical", "-e", "end run", title, message })
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info);
        process?.WaitForExit();
    }

    /// <summary>Réglages Système › Son.</summary>
    public void OpenSoundSettings()
    {
        var info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        info.ArgumentList.Add("x-apple.systempreferences:com.apple.Sound-Settings.extension");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Impossible de lancer « open ».");
        process.WaitForExit(5000);
        if (process.HasExited && process.ExitCode != 0)
            throw new InvalidOperationException($"« open » a échoué (code {process.ExitCode}).");
    }

    /// <summary>Navigateur par défaut (<c>open</c>), adresse du projet seulement.</summary>
    public void OpenUrl(string url)
    {
        if (!Polyglotte.Core.ProjectLinks.IsAllowed(url)) throw new ArgumentException("Adresse non autorisée.", nameof(url));
        var info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
        info.ArgumentList.Add(url);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Impossible de lancer « open ».");
        process.WaitForExit(5000);
        if (process.HasExited && process.ExitCode != 0)
            throw new InvalidOperationException($"« open » a échoué (code {process.ExitCode}).");
    }

    private static AudioDeviceUnavailableException Missing(string deviceId) =>
        new($"Périphérique introuvable ou inactif ({deviceId}).");

    public void Dispose() => _catalog.Dispose();
}
