using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Polyglotte.App.Views;

/// <summary>Saisie de la clé : champ masqué lié au ViewModel, lien vers Google AI Studio.</summary>
public partial class ApiKeyEditor : UserControl
{
    public ApiKeyEditor() => InitializeComponent();

    public void FocusKey() => KeyBox.Focus();

    private void GetKey_Click(object? sender, RoutedEventArgs e) => Links.Open(Links.AiStudioApiKey);
}
