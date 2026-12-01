using Polyglotte.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.App.Services;
using Polyglotte.App.ViewModels;
using Polyglotte.App.Views;
using Polyglotte.App.Views.Wizard;
using Polyglotte.Core.Platform;
using Polyglotte.Platform;

namespace Polyglotte.App;

public partial class App : Application
{
    private IClassicDesktopStyleApplicationLifetime? _desktop;
    private IPlatformServices? _platform;
    private MainViewModel? _vm;
    private int _errorDialogOpen;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        ComboBoxWheelGuard.Register();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _desktop = desktop;
            // Journal d'abord, pour que tout ce qui suit (y compris les erreurs) y soit consigné.
            Log.Init(PlatformSelector.LogsDirectory);
            Log.Info("Démarrage de Polyglotte");
            Dispatcher.UIThread.UnhandledException += OnUiUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            desktop.Exit += OnExit;
            Loc.Init(null, PlatformSelector.Kind);
            Dispatcher.UIThread.Post(() => StartAsync().Forget(ex => Log.Error(ex, "Démarrage en échec")));
        }
        base.OnFrameworkInitializationCompleted();
    }

    private async Task StartAsync()
    {
        try
        {
            IPlatformServices platform;
            try
            {
                // Hors du thread de l'interface : le catalogue audio de Windows est un objet COM MTA.
                platform = _platform = await Task.Run(PlatformSelector.Create);
            }
            catch (PlatformNotSupportedException e)
            {
                Log.Error(e, "Système non pris en charge");
                await FailStartupAsync("Error.PlatformNotSupported", null);
                return;
            }
            catch (PlatformLibraryException e)
            {
                Log.Error(e, "Bibliothèque native du système absente ou d'une autre version");
                await FailStartupAsync("Error.NativeLibrary", e);
                return;
            }

            var settings = new SettingsService(Path.Combine(platform.SettingsDirectory, SettingsService.FileName));
            Loc.SetLanguage(settings.Current.UiLanguage);
            await RestoreDiscordVolumeAsync(platform, settings);
            var secrets = platform.CreateSecretStore(
                () => settings.Current.EncryptedApiKey, blob => settings.Update(s => s with { EncryptedApiKey = blob }));

            // Hors du thread de l'interface : sur macOS, le Trousseau peut afficher une demande d'accès (bloquante).
            var apiKey = await Task.Run(secrets.Load);
            // Windows seulement : sur macOS la clé est dans le Trousseau et EncryptedApiKey reste null.
            if (apiKey is null && settings.Current.EncryptedApiKey is not null)
                Log.Warn("Clé API enregistrée illisible (autre compte Windows ou fichier modifié) : nouvelle saisie");
            var cableMissing = await Task.Run(() => DeviceResolver.FindCableInput(platform.Devices.List()) is null);

            // Assistant avant tout moteur : il ouvre lui-même micro, casque et Gemini.
            if (!settings.Current.WizardCompleted || apiKey is null || cableMissing)
            {
                Log.Info("Assistant de premier lancement (terminé : {Done}, clé : {Key}, CABLE : {Cable})",
                    settings.Current.WizardCompleted, apiKey is not null, !cableMissing);
                var wizard = new WizardWindow(new WizardViewModel(settings, platform, secrets, apiKey, Dispatcher.UIThread));
                await wizard.ShowAndWaitAsync(null);
                if (wizard.Completed) apiKey = wizard.FinalApiKey;
                else Log.Info("Assistant fermé sans être terminé");
                if (apiKey is null)
                {
                    Log.Info("Aucune clé API : arrêt");
                    await ShutdownAsync(0);
                    return;
                }
            }

            var vm = _vm = new MainViewModel(settings, apiKey, platform, secrets, Dispatcher.UIThread);
            var window = new MainWindow(vm);
            if (_desktop is { } desktop)
            {
                desktop.MainWindow = window;
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            }
            window.Show();
            vm.Start();
            // Une fois : fenêtre non modale, après le démarrage du moteur (jamais bloquant pour l'audio).
            if (!settings.Current.CreditsShown) window.ShowCredits();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Démarrage impossible");
            await FailStartupAsync("Error.StartFailed", ex);
        }
    }

    /// <summary>
    /// Discord laissé baissé par un arrêt brutal (Windows : mélangeur de volume) : restauré avant tout moteur, sur chaque
    /// périphérique où il est trouvé. Le reste est gardé : la capture de Discord le réparera quand elle le trouvera
    /// (voie des autres activée). Ne lève pas.
    /// </summary>
    private static async Task RestoreDiscordVolumeAsync(IPlatformServices platform, SettingsService settings)
    {
        if (settings.Current.DiscordVolumeRestore is not { } pending) return;
        Log.Warn("Discord est resté baissé par la session précédente ({Count} sortie(s)) : restauration", pending.Entries.Count);
        try
        {
            var remaining = await Task.Run(() => platform.RestoreDiscordVolume(pending));
            if (!Equals(remaining, pending)) settings.Update(s => s with { DiscordVolumeRestore = remaining });
            if (remaining is not null)
                Log.Info("Discord introuvable sur {Count} sortie(s) : restauration reportée", remaining.Entries.Count);
        }
        catch (Exception e)
        {
            Log.Error(e, "Restauration du volume de Discord impossible");
        }
    }

    /// <summary>
    /// Échec du démarrage : message (fenêtre Avalonia, sinon message natif ; toujours sur la sortie d'erreur), puis
    /// arrêt normal.
    /// </summary>
    private async Task FailStartupAsync(string titleKey, Exception? ex)
    {
        var text = ErrorText(titleKey, ex);
        try { Console.Error.WriteLine(text); }
        catch { }
        if (!await ShowErrorAsync(titleKey, ex)) FatalMessage.Show(_platform, Loc.Get("Main.Title"), text);
        await ShutdownAsync(1);
    }

    /// <summary>
    /// Arrêt de l'appli avec le démontage normal si la fenêtre principale a été créée : moteur en Muet puis arrêté,
    /// coût enregistré (comme à la fermeture de la fenêtre). Le forçage de l'arrêt d'Avalonia ne l'attendrait pas.
    /// </summary>
    private async Task ShutdownAsync(int code)
    {
        if (_vm is { } vm)
        {
            try { await vm.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (Exception ex) { Log.Error(ex, "Arrêt incomplet"); }
        }
        _desktop?.Shutdown(code);
    }

    private void OnExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
    {
        try { _platform?.Dispose(); } catch { }
        Log.Info("Arrêt de Polyglotte (code {Code})", e.ApplicationExitCode);
        Log.CloseAndFlush();
    }

    private void OnUiUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Exception non gérée (interface)");
        e.Handled = true; // on continue : l'erreur est journalisée et signalée
        _ = ShowErrorAsync("Error.Unexpected", e.Exception);
    }

    private void OnDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        var ex = e.ExceptionObject as Exception;
        Log.Error(ex, "Exception non gérée (fatale : {Fatal})", e.IsTerminating);
        // Au mieux : le coût de la session ne doit pas être perdu (ne lève jamais).
        try { _vm?.PersistCostBestEffort(); } catch { }
        Log.CloseAndFlush();
        // L'interface ne peut plus rien afficher : message natif, depuis n'importe quel thread (même sans services du
        // système, s'ils n'ont pas pu être construits).
        try { FatalMessage.Show(_platform, Loc.Get("Main.Title"), ErrorText("Error.Fatal", ex)); } catch { }
    }

    // Thread du finaliseur : une exception de tâche abandonnée est sans conséquence pour l'utilisateur (tâche lancée
    // puis délaissée, ex. connexion interrompue par un changement de réglage) : on journalise, sans dialogue.
    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        var baseException = e.Exception.GetBaseException();
        Log.Warn("Exception de tâche non observée : {Type} : {Message}", baseException.GetType().Name, baseException.Message);
        e.SetObserved();
    }

    private static string ErrorText(string titleKey, Exception? ex)
    {
        var message = ex?.Message ?? Loc.Get("Error.Unknown");
        return ex is null && titleKey == "Error.PlatformNotSupported"
            ? Loc.Get(titleKey)
            : $"{Loc.Get(titleKey)}\n\n{message}\n\n{Loc.Get("Error.SeeLog")}\n{Log.Directory}";
    }

    /// <summary>
    /// Boîte de dialogue dans la langue de l'interface ; une seule à la fois (pas d'avalanche si l'erreur se répète).
    /// Faux si elle n'a pas pu s'afficher (vrai si une autre est déjà ouverte).
    /// </summary>
    private async Task<bool> ShowErrorAsync(string titleKey, Exception? ex)
    {
        if (Interlocked.Exchange(ref _errorDialogOpen, 1) != 0) return true;
        try
        {
            var owner = _desktop?.MainWindow is { IsVisible: true } main ? main : null;
            await MessageWindow.ShowAsync(owner, Loc.Get("Main.Title"), ErrorText(titleKey, ex), MessageKind.Error);
            return true;
        }
        catch (Exception e)
        {
            Log.Error(e, "Fenêtre d'erreur impossible à afficher");
            return false;
        }
        finally
        {
            Volatile.Write(ref _errorDialogOpen, 0);
        }
    }
}
