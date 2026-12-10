using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using GerberViewer.ViewModels;
using SkiaSharp;

namespace GerberViewer.Views;

public class SkiaCanvasView : Control
{
    private MainViewModel? _viewModel;
    private WriteableBitmap? _bitmap;
    private int _lastWidth, _lastHeight;

    private static readonly SKColor Background = new(30, 30, 30);

    // Last finished picture of the layers, reused as a preview while the
    // user pans or zooms a board that is slow to redraw.
    private SKBitmap? _scene;
    private SKMatrix _sceneMatrix = SKMatrix.Identity;
    private bool _sceneValid;
    private double _lastSceneMs;
    private bool _interacting;
    private DispatcherTimer? _settleTimer;
    private const double PreviewThresholdMs = 30;
    private const double SettleDelayMs = 120;

    public static readonly StyledProperty<MainViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<SkiaCanvasView, MainViewModel?>(nameof(ViewModel));

    public MainViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    static SkiaCanvasView()
    {
        AffectsRender<SkiaCanvasView>(ViewModelProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ViewModelProperty)
        {
            if (_viewModel != null) _viewModel.InvalidateCanvas -= OnInvalidateCanvas;
            _viewModel = change.GetNewValue<MainViewModel?>();
            if (_viewModel != null) _viewModel.InvalidateCanvas += OnInvalidateCanvas;
        }
    }

    private void OnInvalidateCanvas()
    {
        Dispatcher.UIThread.Post(() =>
        {
            Cursor = _viewModel?.IsMeasureMode == true
                ? new Cursor(StandardCursorType.Cross)
                : Cursor.Default;
            // Layers, colors or the view were changed from outside: redraw fully.
            _interacting = false;
            _settleTimer?.Stop();
            InvalidateVisual();
        });
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = Bounds;
        var width = (int)bounds.Width;
        var height = (int)bounds.Height;
        if (width <= 0 || height <= 0) return;

        _viewModel?.SetViewSize((float)bounds.Width, (float)bounds.Height);

        if (_bitmap == null || _lastWidth != width || _lastHeight != height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                Avalonia.Platform.PixelFormat.Bgra8888,
                Avalonia.Platform.AlphaFormat.Premul);
            _lastWidth = width;
            _lastHeight = height;
        }

        using (var fb = _bitmap.Lock())
        {
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info, fb.Address, fb.RowBytes);
            if (surface == null) return;

            var canvas = surface.Canvas;
            canvas.Clear(Background);

            if (_viewModel != null)
            {
                var matrix = _viewModel.Viewport.Matrix;

                if (_scene == null || _scene.Width != width || _scene.Height != height)
                {
                    _scene?.Dispose();
                    _scene = new SKBitmap(info);
                    _sceneValid = false;
                }

                // While panning or zooming a heavy board, move the last finished
                // picture instead of redrawing every primitive; the sharp redraw
                // follows as soon as the movement stops.
                var usePreview = _interacting && _sceneValid && _lastSceneMs > PreviewThresholdMs
                                 && _sceneMatrix.TryInvert(out _);
                if (!usePreview)
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    using (var sceneCanvas = new SKCanvas(_scene))
                    {
                        sceneCanvas.Clear(Background);
                        DrawScene(sceneCanvas, _viewModel, matrix);
                    }
                    _lastSceneMs = watch.Elapsed.TotalMilliseconds;
                    _sceneMatrix = matrix;
                    _sceneValid = true;
                }

                using (var sceneImage = SKImage.FromPixels(_scene.PeekPixels()))
                {
                    if (usePreview)
                    {
                        _sceneMatrix.TryInvert(out var inverse);
                        canvas.SetMatrix(matrix.PreConcat(inverse));
                        canvas.DrawImage(sceneImage, 0, 0, new SKSamplingOptions(SKFilterMode.Linear));
                    }
                    else
                    {
                        canvas.DrawImage(sceneImage, 0, 0);
                    }
                }

