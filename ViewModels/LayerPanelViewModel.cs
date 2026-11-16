using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GerberViewer.Models;

namespace GerberViewer.ViewModels;

public partial class LayerPanelViewModel : ViewModelBase
{
    public ObservableCollection<LayerItemViewModel> Layers { get; } = new();
    public ObservableCollection<LayerGroupViewModel> GroupedLayers { get; } = new();

    public event Action? LayerChanged;

    /// <summary>
    /// Raised when a layer requests a color picker.
    /// The View should handle this by showing a dialog.
    /// </summary>
    public event Func<LayerItemViewModel, Task>? ColorPickRequested;

    public void AddLayer(GerberLayer layer)
    {
        var vm = new LayerItemViewModel(layer);
        vm.VisibilityChanged += () => LayerChanged?.Invoke();
        vm.ColorChanged += () => LayerChanged?.Invoke();
        vm.RemoveRequested += () => RemoveLayer(vm);
        vm.ColorPickRequested += async (item) =>
        {
            if (ColorPickRequested != null)
                await ColorPickRequested.Invoke(item);
        };
        Layers.Add(vm);
        RebuildGroups();
    }

    public void RemoveLayer(LayerItemViewModel vm)
    {
        vm.Layer.Picture?.Dispose();
        Layers.Remove(vm);
        RebuildGroups();
        LayerChanged?.Invoke();
    }

    public void Clear()
    {
        foreach (var vm in Layers)
            vm.Layer.Picture?.Dispose();
        Layers.Clear();
        GroupedLayers.Clear();
    }

    private void RebuildGroups()
    {
        GroupedLayers.Clear();

        var groupOrder = new[] { "TOP", "INNER", "BOTTOM", "MECHANICAL", "DRILL" };
        var groups = new Dictionary<string, LayerGroupViewModel>();

        foreach (var layer in Layers)
        {
            var groupName = GetGroupName(layer.LayerType);

            if (!groups.TryGetValue(groupName, out var group))
            {
                group = new LayerGroupViewModel { GroupName = groupName };
                groups[groupName] = group;
            }
            group.Items.Add(layer);
        }

        // Add groups in defined order
        foreach (var name in groupOrder)
        {
            if (groups.TryGetValue(name, out var g))
            {
                GroupedLayers.Add(g);
                groups.Remove(name);
            }
        }
        // Add any remaining
        foreach (var g in groups.Values)
            GroupedLayers.Add(g);
    }

    private static string GetGroupName(LayerType type) => type switch
    {
        LayerType.TopCopper or LayerType.TopSoldermask or LayerType.TopSilkscreen => "TOP",
        LayerType.InnerCopper => "INNER",
        LayerType.BottomCopper or LayerType.BottomSoldermask or LayerType.BottomSilkscreen => "BOTTOM",
        LayerType.BoardOutline => "MECHANICAL",
        LayerType.Drill => "DRILL",
        _ => "OTHER",
    };

    public void ShowTopOnly()
    {
        foreach (var vm in Layers)
            vm.IsVisible = vm.Group == LayerGroup.Top || vm.LayerType == LayerType.BoardOutline || vm.LayerType == LayerType.Drill;
    }

    public void ShowBottomOnly()
    {
        foreach (var vm in Layers)
            vm.IsVisible = vm.Group == LayerGroup.Bottom || vm.LayerType == LayerType.BoardOutline || vm.LayerType == LayerType.Drill;
    }

    public void ShowAll()
    {
        foreach (var vm in Layers)
            vm.IsVisible = true;
    }
}
