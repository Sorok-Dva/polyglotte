using Avalonia.Controls;
using Avalonia.Interactivity;
using Polyglotte.App.ViewModels;
using Polyglotte.Core.Config;

namespace Polyglotte.App.Views;

/// <summary>
/// Changement de la clé API (paramètres) ; la règle d'acceptation est dans <see cref="ApiKeyDialogViewModel"/>.
/// <c>ShowDialog&lt;bool&gt;</c> renvoie vrai si une clé a été acceptée (<see cref="Key"/>).
/// </summary>
public partial class ApiKeyDialog : Window
{
    private readonly ApiKeyDialogViewModel _vm;

    /// <summary>Requis par le chargeur XAML ; l'appli utilise le constructeur avec paramètres.</summary>
    public ApiKeyDialog() : this(() => new AppSettings()) { }

    public ApiKeyDialog(Func<AppSettings> settings)
    {
        InitializeComponent();
        DataContext = _vm = new ApiKeyDialogViewModel(settings);
        _vm.Accepted += OnAccepted;
        Opened += (_, _) => Editor.FocusKey();
        Closed += (_, _) =>
        {
            _vm.Accepted -= OnAccepted;
            _vm.Dispose();
        };
    }

    /// <summary>Clé acceptée (rognée), valable si le dialogue a renvoyé vrai.</summary>
    public string Key { get; private set; } = "";

    private void OnAccepted(string key)
    {
        Key = key;
        Close(true);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close(false);
}