                // DRC marker + Measure lines in screen coords
                canvas.ResetMatrix();
                DrawDrcMarker(canvas, _viewModel, matrix);
                DrawMeasureLines(canvas, _viewModel, matrix);
            }

            surface.Flush();
        }

        context.DrawImage(_bitmap, new Rect(0, 0, width, height));
    }

    /// <summary>
    /// Mark the view as being moved by the user. The sharp redraw is done
    /// shortly after the last movement.
    /// </summary>
    private void NoteInteraction()
    {
        _interacting = true;
        _settleTimer ??= CreateSettleTimer();
        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private void EndInteraction()
    {
        _settleTimer?.Stop();
        if (!_interacting) return;
        _interacting = false;
        InvalidateVisual();
    }

    private DispatcherTimer CreateSettleTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SettleDelayMs) };
        timer.Tick += (_, _) => EndInteraction();
        return timer;
    }

    /// <summary>
    /// Draw all visible layers and drill holes with the given world-to-screen matrix.
    /// </summary>
    private static void DrawScene(SKCanvas canvas, MainViewModel viewModel, SKMatrix matrix)
    {
        canvas.SetMatrix(matrix);
        using var paint = new SKPaint { IsAntialias = true };

        // All non-drill layers
        foreach (var layerVm in viewModel.LayerPanel.Layers)
        {
            if (!layerVm.IsVisible || layerVm.Layer.Picture == null) continue;
            if (layerVm.LayerType == GerberViewer.Models.LayerType.Drill) continue;
            using var cf = SKColorFilter.CreateBlendMode(layerVm.Layer.Color, SKBlendMode.SrcIn);
            paint.ColorFilter = cf;
            canvas.DrawPicture(layerVm.Layer.Picture, paint);
            paint.ColorFilter = null;
        }

        // Drill holes
        foreach (var layerVm in viewModel.LayerPanel.Layers)
        {
            if (!layerVm.IsVisible) continue;
            if (layerVm.LayerType != GerberViewer.Models.LayerType.Drill) continue;
            var drillColor = layerVm.Layer.Color;
            var bgColor = Background;
            foreach (var prim in layerVm.Layer.Primitives)
            {
                if (prim is GerberViewer.Models.DrillHolePrimitive hole)
                {
                    var r = hole.Diameter / 2;
                    if (hole.SlotEnd is SKPoint slotEnd)
                    {
                        // Slot: same ring look as a hole, stretched along its length
                        paint.Style = SKPaintStyle.Stroke;
                        paint.StrokeCap = SKStrokeCap.Round;
                        paint.ColorFilter = null;
                        paint.Color = drillColor;
                        paint.StrokeWidth = r * 2;
                        canvas.DrawLine(hole.Center, slotEnd, paint);
                        paint.Color = bgColor;
                        paint.StrokeWidth = r * 1.4f;
                        canvas.DrawLine(hole.Center, slotEnd, paint);
                        paint.StrokeCap = SKStrokeCap.Butt;
                        continue;
                    }
                    paint.Style = SKPaintStyle.Stroke;
                    paint.Color = drillColor;
                    paint.StrokeWidth = r * 0.3f;
                    paint.ColorFilter = null;
                    canvas.DrawCircle(hole.Center, r - r * 0.15f, paint);
                    paint.Style = SKPaintStyle.Fill;
                    paint.Color = bgColor;
                    canvas.DrawCircle(hole.Center, r * 0.7f, paint);
                }
            }
        }
    }

    private static void DrawDrcMarker(SKCanvas canvas, MainViewModel vm, SKMatrix worldToScreen)
    {
        if (vm.DrcMarkers.Count == 0) return;

        using var circlePaint = new SKPaint
        {
            IsAntialias = true, Color = new SKColor(255, 230, 0, 200), // 노란색
            Style = SKPaintStyle.Stroke, StrokeWidth = 2
        };
        using var crossPaint = new SKPaint
        {
            IsAntialias = true, Color = new SKColor(255, 230, 0, 160),
            Style = SKPaintStyle.Stroke, StrokeWidth = 1
        };

        foreach (var worldPt in vm.DrcMarkers)
        {
            var sp = worldToScreen.MapPoint(worldPt);

            // 원
            canvas.DrawCircle(sp, 14, circlePaint);

            // 십자
            canvas.DrawLine(sp.X - 18, sp.Y, sp.X - 6, sp.Y, crossPaint);
            canvas.DrawLine(sp.X + 6, sp.Y, sp.X + 18, sp.Y, crossPaint);
            canvas.DrawLine(sp.X, sp.Y - 18, sp.X, sp.Y - 6, crossPaint);
            canvas.DrawLine(sp.X, sp.Y + 6, sp.X, sp.Y + 18, crossPaint);
        }
    }

    private static void DrawMeasureLines(SKCanvas canvas, MainViewModel vm, SKMatrix worldToScreen)
    {
        if (vm.MeasureLines.Count == 0) return;

        var yellow = new SKColor(255, 230, 0);
        using var linePaint = new SKPaint
        {
            IsAntialias = true, Color = yellow,
            Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f,
            PathEffect = SKPathEffect.CreateDash(new[] { 8f, 5f }, 0),
        };
        using var arrowPaint = new SKPaint { IsAntialias = true, Color = yellow, Style = SKPaintStyle.Fill };
        using var textPaint = new SKPaint
        {
            IsAntialias = true, Color = yellow,
            Style = SKPaintStyle.Fill,
        };
        using var textFont = new SKFont { Size = 16, Embolden = true };
        using var bgPaint = new SKPaint { Color = new SKColor(0, 0, 0, 160), Style = SKPaintStyle.Fill };

        foreach (var ml in vm.MeasureLines)
        {
            var s1 = worldToScreen.MapPoint(ml.StartWorld);
            var s2 = worldToScreen.MapPoint(ml.EndWorld);
            var dx = s2.X - s1.X;
            var dy = s2.Y - s1.Y;
            var len = (float)Math.Sqrt(dx * dx + dy * dy);
            if (len < 1) continue;

            var ux = dx / len;
            var uy = dy / len;
            var arrowSize = 8f;

            canvas.DrawLine(
                new SKPoint(s1.X + ux * arrowSize, s1.Y + uy * arrowSize),
                new SKPoint(s2.X - ux * arrowSize, s2.Y - uy * arrowSize), linePaint);
            DrawArrowHead(canvas, arrowPaint, s1, ux, uy, arrowSize);
            DrawArrowHead(canvas, arrowPaint, s2, -ux, -uy, arrowSize);

            var midX = (s1.X + s2.X) / 2;
            var midY = (s1.Y + s2.Y) / 2;
            var label = $"{ml.DistanceMm:F3} mm  {ml.AngleDeg:F1}\u00b0";
            var tb = textFont.MeasureText(label, out var textBounds);
            var pad = 5f;
            var offy = -12f;

            canvas.DrawRoundRect(midX - tb / 2 - pad, midY + offy - textBounds.Height - pad,
                tb + pad * 2, textBounds.Height + pad * 2, 4, 4, bgPaint);
            canvas.DrawText(label, midX - tb / 2, midY + offy - pad + 1, SKTextAlign.Left, textFont, textPaint);
        }
    }

    private static void DrawArrowHead(SKCanvas canvas, SKPaint paint, SKPoint tip, float ux, float uy, float size)
    {
        var px = -uy; var py = ux; var w = size * 0.45f;
        using var path = new SKPath();
        path.MoveTo(tip);
        path.LineTo(tip.X + ux * size + px * w, tip.Y + uy * size + py * w);
        path.LineTo(tip.X + ux * size - px * w, tip.Y + uy * size - py * w);
        path.Close();
        canvas.DrawPath(path, paint);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_viewModel == null) return;
        var pos = e.GetPosition(this);
        _viewModel.Viewport.ZoomAt(e.Delta.Y > 0 ? 1.15f : 1 / 1.15f, (float)pos.X, (float)pos.Y);
        _viewModel.UpdateZoomDisplay();
        NoteInteraction();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_viewModel == null) return;
        var props = e.GetCurrentPoint(this).Properties;
        var pos = e.GetPosition(this);

        if (_viewModel.IsMeasureMode && props.IsLeftButtonPressed)
        {
            var world = _viewModel.Viewport.ScreenToWorld((float)pos.X, (float)pos.Y);
            _viewModel.OnMeasureClick(world.X, world.Y);
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2) { _viewModel.FitToViewCommand.Execute(null); e.Handled = true; return; }
        if (props.IsLeftButtonPressed)
        {
            // 클릭하면 DRC 마커 해제 (새 빈 리스트로 교체, 원본 손상 방지)
            if (_viewModel.DrcMarkers.Count > 0)
            {
                _viewModel.DrcMarkers = new List<SkiaSharp.SKPoint>();
                InvalidateVisual();
            }
            _viewModel.Viewport.BeginPan((float)pos.X, (float)pos.Y);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_viewModel == null) return;
        var pos = e.GetPosition(this);
        if (_viewModel.Viewport.Pan((float)pos.X, (float)pos.Y))
        {
            NoteInteraction();
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _viewModel?.Viewport.EndPan();
        EndInteraction();
    }

    protected override Size MeasureOverride(Size availableSize) => availableSize;
}
