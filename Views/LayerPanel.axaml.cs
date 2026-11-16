using Avalonia.Controls;
using Avalonia.Input;
using GerberViewer.ViewModels;

namespace GerberViewer.Views;

public partial class LayerPanel : UserControl
{
    public LayerPanel()
    {
        InitializeComponent();
    }

    private void OnColorSwatchClick(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Border border && border.Tag is LayerItemViewModel vm)
        {
            vm.PickColorCommand.Execute(null);
        }
    }
}
