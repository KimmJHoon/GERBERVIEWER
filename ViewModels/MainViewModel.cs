using System.IO.Compression;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GerberViewer.Models;
using GerberViewer.Parsing;
using GerberViewer.Rendering;
using SkiaSharp;

namespace GerberViewer.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    public LayerPanelViewModel LayerPanel { get; } = new();
    public SettingsViewModel Settings { get; } = new();
    public ChecklistViewModel Checklist { get; } = new();

    [ObservableProperty]
    private int _selectedTabIndex;

    [ObservableProperty]
    private string _statusText = "Ready";

    [ObservableProperty]
    private string _cursorPosition = "";

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _zoomPercent = "100%";

    [ObservableProperty]
    private double _zoomSliderValue = 50;

    private bool _updatingZoom;

    public ViewportController Viewport { get; } = new();

    public event Action? InvalidateCanvas;

    public void RequestInvalidate() => InvalidateCanvas?.Invoke();

    partial void OnZoomSliderValueChanged(double value)
    {
        if (_updatingZoom) return;

        // Slider 0..100 → zoom factor: exponential scale
        // 0=0.01x, 50=1x, 100=100x
        var t = value / 100.0;
        var newZoom = Math.Pow(10, (t - 0.5) * 4); // range ~0.01 to ~100
        var currentZoom = Math.Abs(Viewport.Matrix.ScaleX);
        if (currentZoom <= 0) return;

        var factor = (float)(newZoom / currentZoom);
        Viewport.ZoomAt(factor, _viewWidth / 2, _viewHeight / 2);
        UpdateZoomDisplay();
        InvalidateCanvas?.Invoke();
    }

    public void UpdateZoomDisplay()
    {
        var zoom = Math.Abs(Viewport.Matrix.ScaleX);
        ZoomPercent = $"{zoom * 100:F0}%";

        // Sync slider without triggering OnZoomSliderValueChanged
        _updatingZoom = true;
        var t = (Math.Log10(Math.Max(zoom, 0.001)) / 4.0) + 0.5;
        ZoomSliderValue = Math.Clamp(t * 100, 0, 100);
        _updatingZoom = false;
    }

    public MainViewModel()
    {
        LayerPanel.LayerChanged += () =>
        {
            InvalidateCanvas?.Invoke();
            UpdateChecklistReadiness();
        };

        Settings.DataChanged += () => UpdateChecklistReadiness();

        Checklist.SetSettingsRef(Settings);
        Checklist.SetContextFactory(CreateDrcContext);
        Checklist.ShowMarkers += (points) =>
        {
            // 복사본을 만들어서 저장 (원본 리스트와 참조 분리)
            DrcMarkers = new List<SKPoint>(points);

            if (DrcMarkers.Count > 0)
                FitToView();

            SelectedTabIndex = 0;
            InvalidateCanvas?.Invoke();
        };
    }

    private void UpdateChecklistReadiness()
    {
        bool hasGerber = LayerPanel.Layers.Count > 0;
        bool hasAsc = Settings.LoadedAscDesign != null;
        bool hasRules = Settings.LoadedRuleSet != null;
        Checklist.UpdateReadiness(hasGerber, hasAsc, hasRules);
    }

    /// <summary>
    /// Close the board: remove every layer together with the measurements
    /// and DRC markers drawn on it. The loaded ASC and rule set are kept.
    /// </summary>
    [RelayCommand]
    private void CloseAll()
    {
        LayerPanel.Clear();
        MeasureLines.Clear();
        _measureStart = null;
        DrcMarkers = new List<SKPoint>();
        Viewport.Reset();
        UpdateZoomDisplay();
        UpdateChecklistReadiness();
        StatusText = "Closed";
        InvalidateCanvas?.Invoke();
    }

    /// <summary>DRC 검사 실행용 컨텍스트 생성 (ASC↔Gerber 좌표 자동 정렬)</summary>
    public DrcContext CreateDrcContext()
    {
        var ctx = new DrcContext
        {
            Layers = LayerPanel.Layers.Select(vm => vm.Layer).ToList(),
            AscData = Settings.LoadedAscDesign
        };

        // ASC 좌표를 Gerber 좌표로 정렬
        ctx.AlignAscToGerber();

        return ctx;
    }

    [RelayCommand]
    public async Task OpenFile(string path)
    {
        if (string.IsNullOrEmpty(path)) return;


        IsLoading = true;
        StatusText = "Loading...";

        try
        {
            bool isAsc = path.EndsWith(".asc", StringComparison.OrdinalIgnoreCase);

            // Reset state for new file (an ASC leaves the Gerber view as it is)
            if (!isAsc)
            {
                Viewport.FlipY = true;
                Viewport.Reset();
            }

            if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                await LoadZipAsync(path);
            }
            else if (isAsc)
            {
                Settings.AscFilePath = path;
                try
                {
                    var parser = new AscParser();
                    Settings.LoadedAscDesign = parser.Parse(path);
                    Settings.AscStatus = $"✓ 부품 {Settings.LoadedAscDesign.Components.Count}개, 넷 {Settings.LoadedAscDesign.Signals.Count}개";
                    StatusText = $"ASC loaded: {Settings.LoadedAscDesign.Components.Count} components";
                    UpdateChecklistReadiness();
                }
                catch (Exception ex)
                {
                    StatusText = $"ASC load error: {ex.Message}";
                }
                return; // ASC는 Gerber 뷰포트 조작 불필요
            }
            else
            {
                await LoadSingleFileAsync(path);
            }

            FitToView();
            StatusText = $"Loaded {LayerPanel.Layers.Count} layers";
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// Open several files and/or folders at once. A folder stands for the
    /// files directly inside it. Two or more Gerber/drill files are loaded as
    /// one board (replacing what was open), so their names can be read together.
    /// </summary>
    public async Task OpenPaths(IReadOnlyList<string> paths)
    {
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
                files.AddRange(Directory.GetFiles(path).OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
            else if (File.Exists(path))
                files.Add(path);
        }

        bool IsArchiveOrAsc(string f) =>
            f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            f.EndsWith(".asc", StringComparison.OrdinalIgnoreCase);

        var boardFiles = files
            .Where(f => !IsArchiveOrAsc(f) && LayerClassifier.Classify(Path.GetFileName(f)) != null)
            .ToList();
        var others = files.Where(IsArchiveOrAsc).ToList();

        // A folder full of board files: its zip copies are not opened on top of them.
        if (boardFiles.Count >= 2)
            others = others.Where(f => !f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)).ToList();

        if (boardFiles.Count == 1)
        {
            await OpenFile(boardFiles[0]);
        }
        else if (boardFiles.Count >= 2)
        {
            IsLoading = true;
            StatusText = "Loading...";
            try
            {
                Viewport.FlipY = true;
                Viewport.Reset();
                LayerPanel.Clear();

                var layers = await Task.Run(() =>
                {
                    var entries = boardFiles
                        .Concat(files.Where(f => LayerClassifier.IsApertureTable(f)))
                        .Select(f => (Path.GetFileName(f), File.ReadAllBytes(f)))
                        .ToList();
                    return LoadEntries(entries);
                });
                foreach (var layer in layers)
                    LayerPanel.AddLayer(layer);

                FitToView();
                StatusText = $"Loaded {LayerPanel.Layers.Count} layers";
            }
            catch (Exception ex)
            {
                StatusText = $"Error: {ex.Message}";
            }
            finally
            {
                IsLoading = false;
            }
        }

        foreach (var other in others)
            await OpenFile(other);
    }

    private async Task LoadZipAsync(string zipPath)
    {
        LayerPanel.Clear();

        var layers = await Task.Run(() =>
        {
            // Read all ZIP entries into memory sequentially (ZipArchive is NOT thread-safe)
            var entries = new List<(string FileName, byte[] Data)>();

            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (LayerClassifier.Classify(entry.Name) == null &&
                        !LayerClassifier.IsApertureTable(entry.Name)) continue;

                    using var stream = entry.Open();
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    entries.Add((entry.Name, ms.ToArray()));
                }
            }

            return LoadEntries(entries);
        });

        // Add the layers here, on the UI thread, so that they are in place
        // before the caller fits the view to them.
        foreach (var layer in layers)
            LayerPanel.AddLayer(layer);
    }

    /// <summary>
    /// Parse a set of files that belong to one board and add them as layers.
    /// Runs on a background thread.
    /// </summary>
    private static List<GerberLayer> LoadEntries(List<(string FileName, byte[] Data)> entries)
    {
            // A separate aperture list, for RS-274-D files that define no apertures
            IReadOnlyDictionary<int, ApertureDefinition>? apertureTable = null;
            var tableEntry = entries.FirstOrDefault(e => LayerClassifier.IsApertureTable(e.FileName));
            if (tableEntry.Data != null)
            {
                var table = ApertureTableParser.Parse(System.Text.Encoding.ASCII.GetString(tableEntry.Data));
                if (table.Count > 0) apertureTable = table;
            }
            entries = entries.Where(e => !LayerClassifier.IsApertureTable(e.FileName)).ToList();

            // Step 1: Classify the files together, so the set decides which copper layer is the bottom
            var classified = LayerClassifier.ClassifyAll(entries.Select(e => e.FileName));
            var entryBuffers = new List<(string FileName, string DisplayName, LayerType Type, byte[] Data)>();
            foreach (var (fileName, data) in entries)
            {
                var result = classified[fileName];
                if (result == null) continue;
                entryBuffers.Add((fileName, result.DisplayName, result.Type, data));
            }

            // Step 2: Detect Gerber units from first Gerber file (for drill hint)
            bool gerberIsMetric = true;
            foreach (var buf in entryBuffers)
            {
                if (buf.Type != LayerType.Drill)
                {
                    var header = System.Text.Encoding.ASCII.GetString(buf.Data, 0, Math.Min(500, buf.Data.Length));
                    if (header.Contains("MOIN")) gerberIsMetric = false;
                    else if (header.Contains("MOMM")) gerberIsMetric = true;
                    break;
                }
            }

            // Step 3: Parse in parallel
            var layers = new List<GerberLayer>();

            Parallel.ForEach(entryBuffers, buf =>
            {
                using var ms = new MemoryStream(buf.Data);

                List<GerberPrimitive> primitives;
                if (buf.Type == LayerType.Drill)
                {
                    var dp = new DrillParser { GerberIsMetric = gerberIsMetric };
                    primitives = dp.Parse(ms);
                }
                else
                {
                    primitives = new GerberParser { ExternalApertures = apertureTable }.Parse(ms);
                }

                if (primitives.Count == 0) return;

                var layer = new GerberLayer
                {
                    FileName = buf.FileName,
                    DisplayName = buf.DisplayName,
                    LayerType = buf.Type,
                    Order = LayerClassifier.GetDefaultOrder(buf.Type),
                    Color = GerberLayer.GetDefaultColor(buf.Type),
                    Primitives = primitives,
                };

                layer.Picture = GerberRenderer.BuildPicture(layer);

                lock (layers)
                {
                    layers.Add(layer);
                }
            });

            layers.Sort((a, b) => a.Order.CompareTo(b.Order));
            return layers;
    }

    private async Task LoadSingleFileAsync(string filePath)
    {
        var loaded = await Task.Run(GerberLayer? () =>
        {
            var fileName = Path.GetFileName(filePath);
            var result = LayerClassifier.Classify(fileName);
            var layerType = result?.Type ?? LayerType.Other;
            var displayName = result?.DisplayName ?? Path.GetFileNameWithoutExtension(fileName);

            List<GerberPrimitive> primitives;
            if (layerType == LayerType.Drill)
            {
                var parser = new DrillParser();
                primitives = parser.Parse(filePath);
            }
            else
            {
                // An aperture list next to the file serves RS-274-D Gerber
                IReadOnlyDictionary<int, ApertureDefinition>? apertureTable = null;
                var folder = Path.GetDirectoryName(filePath);
                var tablePath = folder == null ? null : Directory.GetFiles(folder, "*.map").FirstOrDefault();
                if (tablePath != null)
                {
                    var table = ApertureTableParser.Parse(File.ReadAllText(tablePath));
                    if (table.Count > 0) apertureTable = table;
                }

                var parser = new GerberParser { ExternalApertures = apertureTable };
                primitives = parser.Parse(filePath);
            }

            if (primitives.Count == 0) return null;

            var layer = new GerberLayer
            {
                FileName = fileName,
                DisplayName = displayName,
                LayerType = layerType,
                Order = LayerClassifier.GetDefaultOrder(layerType),
                Color = GerberLayer.GetDefaultColor(layerType),
                Primitives = primitives,
            };

            layer.Picture = GerberRenderer.BuildPicture(layer);

            return layer;
        });

        // Added on the UI thread, before the caller fits the view
        if (loaded != null) LayerPanel.AddLayer(loaded);
    }

    private float _viewWidth, _viewHeight;

    public void SetViewSize(float width, float height)
    {
        _viewWidth = width;
        _viewHeight = height;
    }

    [RelayCommand]
    private void FitToView()
    {
        var totalBounds = SKRect.Empty;
        foreach (var vm in LayerPanel.Layers)
        {
            if (vm.Layer.Picture != null)
            {
                if (totalBounds.IsEmpty)
                    totalBounds = vm.Layer.Bounds;
                else
                    totalBounds = SKRect.Union(totalBounds, vm.Layer.Bounds);
            }
        }

        Viewport.FitToView(totalBounds, _viewWidth, _viewHeight);
        UpdateOrigin();
        UpdateZoomDisplay();
        InvalidateCanvas?.Invoke();
    }

    [RelayCommand]
    private void ZoomIn()
    {
        Viewport.ZoomAt(1.3f, _viewWidth / 2, _viewHeight / 2);
        UpdateZoomDisplay();
        InvalidateCanvas?.Invoke();
    }

    [RelayCommand]
    private void ZoomOut()
    {
        Viewport.ZoomAt(1 / 1.3f, _viewWidth / 2, _viewHeight / 2);
        UpdateZoomDisplay();
        InvalidateCanvas?.Invoke();
    }

    // ── DRC Markers ────────────────────────────────────────
    public List<SKPoint> DrcMarkers { get; set; } = new();

    // ── Measure Tool ──────────────────────────────────────
    [ObservableProperty]
    private bool _isMeasureMode;

    [ObservableProperty]
    private string _measureButtonBg = "#383838";

    [ObservableProperty]
    private string _measureButtonFg = "#CCC";

    public record MeasureLine(SKPoint StartWorld, SKPoint EndWorld, float DistanceMm, float AngleDeg);
    public List<MeasureLine> MeasureLines { get; } = new();

    private SKPoint? _measureStart;

    [RelayCommand]
    private void ToggleMeasure()
    {
        IsMeasureMode = !IsMeasureMode;
        _measureStart = null;
        if (IsMeasureMode)
        {
            StatusText = "Measure: click start point";
            MeasureButtonBg = "#E0D800";
            MeasureButtonFg = "#000";
        }
        else
        {
            StatusText = $"Loaded {LayerPanel.Layers.Count} layers";
            MeasureButtonBg = "#383838";
            MeasureButtonFg = "#CCC";
        }
        InvalidateCanvas?.Invoke();
    }

    [RelayCommand]
    private void ClearMeasure()
    {
        MeasureLines.Clear();
        _measureStart = null;
        InvalidateCanvas?.Invoke();
    }

    public void OnMeasureClick(float worldX, float worldY)
    {
        if (!IsMeasureMode) return;

        if (_measureStart == null)
        {
            _measureStart = new SKPoint(worldX, worldY);
            StatusText = "Measure: click end point";
        }
        else
        {
            var start = _measureStart.Value;
            var end = new SKPoint(worldX, worldY);
            var dx = end.X - start.X;
            var dy = end.Y - start.Y;
            var dist = (float)Math.Sqrt(dx * dx + dy * dy);
            var angle = (float)(Math.Atan2(dy, dx) * 180 / Math.PI);

            MeasureLines.Add(new MeasureLine(start, end, dist, angle));
            _measureStart = null;
            StatusText = $"Distance: {dist:F3} mm, Angle: {angle:F1}°";
            InvalidateCanvas?.Invoke();
        }
    }

    [RelayCommand]
    private void ShowAll() { LayerPanel.ShowAll(); InvalidateCanvas?.Invoke(); }

    [RelayCommand]
    private void ShowTop() { LayerPanel.ShowTopOnly(); InvalidateCanvas?.Invoke(); }

    [RelayCommand]
    private void ShowBottom() { LayerPanel.ShowBottomOnly(); InvalidateCanvas?.Invoke(); }

    [RelayCommand]
    private void ToggleFlipY()
    {
        Viewport.ToggleFlipY();
        FitToView();
    }

    /// <summary>
    /// Origin offset — set to Board Outline's bottom-left corner
    /// so coordinates display relative to the PCB origin (0,0).
    /// </summary>
    private float _originX, _originY;

    private void UpdateOrigin()
    {
        // Find Board Outline layer bounds for origin
        foreach (var vm in LayerPanel.Layers)
        {
            if (vm.LayerType == LayerType.BoardOutline && vm.Layer.Bounds != SKRect.Empty)
            {
                _originX = vm.Layer.Bounds.Left;
                _originY = vm.Layer.Bounds.Top;
                return;
            }
        }

        // Fallback: use total bounds
        var totalBounds = SKRect.Empty;
        foreach (var vm in LayerPanel.Layers)
        {
            if (vm.Layer.Picture != null)
            {
                if (totalBounds.IsEmpty) totalBounds = vm.Layer.Bounds;
                else totalBounds = SKRect.Union(totalBounds, vm.Layer.Bounds);
            }
        }
        if (!totalBounds.IsEmpty)
        {
            _originX = totalBounds.Left;
            _originY = totalBounds.Top;
        }
    }

    public void UpdateCursorPosition(float worldX, float worldY)
    {
        var x = worldX - _originX;
        var y = worldY - _originY;
        CursorPosition = $"X: {x:F3}   Y: {y:F3}  mm";
    }
}
