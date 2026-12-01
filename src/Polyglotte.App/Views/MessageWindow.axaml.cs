using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Polyglotte.App.Views;

public enum MessageKind { Warning, Error }

/// <summary>Message simple avec « OK » (erreurs, avertissements), dans le style de l'appli.</summary>
public partial class MessageWindow : Window
{
    public MessageWindow() => InitializeComponent();

    /// <summary>Affiche le message et attend « OK » (modal si <paramref name="owner"/> est visible).</summary>
    public static Task ShowAsync(Window? owner, string title, string message, MessageKind kind)
    {
        var window = new MessageWindow { Title = title };
        window.Body.Text = message;
        window.Glyph.Text = kind == MessageKind.Error ? "✖" : "⚠";
        window.Glyph.Classes.Add(kind == MessageKind.Error ? "error" : "warn");
        if (owner is null)
        {
            // Sans fenêtre principale (échec au démarrage) : le message doit être trouvable dans la barre des tâches.
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = true;
        }
        return window.ShowAndWaitAsync(owner);
    }

    private void Ok_Click(object? sender, RoutedEventArgs e) => Close();
}
