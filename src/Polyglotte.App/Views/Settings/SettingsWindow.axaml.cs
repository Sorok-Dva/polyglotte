using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Polyglotte.App.Logging;
using Polyglotte.App.ViewModels;
using Polyglotte.Core.Input;

namespace Polyglotte.App.Views.Settings;

/// <summary>
/// Fenêtre de paramètres (modale). Les raccourcis globaux sont suspendus pendant la saisie d'un raccourci, sinon le
/// geste serait intercepté par le système avant d'atteindre le champ.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _vm = null!;
    private readonly MainViewModel _main = null!;
    private readonly Action<bool> _suspendHotkeys = _ => { };
    private bool _closed;

    /// <summary>Requis par le chargeur XAML ; l'appli utilise le constructeur avec paramètres.</summary>
    public SettingsWindow() => InitializeComponent();

    /// <param name="suspendHotkeys">Vrai : suspendre les raccourcis globaux ; faux : les rétablir.</param>
    public SettingsWindow(MainViewModel main, Action<bool> suspendHotkeys)
    {
        InitializeComponent();
        _main = main;
        _suspendHotkeys = suspendHotkeys;
        DataContext = _vm = new SettingsViewModel(main);
        _vm.CloseRequested += OnCloseRequested;
        _vm.ChangeKeyRequested += OnChangeKeyRequested;
        foreach (var box in new[] { HotkeyMuteBox, HotkeyDirectBox })
        {
            // Tunnel : on voit la touche avant le champ (et avant les raccourcis de la fenêtre, comme Entrée = OK).
            box.AddHandler(KeyDownEvent, Hotkey_KeyDown, RoutingStrategies.Tunnel);
            box.GotFocus += (_, _) => _suspendHotkeys(true);
            box.LostFocus += (_, _) => _suspendHotkeys(false);
        }
        Closed += (_, _) =>
        {
            _closed = true;
            _vm.CloseRequested -= OnCloseRequested;
            _vm.ChangeKeyRequested -= OnChangeKeyRequested;
            _vm.Dispose();
            _suspendHotkeys(false);
        };
    }

    /// <summary>Vrai si l'utilisateur a demandé à relancer l'assistant.</summary>
    public bool WizardRequested => _vm?.WizardRequested ?? false;

    private void OnCloseRequested()
    {
        if (!_closed) Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private async void OnChangeKeyRequested()
    {
        try
        {
            var dialog = new ApiKeyDialog(() => _main.Settings.Current);
            if (!await dialog.ShowDialog<bool>(this)) return;
            var key = dialog.Key;
            var saved = await Task.Run(() => _main.Secrets.Save(key)); // Trousseau : hors de l'interface
            if (saved) Log.Info("Nouvelle clé API enregistrée (chiffrée)");
            else Log.Warn("Nouvelle clé API non enregistrée : elle sera redemandée au prochain lancement");
            _main.ChangeApiKey(dialog.Key);
            _vm.OnKeyChanged(saved);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Changement de clé API : échec");
        }
    }

    // Saisie d'un raccourci : la touche pressée (avec ses modificateurs) remplace le geste. Tab et Échap gardent
    // leur rôle (navigation, fermeture) quand ils sont pressés seuls.
    private void Hotkey_KeyDown(object? sender, KeyEventArgs e)
    {
        var modifiers = ToHotkeyModifiers(e.KeyModifiers);
        if (modifiers == HotkeyModifiers.None && e.Key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        if (HotkeyGesture.NormalizeKey(e.Key.ToString()) is not { } name) return; // touche de modification seule
        var gesture = HotkeyGesture.Format(modifiers, name);
        if ((sender as Control)?.Tag as string == "Mute") _vm.HotkeyMute = gesture;
        else _vm.HotkeyDirect = gesture;
    }

    private static HotkeyModifiers ToHotkeyModifiers(KeyModifiers m)
    {
        var result = HotkeyModifiers.None;
        if (m.HasFlag(KeyModifiers.Control)) result |= HotkeyModifiers.Control;
        if (m.HasFlag(KeyModifiers.Alt)) result |= HotkeyModifiers.Alt;
        if (m.HasFlag(KeyModifiers.Shift)) result |= HotkeyModifiers.Shift;
        if (m.HasFlag(KeyModifiers.Meta)) result |= HotkeyModifiers.Meta;
        return result;
    }
}
