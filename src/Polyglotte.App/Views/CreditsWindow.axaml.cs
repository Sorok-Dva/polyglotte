using Avalonia.Controls;
using Avalonia.Interactivity;
using Polyglotte.App.ViewModels;

namespace Polyglotte.App.Views;

/// <summary>
/// « À propos » : crédits, liens du projet, contribution, soutien. Non modale (ne bloque jamais le démarrage audio).
/// </summary>
public partial class CreditsWindow : Window
{
    /// <summary>Requis par le chargeur XAML ; l'appli utilise le constructeur avec paramètres.</summary>
    public CreditsWindow() : this(_ => { }) { }

    public CreditsWindow(Action<string> openUrl)
    {
        InitializeComponent();
        DataContext = new CreditsViewModel(openUrl);
    }

    private void Continue_Click(object? sender, RoutedEventArgs e) => Close();
}
