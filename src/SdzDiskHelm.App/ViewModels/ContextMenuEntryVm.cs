using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.App.ViewModels;

public sealed class ContextMenuEntryVm : ObservableObject
{
    private readonly Action? _selectionChanged;
    private bool _isSelected;
    private bool _isEnabledNow;

    public ContextMenuEntryVm(ContextMenuItem item, Action? selectionChanged = null)
    {
        Item = item;
        _selectionChanged = selectionChanged;
        _isEnabledNow = item.IsEnabled;
    }

    public ContextMenuItem Item { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                _selectionChanged?.Invoke();
            }
        }
    }

    /// <summary>行内开关的显示值；确认被取消时复位到真实状态。</summary>
    public bool IsEnabledNow
    {
        get => _isEnabledNow;
        set => Set(ref _isEnabledNow, value);
    }

    public string Name => Item.Name;

    public string Description =>
        Item.Kind == ContextMenuKind.ShellExtension
            ? (Item.Publisher.Length > 0
                ? Item.Publisher
                : Item.ExecutablePath.Length > 0 ? Item.ExecutablePath : "未登记组件路径")
            : Item.Location;

    public string PlaceText => Item.Place switch
    {
        ContextMenuPlace.AllFiles => "文件",
        ContextMenuPlace.Directory => "文件夹",
        ContextMenuPlace.DirectoryBackground => "文件夹空白处",
        ContextMenuPlace.DesktopBackground => "桌面空白处",
        ContextMenuPlace.Drive => "磁盘",
        ContextMenuPlace.Folder => "文件夹通用",
        ContextMenuPlace.AllFilesystemObjects => "文件和文件夹通用项",
        ContextMenuPlace.Library => "库",
        ContextMenuPlace.ThisPc => "此电脑",
        ContextMenuPlace.RecycleBin => "回收站",
        _ => "其他",
    };

    public string KindText => Item.IsOrphan
        ? "残留"
        : Item.Kind == ContextMenuKind.ShellExtension ? "Shell 扩展" : "静态动词";

    public string BadgeText => Item.IsOrphan ? "残" : Item.Kind == ContextMenuKind.ShellExtension ? "扩" : "词";

    public string BadgeBackground => Item.IsOrphan
        ? "#FCEBEB"
        : Item.Kind == ContextMenuKind.ShellExtension ? "#EAF0FF" : "#E6F6EF";

    public string BadgeForeground => Item.IsOrphan
        ? "#D64545"
        : Item.Kind == ContextMenuKind.ShellExtension ? "#2F6BFF" : "#0E9F6E";

    public string StateText => !Item.IsEnabled
        ? (Item.IsOrphan ? "残留" : "已禁用")
        : "已启用";

    public string StateBrush => Item.IsOrphan ? "#D64545" : "#98A2B3";

    public bool ShowDisabledBadge => !Item.IsEnabled;
    public bool CanToggle => Item.CanToggle;

    public string DetailText
    {
        get
        {
            var lines = new List<string>
            {
                $"类型：{KindText}",
                $"位置：{Item.Location}",
            };
            if (Item.Clsid.Length > 0)
            {
                lines.Add($"CLSID：{Item.Clsid}");
            }

            if (Item.ExecutablePath.Length > 0)
            {
                lines.Add($"组件：{Item.ExecutablePath}");
            }

            if (Item.Publisher.Length > 0)
            {
                lines.Add($"发布者：{Item.Publisher}");
            }

            if (Item.ReadOnlyReason.Length > 0)
            {
                lines.Add($"说明：{Item.ReadOnlyReason}");
            }

            return string.Join("\n", lines);
        }
    }

    public bool Matches(string keyword) =>
        Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || Description.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || PlaceText.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || Item.Clsid.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
