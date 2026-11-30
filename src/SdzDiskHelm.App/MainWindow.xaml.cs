using System.Windows;
using System.Windows.Controls;
using SdzDiskHelm.App.ViewModels;
using SdzDiskHelm.Windows.Installers;

namespace SdzDiskHelm.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainViewModel();
        AddHandler(TreeViewItem.ExpandedEvent, new RoutedEventHandler(OnTreeItemExpanded));
    }

    private void OnTreeItemExpanded(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is TreeViewItem { DataContext: DirNodeVm node } && DataContext is MainViewModel vm)
        {
            vm.EnsureChildrenLoaded(node);
        }
    }

    private void OnInstallerDragOver(object sender, DragEventArgs e)
    {
        var path = GetDroppedFile(e);
        e.Effects = path is not null && InstallerInspector.IsInstallerFile(path)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnInstallerDrop(object sender, DragEventArgs e)
    {
        var path = GetDroppedFile(e);
        if (DataContext is MainViewModel vm)
        {
            if (path is not null && InstallerInspector.IsInstallerFile(path))
            {
                vm.AnalyzeInstaller(path);
            }
            else if (path is not null)
            {
                vm.NotifyUnsupportedDrop();
            }
        }

        e.Handled = true;
    }

    private static string? GetDroppedFile(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files)
        {
            return null;
        }

        return files[0];
    }

    private void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (DataContext is MainViewModel vm)
        {
            vm.SelectNode(e.NewValue as DirNodeVm);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as MainViewModel)?.Dispose();
        base.OnClosed(e);
    }
}
