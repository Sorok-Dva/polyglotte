using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Polyglotte.Core.Ui;

namespace Polyglotte.App.Views;

/// <summary>Couleur d'une pastille d'état : vert (Ok), ambre (Busy), rouge (Error), gris (Idle), depuis le thème.</summary>
public sealed class ToneBrushConverter : IValueConverter
{
    public static readonly ToneBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var key = value switch
        {
            StatusTone.Ok => "Translate",
            StatusTone.Busy => "Direct",
            StatusTone.Error => "Mute",
            _ => "Idle",
        };
        return Application.Current?.FindResource(key) as IBrush ?? Brushes.Gray;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
