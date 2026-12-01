namespace Polyglotte.Core.Ui;

/// <summary>Taille de police suivante ou précédente dans une liste triée (boutons A− / A+).</summary>
public static class FontSizeSteps
{
    /// <param name="sizes">Tailles proposées, triées par ordre croissant.</param>
    /// <param name="direction">+1 : plus grand ; −1 : plus petit. Bornée aux extrémités de la liste.</param>
    public static int Step(IReadOnlyList<int> sizes, int current, int direction)
    {
        if (sizes.Count == 0) return current;
        if (direction > 0) return sizes.FirstOrDefault(s => s > current, sizes[^1]);
        return sizes.LastOrDefault(s => s < current, sizes[0]);
    }
}
