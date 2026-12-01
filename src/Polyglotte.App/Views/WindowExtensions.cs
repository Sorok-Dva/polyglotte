using Avalonia.Controls;

namespace Polyglotte.App.Views;

public static class WindowExtensions
{
    /// <summary>
    /// Affiche la fenêtre et attend sa fermeture : modale si un propriétaire visible est fourni, sinon fenêtre
    /// indépendante (assistant du premier lancement, avant la fenêtre principale).
    /// </summary>
    public static Task ShowAndWaitAsync(this Window window, Window? owner)
    {
        if (owner is { IsVisible: true }) return window.ShowDialog(owner);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Show();
        return closed.Task;
    }
}
