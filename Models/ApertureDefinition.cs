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

    public void Render(SKCanvas canvas, SKPaint paint, SKPoint center)
    {
        paint.Style = SKPaintStyle.Fill;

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
                var ow = Parameters[0];
                var oh = Parameters.Length > 1 ? Parameters[1] : ow;
                var rect = new SKRect(center.X - ow / 2, center.Y - oh / 2, center.X + ow / 2, center.Y + oh / 2);
                var cornerRadius = Math.Min(ow, oh) / 2;
                canvas.DrawRoundRect(rect, cornerRadius, cornerRadius, paint);
                break;

            case ApertureShape.Polygon:
                var polyRadius = Parameters[0] / 2;
                var numVertices = Parameters.Length > 1 ? (int)Parameters[1] : 4;
                var rotation = Parameters.Length > 2 ? Parameters[2] : 0;
                using (var path = new SKPath())
                {
                    for (int i = 0; i < numVertices; i++)
                    {
                        var angle = (float)(2 * Math.PI * i / numVertices + rotation * Math.PI / 180);
                        var px = center.X + polyRadius * (float)Math.Cos(angle);
                        var py = center.Y + polyRadius * (float)Math.Sin(angle);
                        if (i == 0) path.MoveTo(px, py);
                        else path.LineTo(px, py);
                    }
                    path.Close();
                    canvas.DrawPath(path, paint);
                }
                break;
        }
    }

    public float GetMaxDimension() => Shape switch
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

public enum ApertureShape
{
    Circle,     // C
    Rectangle,  // R
    Obround,    // O
    Polygon,    // P
}
