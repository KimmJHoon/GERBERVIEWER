using SkiaSharp;

namespace GerberViewer.Models;

/// <summary>
/// Gerber aperture definition (%AD command).
/// </summary>
public class ApertureDefinition
{
    public int Code { get; init; }
    public ApertureShape Shape { get; init; }
    public float[] Parameters { get; init; } = Array.Empty<float>();

    /// <summary>
    /// Outline of the aperture in mm, centred on the flash point. Set for
    /// macro apertures and for standard apertures with a hole; when present
    /// it is drawn instead of the plain shape.
    /// </summary>
    public SKPath? ShapePath { get; init; }

    public void Render(SKCanvas canvas, SKPaint paint, SKPoint center)
    {
        paint.Style = SKPaintStyle.Fill;

        if (ShapePath != null)
        {
            canvas.Save();
            canvas.Translate(center.X, center.Y);
            canvas.DrawPath(ShapePath, paint);
            canvas.Restore();
            return;
        }

        if (Parameters.Length == 0) return;

        // Minimum dimension to prevent sub-pixel vanishing
        const float MIN_DIM = 0.05f; // mm

        switch (Shape)
        {
            case ApertureShape.Circle:
                var radius = Math.Max(Parameters[0] / 2, MIN_DIM);
                canvas.DrawCircle(center, radius, paint);
                break;

            case ApertureShape.Rectangle:
                var w = Math.Max(Parameters[0], MIN_DIM);
                var h = Math.Max(Parameters.Length > 1 ? Parameters[1] : w, MIN_DIM);
                canvas.DrawRect(center.X - w / 2, center.Y - h / 2, w, h, paint);
                break;

            case ApertureShape.Obround:
            case ApertureShape.Polygon:
                using (var path = BuildStandardPath(Shape, Parameters))
                {
                    path.Offset(center.X, center.Y);
                    canvas.DrawPath(path, paint);
                }
                break;
        }
    }

    /// <summary>
    /// Outline of a standard aperture (C, R, O, P) centred on the origin,
    /// without its hole.
    /// </summary>
    public static SKPath BuildStandardPath(ApertureShape shape, float[] p)
    {
        var path = new SKPath();
        if (p.Length == 0) return path;

        switch (shape)
        {
            case ApertureShape.Circle:
                path.AddCircle(0, 0, p[0] / 2);
                break;

            case ApertureShape.Rectangle:
            {
                var w = p[0];
                var h = p.Length > 1 ? p[1] : w;
                path.AddRect(new SKRect(-w / 2, -h / 2, w / 2, h / 2));
                break;
            }

            case ApertureShape.Obround:
            {
                var w = p[0];
                var h = p.Length > 1 ? p[1] : w;
                var r = Math.Min(w, h) / 2;
                path.AddRoundRect(new SKRect(-w / 2, -h / 2, w / 2, h / 2), r, r);
                break;
            }

            case ApertureShape.Polygon:
            {
                var radius = p[0] / 2;
                var n = p.Length > 1 ? Math.Max((int)p[1], 3) : 4;
                var rotation = p.Length > 2 ? p[2] : 0;
                for (int i = 0; i < n; i++)
                {
                    var angle = 2 * Math.PI * i / n + rotation * Math.PI / 180;
                    var x = radius * (float)Math.Cos(angle);
                    var y = radius * (float)Math.Sin(angle);
                    if (i == 0) path.MoveTo(x, y);
                    else path.LineTo(x, y);
                }
                path.Close();
                break;
            }
        }
        return path;
    }

    public float GetMaxDimension()
    {
        if (ShapePath != null)
        {
            var b = ShapePath.Bounds;
            return 2 * Math.Max(Math.Max(Math.Abs(b.Left), Math.Abs(b.Right)),
                                Math.Max(Math.Abs(b.Top), Math.Abs(b.Bottom)));
        }

        return Shape switch
        {
            ApertureShape.Circle => Parameters.Length > 0 ? Parameters[0] : 0,
            ApertureShape.Rectangle => Parameters.Length > 1
                ? (float)Math.Sqrt(Parameters[0] * Parameters[0] + Parameters[1] * Parameters[1])
                : Parameters.Length > 0 ? Parameters[0] * 1.414f : 0,
            ApertureShape.Obround => Parameters.Length > 1
                ? Math.Max(Parameters[0], Parameters[1])
                : Parameters.Length > 0 ? Parameters[0] : 0,
            ApertureShape.Polygon => Parameters.Length > 0 ? Parameters[0] : 0,
            _ => 0,
        };
    }
}

public enum ApertureShape
{
    Circle,     // C
    Rectangle,  // R
    Obround,    // O
    Polygon,    // P
    Macro,      // %AM
}
