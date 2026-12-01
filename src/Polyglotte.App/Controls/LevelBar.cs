using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Polyglotte.App.Controls;

/// <summary>
/// Vumètre : piste arrondie, remplissage en dégradé vert → jaune → ambre (sur toute la largeur, découvert selon le
/// niveau) et petit repère vertical au seuil de la porte de bruit (en dessous, rien n'est envoyé ni facturé).
/// </summary>
public sealed class LevelBar : Control
{
    /// <summary>Niveau, de 0 à 1.</summary>
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(Value));

    /// <summary>Position du seuil, de 0 à 1 ; négatif : pas de repère.</summary>
    public static readonly StyledProperty<double> GateProperty = AvaloniaProperty.Register<LevelBar, double>(nameof(Gate), -1);

    private static readonly Color Low = Color.Parse("#22D37A");
    private static readonly Color Mid = Color.Parse("#9BEA5B");
    private static readonly Color High = Color.Parse("#FFB020");
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#1F2430"));
    private static readonly IPen Border = new Pen(new SolidColorBrush(Color.Parse("#2A303D")), 1);
    private static readonly IBrush Marker = new SolidColorBrush(Color.Parse("#8C94A3"));

    static LevelBar() => AffectsRender<LevelBar>(ValueProperty, GateProperty);

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double Gate
    {
        get => GetValue(GateProperty);
        set => SetValue(GateProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var radius = h / 2;
        var outer = new RoundedRect(new Rect(0, 0, w, h), radius);
        context.DrawRectangle(Track, null, outer);

        using (context.PushClip(outer))
        {
            var fill = Math.Clamp(double.IsNaN(Value) ? 0 : Value, 0, 1) * w;
            if (fill > 0.5)
            {
                // Dégradé sur toute la largeur : la couleur dit le niveau, pas la longueur de la barre.
                var gradient = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
                    EndPoint = new RelativePoint(w, 0, RelativeUnit.Absolute),
                    GradientStops = { new GradientStop(Low, 0), new GradientStop(Mid, 0.7), new GradientStop(High, 1) },
                };
                context.DrawRectangle(gradient, null, new RoundedRect(new Rect(0, 0, Math.Max(fill, h), h), radius));
            }
            if (Gate >= 0)
            {
                var x = Math.Clamp(Gate, 0, 1) * w;
                context.DrawRectangle(Marker, null, new Rect(Math.Clamp(x - 1, 0, w - 2), 0, 2, h));
            }
        }
        context.DrawRectangle(null, Border, new RoundedRect(new Rect(0.5, 0.5, w - 1, h - 1), Math.Max(0, radius - 0.5)));
    }
}
