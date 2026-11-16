using SkiaSharp;

namespace GerberViewer.Models;

/// <summary>
/// Base class for all Gerber drawing primitives.
/// </summary>
public abstract class GerberPrimitive
{
    public abstract void Render(SKCanvas canvas, SKPaint paint);
    public abstract SKRect GetBounds();
}

/// <summary>
/// A line segment (D01 draw command).
/// </summary>
public class LinePrimitive : GerberPrimitive
{
    public SKPoint Start { get; init; }
    public SKPoint End { get; init; }
    public float Width { get; init; }

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        paint.StrokeWidth = Math.Max(Width, 0.05f);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeCap = SKStrokeCap.Round;
        canvas.DrawLine(Start, End, paint);
    }

    public override SKRect GetBounds()
    {
        var half = Width / 2;
        return new SKRect(
            Math.Min(Start.X, End.X) - half,
            Math.Min(Start.Y, End.Y) - half,
            Math.Max(Start.X, End.X) + half,
            Math.Max(Start.Y, End.Y) + half);
    }
}

/// <summary>
/// A flash (D03 command) — draws the current aperture shape at a point.
/// </summary>
public class FlashPrimitive : GerberPrimitive
{
    public SKPoint Center { get; init; }
    public ApertureDefinition Aperture { get; init; } = null!;

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        Aperture.Render(canvas, paint, Center);
    }

    public override SKRect GetBounds()
    {
        var half = Aperture.GetMaxDimension() / 2;
        return new SKRect(Center.X - half, Center.Y - half, Center.X + half, Center.Y + half);
    }
}

/// <summary>
/// A filled region (G36/G37 contour).
/// </summary>
public class RegionPrimitive : GerberPrimitive
{
    public SKPath Path { get; init; } = new();

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawPath(Path, paint);
    }

    public override SKRect GetBounds() => Path.Bounds;
}

/// <summary>
/// A drill hole.
/// </summary>
public class DrillHolePrimitive : GerberPrimitive
{
    public SKPoint Center { get; init; }
    public float Diameter { get; init; }

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        // Basic render for SKPicture (used as fallback)
        paint.Style = SKPaintStyle.Fill;
        canvas.DrawCircle(Center, Diameter / 2, paint);
    }

    public override SKRect GetBounds()
    {
        var r = Diameter / 2;
        return new SKRect(Center.X - r, Center.Y - r, Center.X + r, Center.Y + r);
    }
}

/// <summary>
/// An arc segment (G02/G03 circular interpolation).
/// </summary>
public class ArcPrimitive : GerberPrimitive
{
    public SKPoint Start { get; init; }
    public SKPoint End { get; init; }
    public SKPoint Center { get; init; }
    public float Width { get; init; }
    public bool IsClockwise { get; init; }

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        paint.StrokeWidth = Width;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeCap = SKStrokeCap.Round;

        var radius = SKPoint.Distance(Center, Start);
        var rect = new SKRect(Center.X - radius, Center.Y - radius, Center.X + radius, Center.Y + radius);

        var startAngle = (float)(Math.Atan2(Start.Y - Center.Y, Start.X - Center.X) * 180 / Math.PI);
        var endAngle = (float)(Math.Atan2(End.Y - Center.Y, End.X - Center.X) * 180 / Math.PI);

        var sweep = endAngle - startAngle;
        if (IsClockwise && sweep > 0) sweep -= 360;
        if (!IsClockwise && sweep < 0) sweep += 360;

        using var path = new SKPath();
        path.AddArc(rect, startAngle, sweep);
        canvas.DrawPath(path, paint);
    }

    public override SKRect GetBounds()
    {
        var radius = SKPoint.Distance(Center, Start) + Width / 2;
        return new SKRect(Center.X - radius, Center.Y - radius, Center.X + radius, Center.Y + radius);
    }
}
