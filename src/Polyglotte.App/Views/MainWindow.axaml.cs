using Polyglotte.Core;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Polyglotte.App.Localization;
using Polyglotte.App.Logging;
using Polyglotte.App.ViewModels;
using Polyglotte.App.Views.Settings;
using Polyglotte.App.Views.Wizard;
using Polyglotte.Platform;

namespace Polyglotte.App.Views;

public partial class MainWindow : Window
{
    private const string HotkeyWarningKey = "Warn.HotkeyUnavailable";

    private readonly MainViewModel _vm;
    private IGlobalHotkeys? _hotkeys;
    private TranslationWindow? _translation;
    private CreditsWindow? _credits;
    private bool _closing;
    private bool _readyToClose;
    private bool _busy; // paramètres ou assistant ouverts

    /// <summary>Requis par le chargeur XAML ; l'appli utilise le constructeur avec ViewModel.</summary>
    public MainWindow() : this(null!) { }

    public MainWindow(MainViewModel vm)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        if (vm is null) return;
        vm.HotkeysChanged += RegisterHotkeys;
        Opened += (_, _) => CreateHotkeys();
    }

    // Thread de l'interface : les raccourcis vivent dans sa boucle de messages.
    private void CreateHotkeys()
    {
        if (_hotkeys is not null || _closing) return;
        try
        {
            _hotkeys = _vm.Platform.CreateGlobalHotkeys();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Raccourcis clavier indisponibles");
            _vm.AddWarning(new LocalizedText("Warn.HotkeysUnavailable"));
            return;
        }
        RegisterHotkeys();
    }

    /// <summary>(Ré)enregistre les deux raccourcis des paramètres courants.</summary>
    private void RegisterHotkeys()
    {
        if (_hotkeys is null) return;
        _hotkeys.Clear();
        _vm.RemoveWarnings(HotkeyWarningKey);
        RegisterHotkey(_vm.HotkeyMute, "Mode.Mute", _vm.ToggleMute);
        RegisterHotkey(_vm.HotkeyDirect, "Main.TranslateOrDirect", _vm.ToggleDirect);
    }

    private void RegisterHotkey(string gesture, string whatKey, Action action)
    {
        if (_hotkeys!.Register(gesture, () => RunHotkey(gesture, action)))
        {
            Log.Info("Raccourci {Gesture} ({What}) enregistré", gesture, whatKey);
            return;
        }
        Log.Warn("Raccourci {Gesture} ({What}) indisponible", gesture, whatKey);
        _vm.AddWarning(new LocalizedText(HotkeyWarningKey, gesture, new LocalizedText(whatKey)));
    }

    // Appelé par la boucle de messages : une exception ne doit jamais remonter jusqu'au code natif.
    private static void RunHotkey(string gesture, Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Error(e, "Raccourci {Gesture} : échec", gesture); }
    }

    // Saisie d'un raccourci dans les paramètres : les raccourcis globaux sont suspendus le temps de la saisie.
    private void SuspendHotkeys(bool suspend)
    {
        if (suspend) _hotkeys?.Suspend();
        else if (_hotkeys?.Resume() == false) RegisterHotkeys(); // un raccourci perdu entre-temps : réenregistré et signalé
    }

    private void OpenTranslation_Click(object? sender, RoutedEventArgs e)
    {
        if (_translation is null)
        {
            _translation = new TranslationWindow(_vm.Translation);
            _translation.Closed += (_, _) => _translation = null;
            _translation.Show();
            return;
        }
        if (_translation.WindowState == WindowState.Minimized) _translation.WindowState = WindowState.Normal;
        _translation.Activate();
    }

    private void OpenCredits_Click(object? sender, RoutedEventArgs e) => ShowCredits();

    /// <summary>
    /// « À propos » (bouton ⓘ, et une fois au premier lancement) : non modale, une seule à la fois. À sa fermeture
    /// l'appli retient qu'elle a été montrée.
    /// </summary>
    public void ShowCredits()
    {
        if (_closing) return;
        if (_credits is not null)
        {
            _credits.Activate();
            return;
        }
        var credits = _credits = new CreditsWindow(_vm.Platform.OpenUrl);
        credits.Closed += (_, _) =>
        {
            _credits = null;
            if (!_vm.Settings.Current.CreditsShown) _vm.Settings.Update(s => s with { CreditsShown = true });
        };
        credits.Show(this);
    }

    private async void OpenSettings_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _closing) return;
        _busy = true;
        try
        {
            var settings = new SettingsWindow(_vm, SuspendHotkeys);
            await settings.ShowDialog(this);
            if (settings.WizardRequested && !_closing) await RunWizardAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Paramètres : échec");
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Relance de l'assistant (le ViewModel arrête puis relance toujours le moteur).</summary>
    private async Task RunWizardAsync()
    {
        _hotkeys?.Clear();
        IsEnabled = false;
        try
        {
            await _vm.RunWizardAsync(async () =>
            {
                var existingKey = await Task.Run(_vm.Secrets.Load); // Trousseau : hors de l'interface
                var wizard = new WizardWindow(new WizardViewModel(
                    _vm.Settings, _vm.Platform, _vm.Secrets, existingKey, Avalonia.Threading.Dispatcher.UIThread));
                await wizard.ShowDialog(this);
                return wizard.Completed ? wizard.FinalApiKey : null;
            });
        }
        finally
        {
            IsEnabled = true;
            RegisterHotkeys();
        }
    }

    // Fermeture : on annule la première demande, on arrête tout (périphériques, voies, coût) sans bloquer
    // l'interface, puis on referme pour de bon. Le drapeau garantit qu'un seul arrêt a lieu.
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_readyToClose)
        {
            base.OnClosing(e);
            return;
        }
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        ShutdownThenCloseAsync().Forget(ex => Log.Error(ex, "Fermeture en échec"));
    }

    private async Task ShutdownThenCloseAsync()
    {
        IsEnabled = false;
        Title = Loc.Get("Main.Closing");
        _translation?.Close();
        _vm.HotkeysChanged -= RegisterHotkeys;
        try { _hotkeys?.Dispose(); }
        catch (Exception ex) { Log.Error(ex, "Libération des raccourcis impossible"); }
        _hotkeys = null;
        try
        {
            await _vm.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Arrêt incomplet");
        }
        _readyToClose = true;
        Close();
    }
}
