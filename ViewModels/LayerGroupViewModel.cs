using System.Collections.ObjectModel;

namespace GerberViewer.ViewModels;

public class LayerGroupViewModel
{
    public required string GroupName { get; init; }
    public ObservableCollection<LayerItemViewModel> Items { get; } = new();
}
