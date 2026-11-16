using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace GerberViewer.Views;

public partial class ColorPickerPopup : Window
{
    public Color? SelectedColor { get; private set; }

    private static readonly Color[] Palette =
    {
        Color.FromRgb(255, 0, 0),       // Red
        Color.FromRgb(0, 180, 0),       // Green
        Color.FromRgb(0, 100, 255),     // Blue
        Color.FromRgb(255, 200, 0),     // Yellow
        Color.FromRgb(255, 128, 0),     // Orange
        Color.FromRgb(200, 0, 200),     // Magenta
        Color.FromRgb(0, 200, 200),     // Cyan
        Color.FromRgb(255, 255, 255),   // White
        Color.FromRgb(128, 128, 128),   // Gray
        Color.FromRgb(128, 0, 255),     // Purple
        Color.FromRgb(255, 100, 100),   // Light Red
        Color.FromRgb(100, 255, 100),   // Light Green
        Color.FromRgb(100, 100, 255),   // Light Blue
        Color.FromRgb(200, 200, 0),     // Olive
        Color.FromRgb(0, 128, 128),     // Teal
        Color.FromRgb(255, 180, 200),   // Pink
        Color.FromRgb(180, 120, 60),    // Brown
        Color.FromRgb(0, 255, 128),     // Spring
        Color.FromRgb(255, 64, 128),    // Rose
        Color.FromRgb(64, 200, 255),    // Sky Blue
    };

    public ColorPickerPopup()
    {
        InitializeComponent();
    }

    public ColorPickerPopup(Color currentColor) : this()
    {
        CurrentColor.Background = new SolidColorBrush(currentColor);
        NewColor.Background = new SolidColorBrush(currentColor);
        SelectedColor = currentColor;

        BuildGrid();

        OkButton.Click += (_, _) => Close(SelectedColor);
    }

    private void BuildGrid()
    {
        foreach (var color in Palette)
        {
            var swatch = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(3),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(2),
                Cursor = new Cursor(StandardCursorType.Hand),
            };

            swatch.PointerPressed += (_, _) =>
            {
                SelectedColor = color;
                NewColor.Background = new SolidColorBrush(color);

                // Reset all borders
                foreach (var child in ColorGrid.Children)
                {
                    if (child is Border b)
                        b.BorderBrush = new SolidColorBrush(Colors.Transparent);
                }
                swatch.BorderBrush = new SolidColorBrush(Colors.White);
            };

            swatch.DoubleTapped += (_, _) =>
            {
                SelectedColor = color;
                Close(SelectedColor);
            };

            ColorGrid.Children.Add(swatch);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            SelectedColor = null;
            Close(null);
        }
        if (e.Key == Key.Enter)
            Close(SelectedColor);
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
    }
}
