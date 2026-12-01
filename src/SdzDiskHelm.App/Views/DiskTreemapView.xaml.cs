using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SdzDiskHelm.App.ViewModels;

namespace SdzDiskHelm.App.Views;

public partial class DiskTreemapView : UserControl
{
    public DiskTreemapView() => InitializeComponent();

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (DataContext is DiskTreemapViewModel vm)
        {
            vm.Resize(e.NewSize.Width, e.NewSize.Height);
        }
    }

    private async void OnTileClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TreemapTileVm tile
            && DataContext is DiskTreemapViewModel vm)
        {
            await vm.DrillDownAsync(tile);
            e.Handled = true;
        }
    }
}
