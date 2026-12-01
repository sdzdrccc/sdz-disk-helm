using System.Collections.ObjectModel;
using System.IO;
using SdzDiskHelm.Core.Layout;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Windows.Scanning;

namespace SdzDiskHelm.App.ViewModels;

/// <summary>空间地图：把磁盘扫描结果画成矩形树图，块面积对应目录占用。</summary>
public sealed class DiskTreemapViewModel : ObservableObject
{
    private MapNode? _root;
    private MapNode? _current;
    private bool _isDrilling;
    private double _canvasWidth = 900;
    private double _canvasHeight = 520;
    private string _statusText = "等待扫描";

    public DiskTreemapViewModel()
    {
        GoUpCommand = new RelayCommand(_ => GoUp(), _ => CanGoUp);
        GoRootCommand = new RelayCommand(_ => GoRoot(), _ => _root is not null);
    }

    public ObservableCollection<TreemapTileVm> Tiles { get; } = new();
    public ObservableCollection<string> Breadcrumbs { get; } = new();

    public RelayCommand GoUpCommand { get; }
    public RelayCommand GoRootCommand { get; }

    public bool CanGoUp => _current is not null && _current.Parent is not null && _current != _root;

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    /// <summary>面包屑文字：根节点已由「全部磁盘」按钮表示，不再重复。</summary>
    public string PathText =>
        Breadcrumbs.Count > 1 ? string.Join("  ›  ", Breadcrumbs.Skip(1)) : "";

    public bool IsDrilling
    {
        get => _isDrilling;
        private set => Set(ref _isDrilling, value);
    }

    /// <summary>扫描完成后由主视图模型喂数据。</summary>
    public void SetData(IReadOnlyList<DirectoryObservation> observations)
    {
        _root = BuildTree(observations);
        _current = _root;
        Refresh();
        GoUpCommand.RaiseCanExecuteChanged();
        GoRootCommand.RaiseCanExecuteChanged();
    }

    /// <summary>画布尺寸变化时重排，保持块面积比例。</summary>
    public void Resize(double width, double height)
    {
        if (width <= 1 || height <= 1)
        {
            return;
        }

        _canvasWidth = width;
        _canvasHeight = height;
        Refresh();
    }

    /// <summary>
    /// 下钻：优先用扫描观测里的子层级；观测没有子层级时（大目录多半如此），
    /// 现算该目录的直属子目录大小。
    /// </summary>
    public async Task DrillDownAsync(TreemapTileVm? tile)
    {
        if (tile is null)
        {
            return;
        }

        if (tile.Node.Children.Count == 0)
        {
            var path = tile.Node.Path;
            if (!Directory.Exists(path))
            {
                StatusText = "目录已不存在，无法下钻";
                return;
            }

            IsDrilling = true;
            StatusText = $"正在统计「{tile.Node.Name}」的子目录…";
            try
            {
                var children = await Task.Run(() => DirectorySizeCalculator.ListChildSizes(path));
                foreach (var child in children)
                {
                    tile.Node.Children.Add(new MapNode
                    {
                        Name = child.Name,
                        Path = System.IO.Path.Combine(path, child.Name),
                        SizeBytes = child.Bytes,
                    });
                }
            }
            finally
            {
                IsDrilling = false;
            }
        }

        _current = tile.Node;
        Refresh();
        GoUpCommand.RaiseCanExecuteChanged();
    }

    public void GoUp()
    {
        if (!CanGoUp || _current is null)
        {
            return;
        }

        _current = _current.Parent;
        Refresh();
        GoUpCommand.RaiseCanExecuteChanged();
    }

    public void GoRoot()
    {
        if (_root is null)
        {
            return;
        }

        _current = _root;
        Refresh();
        GoUpCommand.RaiseCanExecuteChanged();
    }

    public void GoBreadcrumb(int index)
    {
        if (_root is null || index < 0)
        {
            return;
        }

        var chain = new List<MapNode>();
        var node = _current;
        while (node is not null)
        {
            chain.Add(node);
            node = node.Parent;
        }

        chain.Reverse();
        if (index < chain.Count)
        {
            _current = chain[index];
            Refresh();
            GoUpCommand.RaiseCanExecuteChanged();
        }
    }

