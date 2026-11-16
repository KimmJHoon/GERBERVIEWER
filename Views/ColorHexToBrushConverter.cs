using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace GerberViewer.Views;

public class ColorHexToBrushConverter : IValueConverter
{
    public static readonly ColorHexToBrushConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string hex && hex.StartsWith("#") && hex.Length == 7)
        {
            if (byte.TryParse(hex[1..3], NumberStyles.HexNumber, null, out var r) &&
                byte.TryParse(hex[3..5], NumberStyles.HexNumber, null, out var g) &&
                byte.TryParse(hex[5..7], NumberStyles.HexNumber, null, out var b))
            {
                return new SolidColorBrush(Color.FromRgb(r, g, b));
            }
        }
        return new SolidColorBrush(Colors.Gray);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
