using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GerberViewer.ViewModels;

namespace GerberViewer.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);

        // Wire color picker and settings file browser after DataContext is set
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.LayerPanel.ColorPickRequested += OnColorPickRequested;
                vm.Settings.BrowseFileRequested += OnBrowseFileRequested;
            }
        };
    }

    private async Task OnColorPickRequested(LayerItemViewModel layerVm)
    {
        // Parse current color
        var hex = layerVm.ColorHex.TrimStart('#');
        byte.TryParse(hex[0..2], System.Globalization.NumberStyles.HexNumber, null, out var cr);
        byte.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out var cg);
        byte.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out var cb);
        var currentColor = Color.FromRgb(cr, cg, cb);

        var picker = new ColorPickerPopup(currentColor)
        {
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var result = await picker.ShowDialog<Color?>(this);
        if (result is Color color)
        {
            layerVm.SetColor(color.R, color.G, color.B);
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var files = e.Data.GetFiles();
        if (files == null) return;

        var vm = DataContext as MainViewModel;
        if (vm == null) return;

        // Files and folders dropped together are opened as one board
        var paths = files.Select(item => item.Path.LocalPath).ToList();
        if (paths.Count > 0)
            await vm.OpenPaths(paths);
    }

    private async Task<string?> OnBrowseFileRequested(string title, string? filter)
    {
        bool isSave = filter?.Contains("save") == true;
        filter = filter?.Replace("|save", "");

        if (isSave)
        {
            var result = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = title,
                FileTypeChoices = ParseFileFilter(filter),
                DefaultExtension = "json",
            });
            return result?.Path.LocalPath;
        }
        else
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter = ParseFileFilter(filter),
            });
            return files.Count > 0 ? files[0].Path.LocalPath : null;
        }
    }

    private static FilePickerFileType[] ParseFileFilter(string? filter)
    {
        if (string.IsNullOrEmpty(filter))
            return new[] { FilePickerFileTypes.All };

        var parts = filter.Split('|');
        if (parts.Length < 2)
            return new[] { FilePickerFileTypes.All };

        return new[]
        {
            new FilePickerFileType(parts[0])
            {
                Patterns = parts[1].Split(';')
            },
            FilePickerFileTypes.All,
        };
    }

    protected override async void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (e.Key == Key.O && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            await ShowOpenDialog();
    }

    private async void OnOpenClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        => await ShowOpenDialog();

    private async Task ShowOpenDialog()
    {
        {
            var vm = DataContext as MainViewModel;
            if (vm == null) return;

            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Open Gerber Files",
                AllowMultiple = true,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Gerber/Drill Files")
                    {
                        Patterns = new[] { "*.zip", "*.pho", "*.gbr", "*.ger", "*.gdo", "*.drl", "*.pun", "*.map" },
                    },
                    FilePickerFileTypes.All,
                }
            });

            if (files.Count > 0)
                await vm.OpenPaths(files.Select(f => f.Path.LocalPath).ToList());
        }
    }
}
