using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Drc;

/// <summary>
/// Distance calculations on the real shape of a primitive, not its bounding box.
/// </summary>
public static class DrcGeometry
{
    /// <summary>
    /// Distance from a point to the copper edge of a primitive, in mm.
    /// Negative when the point is inside the copper.
    /// </summary>
    public static float DistanceToCopper(GerberPrimitive primitive, SKPoint point)
    {
        switch (primitive)
        {
            case LinePrimitive line:
            {
                if (line.RectHeight > 0)
                    return DistanceToRect(point, line.GetBounds());
                return DistanceToSegment(point, line.Start, line.End) - line.Width / 2;
            }

            case ArcPrimitive arc:
                return DistanceToArc(point, arc) - arc.Width / 2;

            case FlashPrimitive flash:
            {
                var aperture = flash.Aperture;
                if (aperture.Shape == ApertureShape.Circle && aperture.ShapePath == null &&
                    aperture.Parameters.Length > 0)
                    return SKPoint.Distance(point, flash.Center) - aperture.Parameters[0] / 2;

                if (aperture.Shape is ApertureShape.Rectangle or ApertureShape.Obround &&
                    aperture.Parameters.Length > 0)
                {
                    var w = aperture.Parameters[0];
                    var h = aperture.Parameters.Length > 1 ? aperture.Parameters[1] : w;
                    return DistanceToRect(point, new SKRect(
                        flash.Center.X - w / 2, flash.Center.Y - h / 2,
                        flash.Center.X + w / 2, flash.Center.Y + h / 2));
                }

                return DistanceToRect(point, flash.GetBounds());
            }

            default:
                return DistanceToRect(point, primitive.GetBounds());
        }
    }

    public static float DistanceToSegment(SKPoint p, SKPoint a, SKPoint b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        var lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 0) return SKPoint.Distance(p, a);

        var t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared;
        t = Math.Clamp(t, 0f, 1f);
        return SKPoint.Distance(p, new SKPoint(a.X + t * dx, a.Y + t * dy));
    }

    /// <summary>Distance from a point to the center line of an arc.</summary>
    public static float DistanceToArc(SKPoint p, ArcPrimitive arc)
    {
        var radius = arc.Radius;
        var angle = (float)(Math.Atan2(p.Y - arc.Center.Y, p.X - arc.Center.X) * 180 / Math.PI);
        if (arc.ContainsAngle(angle))
            return Math.Abs(SKPoint.Distance(p, arc.Center) - radius);

        return Math.Min(SKPoint.Distance(p, arc.Start), SKPoint.Distance(p, arc.End));
    }

    /// <summary>Distance from a point to a rectangle; negative inside it.</summary>
    public static float DistanceToRect(SKPoint p, SKRect rect)
    {
        var dx = Math.Max(Math.Max(rect.Left - p.X, 0), p.X - rect.Right);
        var dy = Math.Max(Math.Max(rect.Top - p.Y, 0), p.Y - rect.Bottom);
        if (dx > 0 || dy > 0) return MathF.Sqrt(dx * dx + dy * dy);

        // Inside: negative distance to the nearest side
        return -Math.Min(Math.Min(p.X - rect.Left, rect.Right - p.X),
                         Math.Min(p.Y - rect.Top, rect.Bottom - p.Y));
    }
}