    private void Refresh()
    {
        Tiles.Clear();
        Breadcrumbs.Clear();

        if (_current is null)
        {
            StatusText = "尚未扫描，请先到「目录清单」页扫描磁盘";
            return;
        }

        var children = _current.Children.OrderByDescending(node => node.SizeBytes).ToList();
        var rects = TreemapLayout.Squarify(
            children.Select(node => (double)node.SizeBytes).ToList(),
            new TreemapRect(0, 0, _canvasWidth, _canvasHeight));

        for (var i = 0; i < children.Count; i++)
        {
            Tiles.Add(new TreemapTileVm(children[i], rects[i]));
        }

        var chain = new List<MapNode>();
        var cursor = _current;
        while (cursor is not null)
        {
            chain.Add(cursor);
            cursor = cursor.Parent;
        }

        chain.Reverse();
        foreach (var item in chain)
        {
            Breadcrumbs.Add(item.Name);
        }

        StatusText = children.Count == 0
            ? $"「{_current.Name}」没有更深的目录记录 · {PlanItem.FormatSize(_current.SizeBytes)}"
            : $"{children.Count} 个目录 · {PlanItem.FormatSize(_current.SizeBytes)}";
        OnPropertyChanged(nameof(PathText));
    }

    private static MapNode BuildTree(IReadOnlyList<DirectoryObservation> observations)
    {
        var root = new MapNode
        {
            Name = "全部磁盘",
            Path = "",
            SizeBytes = observations.Sum(obs => obs.SizeBytes),
        };

        var nodes = new Dictionary<string, MapNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var observation in observations)
        {
            nodes[observation.Path] = new MapNode
            {
                Name = observation.DisplayName,
                Path = observation.Path,
                SizeBytes = observation.SizeBytes,
                ContentType = observation.ContentType,
                FileCount = observation.FileCount,
            };
        }

        foreach (var observation in observations)
        {
            var node = nodes[observation.Path];
            if (!string.IsNullOrWhiteSpace(observation.ParentPath)
                && nodes.TryGetValue(observation.ParentPath, out var parent))
            {
                node.Parent = parent;
                parent.Children.Add(node);
            }
            else
            {
                node.Parent = root;
                root.Children.Add(node);
            }
        }

        return root;
    }
}

/// <summary>树图里的一个目录节点。</summary>
public sealed class MapNode
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public long SizeBytes { get; set; }
    public ContentType ContentType { get; set; }
    public int FileCount { get; set; }
    public MapNode? Parent { get; set; }
    public List<MapNode> Children { get; } = new();
}

/// <summary>一个矩形块：位置、颜色、文字与可点击的目录。</summary>
public sealed class TreemapTileVm
{
    public TreemapTileVm(MapNode node, TreemapRect rect)
    {
        Node = node;
        X = rect.X;
        Y = rect.Y;
        Width = rect.Width;
        Height = rect.Height;
        Fill = ColorFor(node.ContentType);
        Name = node.Name;
        SizeText = PlanItem.FormatSize(node.SizeBytes);
        ToolTip = $"{node.Name}\n{SizeText} · {node.FileCount} 个文件\n{node.Path}";
        HasChildren = node.Children.Count > 0;
        ShowName = rect.Width > 58 && rect.Height > 30;
        ShowSize = rect.Width > 58 && rect.Height > 50;
    }

    public MapNode Node { get; }
    public double X { get; }
    public double Y { get; }
    public double Width { get; }
    public double Height { get; }
    public string Fill { get; }
    public string Name { get; }
    public string SizeText { get; }
    public string ToolTip { get; }
    public bool HasChildren { get; }
    public bool ShowName { get; }
    public bool ShowSize { get; }

    private static string ColorFor(ContentType type) => type switch
    {
        ContentType.System => "#728AA8",
        ContentType.Application => "#2F6BFF",
        ContentType.Game => "#7C4DFF",
        ContentType.Project => "#0E9F6E",
        ContentType.Cache => "#C27803",
        ContentType.UserData => "#D64545",
        ContentType.Media => "#00A6B3",
        ContentType.Archive => "#8D6E63",
        _ => "#98A2B3",
    };
}
