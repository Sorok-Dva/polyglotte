using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Polyglotte.App.Controls;

/// <summary>Marque de Polyglotte : carré arrondi à dégradé conique (violet, cyan, vert), pastille sombre au centre.</summary>
public sealed class Logo : Control
{
    private static readonly IBrush Center = new SolidColorBrush(Color.Parse("#10131A"));
    private static readonly IBrush Conic = new ConicGradientBrush
    {
        Center = RelativePoint.Center,
        Angle = 200,
        GradientStops =
        {
            new GradientStop(Color.Parse("#7C5CFF"), 0),
            new GradientStop(Color.Parse("#3BC9FF"), 1 / 3.0),
            new GradientStop(Color.Parse("#22D37A"), 2 / 3.0),
            new GradientStop(Color.Parse("#7C5CFF"), 1),
        },
    };

    public Logo()
    {
        Width = 20;
        Height = 20;
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        context.DrawRectangle(Conic, null, new RoundedRect(new Rect(0, 0, size, size), size * 0.3));
        var r = size * 0.2;
        context.DrawEllipse(Center, null, new Point(size / 2, size / 2), r, r);
    }
}
