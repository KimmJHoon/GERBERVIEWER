using SkiaSharp;

namespace GerberViewer.Models;

/// <summary>
/// Base class for all Gerber drawing primitives.
/// </summary>
public abstract class GerberPrimitive
{
    /// <summary>
    /// True when drawn with clear polarity (%LPC): erases what is under it
    /// instead of adding to the image.
    /// </summary>
    public bool IsClear { get; set; }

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

    /// <summary>
    /// Height of a rectangular aperture (Width is then its X size).
    /// 0 means a round aperture of diameter Width.
    /// </summary>
    public float RectHeight { get; init; }

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        if (RectHeight > 0)
        {
            RenderRectStroke(canvas, paint);
            return;
        }

        paint.StrokeWidth = Math.Max(Width, 0.05f);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeCap = SKStrokeCap.Round;
        canvas.DrawLine(Start, End, paint);
    }

    /// <summary>
    /// A rectangular aperture stays axis-aligned while it moves, so the stroke
    /// is the hull of the rectangle at both ends: two rectangles plus the
    /// band between their outermost corners.
    /// </summary>
    private void RenderRectStroke(SKCanvas canvas, SKPaint paint)
    {
        var hw = Width / 2;
        var hh = RectHeight / 2;
        paint.Style = SKPaintStyle.Fill;

        canvas.DrawRect(Start.X - hw, Start.Y - hh, Width, RectHeight, paint);
        if (Start == End) return;
        canvas.DrawRect(End.X - hw, End.Y - hh, Width, RectHeight, paint);

        // Corners farthest from the travel direction on each side.
        var sameSign = (End.X - Start.X) * (End.Y - Start.Y) >= 0;
        var ax = sameSign ? -hw : hw;
        using var band = new SKPath();
        band.MoveTo(Start.X + ax, Start.Y + hh);
        band.LineTo(End.X + ax, End.Y + hh);
        band.LineTo(End.X - ax, End.Y - hh);
        band.LineTo(Start.X - ax, Start.Y - hh);
        band.Close();
        canvas.DrawPath(band, paint);
    }

    public override SKRect GetBounds()
    {
        var half = Math.Max(Width, RectHeight) / 2;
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

    /// <summary>
    /// End point of a slot (Excellon G85). Null for a plain round hole.
    /// The slot runs from Center to SlotEnd and is Diameter wide.
    /// </summary>
    public SKPoint? SlotEnd { get; init; }

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        // Basic render for SKPicture (used as fallback)
        if (SlotEnd is SKPoint end)
        {
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeCap = SKStrokeCap.Round;
            paint.StrokeWidth = Diameter;
            canvas.DrawLine(Center, end, paint);
            return;
        }

        paint.Style = SKPaintStyle.Fill;
        canvas.DrawCircle(Center, Diameter / 2, paint);
    }

    public override SKRect GetBounds()
    {
        var r = Diameter / 2;
        var end = SlotEnd ?? Center;
        return new SKRect(
            Math.Min(Center.X, end.X) - r, Math.Min(Center.Y, end.Y) - r,
            Math.Max(Center.X, end.X) + r, Math.Max(Center.Y, end.Y) + r);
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
    public bool IsFullCircle { get; init; }

    public override void Render(SKCanvas canvas, SKPaint paint)
    {
        paint.StrokeWidth = Width;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeCap = SKStrokeCap.Round;

        var radius = Radius;
        var rect = new SKRect(Center.X - radius, Center.Y - radius, Center.X + radius, Center.Y + radius);

        // Multi-quadrant (G75) arc whose end equals its start is a full circle,
        // not a zero-length arc. PADS draws pour clearance circles this way.
        if (IsFullCircle)
        {
            canvas.DrawCircle(Center, radius, paint);
            return;
        }

        using var path = new SKPath();
        path.AddArc(rect, StartAngle, SweepAngle);
        canvas.DrawPath(path, paint);
    }

    public float Radius => SKPoint.Distance(Center, Start);

    /// <summary>Angle of the start point seen from the center, in degrees.</summary>
    public float StartAngle =>
        (float)(Math.Atan2(Start.Y - Center.Y, Start.X - Center.X) * 180 / Math.PI);

    /// <summary>
    /// Signed sweep in degrees: positive is counter-clockwise in Gerber
    /// coordinates. A full circle is ±360.
    /// </summary>
    public float SweepAngle
    {
        get
        {
            if (IsFullCircle) return IsClockwise ? -360f : 360f;
            var endAngle = (float)(Math.Atan2(End.Y - Center.Y, End.X - Center.X) * 180 / Math.PI);
            var sweep = endAngle - StartAngle;
            if (IsClockwise && sweep > 0) sweep -= 360;
            if (!IsClockwise && sweep < 0) sweep += 360;
            return sweep;
        }
    }

    /// <summary>True when the direction at the given angle (degrees) lies on the arc.</summary>
    public bool ContainsAngle(float angleDeg)
    {
        var sweep = SweepAngle;
        if (Math.Abs(sweep) >= 360f) return true;
        var delta = sweep >= 0 ? angleDeg - StartAngle : StartAngle - angleDeg;
        delta = ((delta % 360f) + 360f) % 360f;
        return delta <= Math.Abs(sweep) + 0.01f;
    }

    public override SKRect GetBounds()
    {
        // Only the part of the circle the arc actually covers.
        var radius = Radius;
        float minX = Math.Min(Start.X, End.X), maxX = Math.Max(Start.X, End.X);
        float minY = Math.Min(Start.Y, End.Y), maxY = Math.Max(Start.Y, End.Y);
        if (ContainsAngle(0)) maxX = Center.X + radius;
        if (ContainsAngle(90)) maxY = Center.Y + radius;
        if (ContainsAngle(180)) minX = Center.X - radius;
        if (ContainsAngle(270)) minY = Center.Y - radius;

        var half = Width / 2;
        return new SKRect(minX - half, minY - half, maxX + half, maxY + half);
    }
}
