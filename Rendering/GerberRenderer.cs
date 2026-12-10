using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Rendering;

/// <summary>
/// Renders parsed Gerber primitives into cached SKPicture objects.
/// </summary>
public static class GerberRenderer
{
    /// <summary>
    /// Build an immutable SKPicture from layer primitives.
    /// </summary>
    public static SKPicture BuildPicture(GerberLayer layer)
    {
        var bounds = CalculateBounds(layer.Primitives);
        // Add margin
        bounds.Inflate(1f, 1f);
        layer.Bounds = bounds;

        using var recorder = new SKPictureRecorder();
        // R-tree: playback skips primitives outside the visible area when zoomed in.
        var canvas = recorder.BeginRecording(bounds, true);

        using var paint = new SKPaint
        {
            IsAntialias = true,
            Color = layer.Color,
        };

        // Clear-polarity (%LPC) objects erase what was drawn before them in
        // this layer only, so they are drawn inside the layer's own buffer.
        var hasClear = layer.Primitives.Any(p => p.IsClear);
        if (hasClear) canvas.SaveLayer();

        foreach (var primitive in layer.Primitives)
        {
            paint.BlendMode = primitive.IsClear ? SKBlendMode.Clear : SKBlendMode.SrcOver;
            primitive.Render(canvas, paint);
        }

        if (hasClear) canvas.Restore();

        return recorder.EndRecording();
    }

    /// <summary>
    /// Calculate the bounding box of all primitives.
    /// </summary>
    public static SKRect CalculateBounds(List<GerberPrimitive> primitives)
    {
        if (primitives.Count == 0)
            return SKRect.Empty;

        var first = primitives[0].GetBounds();
        float minX = first.Left, minY = first.Top, maxX = first.Right, maxY = first.Bottom;

        for (int i = 1; i < primitives.Count; i++)
        {
            var b = primitives[i].GetBounds();
            if (b.Left < minX) minX = b.Left;
            if (b.Top < minY) minY = b.Top;
            if (b.Right > maxX) maxX = b.Right;
            if (b.Bottom > maxY) maxY = b.Bottom;
        }

        return new SKRect(minX, minY, maxX, maxY);
    }
}
