using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SdzDiskHelm.App.ViewModels;

namespace SdzDiskHelm.App.Views;

public partial class AppManagerView : UserControl
{
    public AppManagerView() => InitializeComponent();

    /// <summary>点行内空白处展开/收起详情；点在图标按钮或箭头上时不处理。</summary>
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) is not null)
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: AppEntryVm vm })
        {
            vm.IsExpanded = !vm.IsExpanded;
            e.Handled = true;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match)
            {
                return match;
            }

            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }

        return null;
    }
}
