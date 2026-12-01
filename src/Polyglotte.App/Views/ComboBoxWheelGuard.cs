using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Polyglotte.App.Views;

/// <summary>
/// Une liste fermée qui a le focus change de valeur à la molette (Avalonia) : une langue cible ou un périphérique
/// changeait ainsi sans qu'on le voie, par exemple en faisant défiler les paramètres. Dans toute l'appli, la molette
/// sur une liste fermée fait défiler la page qui la contient, sans toucher au choix ; seul un choix explicite compte.
/// </summary>
internal static class ComboBoxWheelGuard
{
    /// <summary>Pas de défilement par cran de molette, comme celui d'un ScrollViewer.</summary>
    private const double ScrollStep = 50;

    private static int _registered;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _registered, 1) != 0) return;
        InputElement.PointerWheelChangedEvent.AddClassHandler<ComboBox>(OnWheel, RoutingStrategies.Tunnel);
    }

    private static void OnWheel(ComboBox box, PointerWheelEventArgs e)
    {
        if (e.Handled || box.IsDropDownOpen) return;
        e.Handled = true;
        if (box.FindAncestorOfType<ScrollViewer>() is { } page)
            page.Offset = new Vector(page.Offset.X, page.Offset.Y - e.Delta.Y * ScrollStep);
    }
}
