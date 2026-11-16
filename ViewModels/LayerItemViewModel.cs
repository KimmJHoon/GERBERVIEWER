using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GerberViewer.Models;
using SkiaSharp;

namespace GerberViewer.ViewModels;

public partial class LayerItemViewModel : ViewModelBase
{
    private readonly GerberLayer _layer;

    public LayerItemViewModel(GerberLayer layer)
    {
        _layer = layer;
        _isVisible = layer.IsVisible;
        _colorHex = SKColorToHex(layer.Color);
    }

    public GerberLayer Layer => _layer;
    public string FileName => _layer.FileName;
    public string DisplayName => _layer.DisplayName;
    public LayerType LayerType => _layer.LayerType;
    public LayerGroup Group => _layer.Group;

    [ObservableProperty]
    private bool _isVisible;

    [ObservableProperty]
    private string _colorHex;

    partial void OnIsVisibleChanged(bool value)
    {
        _layer.IsVisible = value;
        VisibilityChanged?.Invoke();
    }

    public event Action? VisibilityChanged;
    public event Action? ColorChanged;
    public event Action? RemoveRequested;
    public event Func<LayerItemViewModel, Task>? ColorPickRequested;

    [RelayCommand]
    private void ToggleVisibility() => IsVisible = !IsVisible;

    [RelayCommand]
    private void Remove() => RemoveRequested?.Invoke();

    [RelayCommand]
    private async Task PickColor()
    {
        if (ColorPickRequested != null)
            await ColorPickRequested.Invoke(this);
    }

    /// <summary>
    /// Apply a new color from external source (color picker).
    /// </summary>
    public void SetColor(byte r, byte g, byte b)
    {
        var newColor = new SKColor(r, g, b, 255);
        _layer.Color = newColor;
        ColorHex = SKColorToHex(newColor);
        ColorChanged?.Invoke();
    }

    private static string SKColorToHex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
}
