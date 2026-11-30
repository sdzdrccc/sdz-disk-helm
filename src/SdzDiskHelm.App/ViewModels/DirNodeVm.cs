using System.Collections.ObjectModel;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

/// <summary>目录清单的“结构”视图节点：按卷 → 目录层级组织，中间层只做汇总。</summary>
public sealed class DirNodeVm
{
    public DirNodeVm(string name, string fullPath, bool isRoot = false)
    {
        Name = name;
        FullPath = fullPath;
        IsExpanded = isRoot;
    }

    public string Name { get; }

    public string FullPath { get; }

    public PlanItem? Item { get; set; }

    public ObservableCollection<DirNodeVm> Children { get; } = new();

    public bool IsExpanded { get; set; }

    public long SizeBytes { get; private set; }

    public int ItemCount { get; private set; }

    public bool IsGroup => Item is null;

    public string SizeText => PlanItem.FormatSize(SizeBytes);

    public string AppText => Item?.Observation.AppName is { Length: > 0 } name
        && !string.Equals(name, Name, StringComparison.OrdinalIgnoreCase)
            ? name
            : "";

    public string TypeText => Item is null ? "" : Item.Observation.ContentType.Display();

    public string BadgeText => Item is null ? $"{ItemCount} 项" : Item.Confidence.Display();

    public string Tip => FullPath;

    public void SetTotals(long bytes, int count)
    {
        SizeBytes = bytes;
        ItemCount = count;
    }
}
