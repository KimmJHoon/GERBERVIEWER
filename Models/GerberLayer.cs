using SkiaSharp;

namespace GerberViewer.Models;

public class GerberLayer
{
    public required string FileName { get; init; }
    public required string DisplayName { get; init; }
    public required LayerType LayerType { get; init; }
    public LayerGroup Group => GetGroup(LayerType);
    public int Order { get; set; }
    public bool IsVisible { get; set; } = true;
    public SKColor Color { get; set; }
    public SKPicture? Picture { get; set; }
    public SKRect Bounds { get; set; }

    /// <summary>
    /// Parsed primitives before rendering to SKPicture.
    /// </summary>
    public List<GerberPrimitive> Primitives { get; set; } = new();

    private static LayerGroup GetGroup(LayerType type) => type switch
    {
        LayerType.TopCopper or LayerType.TopSoldermask or LayerType.TopSilkscreen => LayerGroup.Top,
        LayerType.InnerCopper => LayerGroup.Inner,
        LayerType.BottomCopper or LayerType.BottomSoldermask or LayerType.BottomSilkscreen => LayerGroup.Bottom,
        LayerType.BoardOutline or LayerType.Drill => LayerGroup.Mechanical,
        _ => LayerGroup.Other,
    };

    public static SKColor GetDefaultColor(LayerType type) => type switch
    {
        LayerType.TopCopper => new SKColor(220, 30, 30, 255),       // Red
        LayerType.BottomCopper => new SKColor(30, 80, 220, 255),    // Blue
        LayerType.InnerCopper => new SKColor(200, 180, 0, 255),     // Yellow
        LayerType.TopSoldermask => new SKColor(0, 160, 60, 255),    // Green
        LayerType.BottomSoldermask => new SKColor(0, 140, 100, 255),// Teal Green
        LayerType.TopSilkscreen => new SKColor(240, 240, 240, 255), // White
        LayerType.BottomSilkscreen => new SKColor(220, 200, 50, 255),// Gold
        LayerType.BoardOutline => new SKColor(240, 240, 0, 255),    // Bright Yellow
        LayerType.Drill => new SKColor(240, 140, 20, 255),          // Orange
        _ => GetRandomColor(),
    };

    private static int _randomColorIndex;
    private static readonly SKColor[] RandomPalette =
    {
        new(180, 80, 200, 255),   new(80, 200, 180, 255),
        new(200, 160, 60, 255),   new(100, 140, 220, 255),
        new(220, 100, 160, 255),  new(140, 200, 80, 255),
        new(200, 120, 80, 255),   new(80, 160, 200, 255),
        new(180, 180, 60, 255),   new(160, 80, 160, 255),
    };

    private static SKColor GetRandomColor()
    {
        var c = RandomPalette[_randomColorIndex % RandomPalette.Length];
        _randomColorIndex++;
        return c;
    }
}
