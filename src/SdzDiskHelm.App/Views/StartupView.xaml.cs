using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SdzDiskHelm.App.ViewModels;

namespace SdzDiskHelm.App.Views;

public partial class StartupView : UserControl
{
    public StartupView() => InitializeComponent();

    /// <summary>
    /// 点行内空白处即可展开/收起详情；点在复选框、开关或箭头按钮上时不处理，交给控件自己。
    /// </summary>
    private void OnRowClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<ButtonBase>(source) is not null)
        {
            return;
        }

        if (sender is FrameworkElement { DataContext: StartupEntryVm vm })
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
