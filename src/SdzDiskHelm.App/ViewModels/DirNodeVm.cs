using System.Collections.ObjectModel;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

/// <summary>目录清单的“结构”视图节点：按卷 → 目录层级组织，中间层只做汇总。</summary>
public sealed class DirNodeVm : ObservableObject
{
    private bool _isExpanded;

    public DirNodeVm(string name, string fullPath, bool isRoot = false, bool isLazy = false, bool isPlaceholder = false)
    {
        Name = name;
        FullPath = fullPath;
        IsLazy = isLazy;
        IsPlaceholder = isPlaceholder;
        _isExpanded = isRoot;
    }

    public string Name { get; }

    public string FullPath { get; }

    public PlanItem? Item { get; set; }

    /// <summary>由“按需展开”生成的节点：未统计大小、没有归属信息。</summary>
    public bool IsLazy { get; }

    /// <summary>占位节点（展开箭头用的省略号，或“空/无权限”提示）。</summary>
    public bool IsPlaceholder { get; }

    /// <summary>子节点是否已经按需读取过，避免重复枚举。</summary>
    public bool ChildrenLoaded { get; set; }

    public ObservableCollection<DirNodeVm> Children { get; } = new();

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    public long SizeBytes { get; private set; }

    public int ItemCount { get; private set; }

    public bool IsGroup => Item is null;

    public string SizeText => IsLazy ? "—" : PlanItem.FormatSize(SizeBytes);

    public string AppText => Item?.Observation.AppName is { Length: > 0 } name
        && !string.Equals(name, Name, StringComparison.OrdinalIgnoreCase)
            ? name
            : "";

    public string TypeText => Item is null ? "" : Item.Observation.ContentType.Display();

    public string BadgeText => Item is null
        ? IsLazy ? "" : $"{ItemCount} 项"
        : Item.Confidence.Display();

    public string Tip => FullPath;

    public void SetTotals(long bytes, int count)
    {
        SizeBytes = bytes;
        ItemCount = count;
    }
}
