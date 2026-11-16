using SkiaSharp;

namespace GerberViewer.Rendering;

/// <summary>
/// Manages the zoom/pan transform for the Gerber canvas.
/// All operations modify the SKMatrix without triggering re-parse.
/// </summary>
public class ViewportController
{
    private SKMatrix _matrix = SKMatrix.Identity;
    private SKPoint _lastPan;
    private bool _isPanning;

    public SKMatrix Matrix => _matrix;

    /// <summary>
    /// Minimum and maximum zoom levels.
    /// </summary>
    public float MinZoom { get; set; } = 0.01f;
    public float MaxZoom { get; set; } = 1000f;

    /// <summary>
    /// Current zoom level (ScaleX of the matrix).
    /// </summary>
    public float Zoom => _matrix.ScaleX;

    /// <summary>
    /// Zoom centered on a screen point.
    /// </summary>
    public void ZoomAt(float factor, float screenX, float screenY)
    {
        var newZoom = _matrix.ScaleX * factor;
        if (newZoom < MinZoom || newZoom > MaxZoom)
            return;

        var translate = SKMatrix.CreateTranslation(-screenX, -screenY);
        var scale = SKMatrix.CreateScale(factor, factor);
        var translateBack = SKMatrix.CreateTranslation(screenX, screenY);

        _matrix = _matrix
            .PostConcat(translate)
            .PostConcat(scale)
            .PostConcat(translateBack);
    }

    /// <summary>
    /// Begin a pan operation.
    /// </summary>
    public void BeginPan(float screenX, float screenY)
    {
        _lastPan = new SKPoint(screenX, screenY);
        _isPanning = true;
    }

    /// <summary>
    /// Continue panning.
    /// </summary>
    public bool Pan(float screenX, float screenY)
    {
        if (!_isPanning) return false;

        var dx = screenX - _lastPan.X;
        var dy = screenY - _lastPan.Y;
        _lastPan = new SKPoint(screenX, screenY);

        _matrix = _matrix.PostConcat(SKMatrix.CreateTranslation(dx, dy));
        return true;
    }

    /// <summary>
    /// End the pan operation.
    /// </summary>
    public void EndPan()
    {
        _isPanning = false;
    }

    /// <summary>
    /// Whether to flip the Y axis (standard Gerber = Y up, screen = Y down).
    /// Set to false if the source already uses screen coordinates.
    /// </summary>
    public bool FlipY { get; set; } = true;

    /// <summary>
    /// Toggle the Y-axis flip and re-fit.
    /// </summary>
    public void ToggleFlipY()
    {
        FlipY = !FlipY;
    }

    /// <summary>
    /// Fit all layers within the given viewport.
    /// </summary>
    public void FitToView(SKRect contentBounds, float viewWidth, float viewHeight)
    {
        if (contentBounds.IsEmpty || viewWidth <= 0 || viewHeight <= 0)
        {
            _matrix = SKMatrix.Identity;
            return;
        }

        var margin = 20f;
        var availWidth = viewWidth - 2 * margin;
        var availHeight = viewHeight - 2 * margin;

        var scaleX = availWidth / contentBounds.Width;
        var scaleY = availHeight / contentBounds.Height;
        var scale = Math.Min(scaleX, scaleY);

        float translateX, translateY;

        if (FlipY)
        {
            // Standard Gerber: Y increases upward → flip
            translateX = margin + (availWidth - contentBounds.Width * scale) / 2 - contentBounds.Left * scale;
            translateY = margin + (availHeight - contentBounds.Height * scale) / 2 + contentBounds.Bottom * scale;

            _matrix = new SKMatrix(
                scale, 0, translateX,
                0, -scale, translateY,
                0, 0, 1);
        }
        else
        {
            // PADS/screen coordinates: Y increases downward → no flip
            translateX = margin + (availWidth - contentBounds.Width * scale) / 2 - contentBounds.Left * scale;
            translateY = margin + (availHeight - contentBounds.Height * scale) / 2 - contentBounds.Top * scale;

            _matrix = new SKMatrix(
                scale, 0, translateX,
                0, scale, translateY,
                0, 0, 1);
        }
    }

    /// <summary>
    /// Reset to identity transform.
    /// </summary>
    public void Reset()
    {
        _matrix = SKMatrix.Identity;
    }

    /// <summary>
    /// 지정한 월드 좌표를 화면 중심으로 이동하고 확대합니다.
    /// </summary>
    public void CenterOnWorld(float worldX, float worldY, float viewWidth, float viewHeight, float targetScale = 0)
    {
        float scale = targetScale > 0 ? targetScale : Math.Abs(_matrix.ScaleX);
        if (scale <= 0) scale = 1;

        float translateX, translateY;
        if (FlipY)
        {
            translateX = viewWidth / 2 - worldX * scale;
            translateY = viewHeight / 2 + worldY * scale;
            _matrix = new SKMatrix(
                scale, 0, translateX,
                0, -scale, translateY,
                0, 0, 1);
        }
        else
        {
            translateX = viewWidth / 2 - worldX * scale;
            translateY = viewHeight / 2 - worldY * scale;
            _matrix = new SKMatrix(
                scale, 0, translateX,
                0, scale, translateY,
                0, 0, 1);
        }
    }

    /// <summary>
    /// Convert screen coordinates to world (Gerber) coordinates.
    /// </summary>
    public SKPoint ScreenToWorld(float screenX, float screenY)
    {
        if (_matrix.TryInvert(out var inverse))
        {
            return inverse.MapPoint(screenX, screenY);
        }
        return new SKPoint(screenX, screenY);
    }
}
