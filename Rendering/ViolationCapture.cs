using Avalonia.Media.Imaging;
using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.Rendering;

/// <summary>
/// DRC 위반 영역의 캡처 썸네일을 생성합니다.
/// </summary>
public static class ViolationCapture
{
    private const int ThumbWidth = 200;
    private const int ThumbHeight = 140;

    /// <summary>보드 전체를 썸네일로 캡처 (통과 규칙용)</summary>
    public static Bitmap? CaptureBoard(List<GerberLayer> layers)
    {
        if (layers.Count == 0) return null;

        var totalBounds = SKRect.Empty;
        foreach (var layer in layers)
        {
            if (layer.Bounds.IsEmpty) continue;
            totalBounds = totalBounds.IsEmpty ? layer.Bounds : SKRect.Union(totalBounds, layer.Bounds);
        }
        if (totalBounds.IsEmpty) return null;

        totalBounds.Inflate(2f, 2f);
        return RenderThumb(layers, totalBounds, null);
    }

    /// <summary>특정 위치 주변을 캡처 (위반 규칙용)</summary>
    public static Bitmap? CaptureRegion(List<GerberLayer> layers, float centerX, float centerY, float viewRadius = 5f)
    {
        if (layers.Count == 0) return null;

        var worldRect = new SKRect(
            centerX - viewRadius, centerY - viewRadius,
            centerX + viewRadius, centerY + viewRadius);

        return RenderThumb(layers, worldRect, new SKPoint(centerX, centerY));
    }

    private static Bitmap? RenderThumb(List<GerberLayer> layers, SKRect worldRect, SKPoint? markerCenter)
    {
        using var surface = SKSurface.Create(new SKImageInfo(ThumbWidth, ThumbHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface == null) return null;

        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(30, 30, 30));

        // 월드 → 썸네일 변환
        float scaleX = ThumbWidth / worldRect.Width;
        float scaleY = ThumbHeight / worldRect.Height;
        float scale = Math.Min(scaleX, scaleY) * 0.9f; // 약간 여유

        float offsetX = (ThumbWidth - worldRect.Width * scale) / 2f - worldRect.Left * scale;
        float offsetY = (ThumbHeight - worldRect.Height * scale) / 2f + worldRect.Bottom * scale;

        var matrix = new SKMatrix(scale, 0, offsetX, 0, -scale, offsetY, 0, 0, 1);
        canvas.SetMatrix(matrix);

        using var paint = new SKPaint { IsAntialias = true };

        // 레이어 렌더링 (드릴 제외)
        foreach (var layer in layers)
        {
            if (layer.Picture == null || layer.LayerType == LayerType.Drill) continue;
            using var cf = SKColorFilter.CreateBlendMode(layer.Color, SKBlendMode.SrcIn);
            paint.ColorFilter = cf;
            canvas.DrawPicture(layer.Picture, paint);
            paint.ColorFilter = null;
        }

        // 드릴 홀
        foreach (var layer in layers)
        {
            if (layer.LayerType != LayerType.Drill) continue;
            foreach (var prim in layer.Primitives)
            {
                if (prim is DrillHolePrimitive hole)
                {
                    using var ringPaint = new SKPaint
                    {
                        IsAntialias = true, Color = layer.Color,
                        Style = SKPaintStyle.Stroke, StrokeWidth = hole.Diameter * 0.15f
                    };
                    if (hole.SlotEnd is SKPoint slotEnd)
                    {
                        // Slot: outline of the obround running from Center to SlotEnd
                        using var centerLine = new SKPath();
                        centerLine.MoveTo(hole.Center);
                        centerLine.LineTo(slotEnd);
                        using var widthPaint = new SKPaint
                        {
                            Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round,
                            StrokeWidth = hole.Diameter * 0.85f
                        };
                        using var outline = new SKPath();
                        widthPaint.GetFillPath(centerLine, outline);
                        canvas.DrawPath(outline, ringPaint);
                        continue;
                    }
                    canvas.DrawCircle(hole.Center, hole.Diameter / 2 * 0.85f, ringPaint);
                }
            }
        }

        // 마커 (위반 지점 표시)
        if (markerCenter.HasValue)
        {
            canvas.ResetMatrix();
            var sp = matrix.MapPoint(markerCenter.Value);
            using var markerPaint = new SKPaint
            {
                IsAntialias = true, Color = new SKColor(255, 230, 0, 200),
                Style = SKPaintStyle.Stroke, StrokeWidth = 2
            };
            canvas.DrawCircle(sp, 10, markerPaint);
            canvas.DrawLine(sp.X - 14, sp.Y, sp.X - 4, sp.Y, markerPaint);
            canvas.DrawLine(sp.X + 4, sp.Y, sp.X + 14, sp.Y, markerPaint);
            canvas.DrawLine(sp.X, sp.Y - 14, sp.X, sp.Y - 4, markerPaint);
            canvas.DrawLine(sp.X, sp.Y + 4, sp.X, sp.Y + 14, markerPaint);
        }

        // 테두리
        canvas.ResetMatrix();
        using var borderPaint = new SKPaint
        {
            Color = new SKColor(80, 80, 80), Style = SKPaintStyle.Stroke, StrokeWidth = 1
        };
        canvas.DrawRect(0, 0, ThumbWidth, ThumbHeight, borderPaint);

        canvas.Flush();

        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 90);
        using var stream = new MemoryStream(data.ToArray());
        return new Bitmap(stream);
    }
}
