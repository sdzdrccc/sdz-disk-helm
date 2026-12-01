using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Changes;

/// <summary>右键菜单项的注册方式：COM Shell 扩展（按 CLSID 阻止）或静态动词（写 LegacyDisable）。</summary>
public enum ContextMenuKind
{
    ShellExtension,
    StaticVerb,
}

/// <summary>菜单项出现在资源管理器的哪个位置。</summary>
public enum ContextMenuPlace
{
    AllFiles,
    Directory,
    DirectoryBackground,
    DesktopBackground,
    Drive,
    Folder,
    AllFilesystemObjects,
    Library,
    ThisPc,
    RecycleBin,
    Other,
}

public sealed class ContextMenuItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required ContextMenuKind Kind { get; init; }
    public required ContextMenuPlace Place { get; init; }
    public ChangeScope Scope { get; init; } = ChangeScope.AllUsers;
    public string Clsid { get; init; } = "";
    public string ExecutablePath { get; init; } = "";
    public string Publisher { get; init; } = "";
    public bool IsEnabled { get; init; } = true;
    public bool CanToggle { get; init; }

    /// <summary>阻止表里有该 CLSID，但注册表中已找不到对应扩展——残留条目，可清理恢复。</summary>
    public bool IsOrphan { get; init; }

    /// <summary>注册项仍在，但它指向的组件文件已经不存在——失效扩展，右键点了也没有反应。</summary>
    public bool IsMissingComponent { get; init; }

    public string Location { get; init; } = "";
    public ChangeTarget? Target { get; init; }
    public ChangeValue Before { get; init; } = new() { Exists = false };
    public string ReadOnlyReason { get; init; } = "";
    public List<string> Evidence { get; init; } = new();

    /// <summary>
    /// 启用/禁用共用一条规则：禁用 = 写入阻止表条目（扩展）或 LegacyDisable（静态动词）；
    /// 启用 = 删除该条目。撤销就是把 Before 写回去。
    /// </summary>
    public ChangeItem ToChangeItem(bool enable)
    {
        if (Target is null)
        {
            throw new InvalidOperationException("该项不可变更。");
        }

        var after = enable
            ? new ChangeValue { Exists = false }
            : new ChangeValue { Exists = true, Text = "" };

        return new ChangeItem
        {
            Title = Name,
            Summary = Kind == ContextMenuKind.ShellExtension
                ? $"Shell 扩展 {Clsid}"
                : Location,
            Kind = Target.Kind,
            Scope = Scope,
            Target = Target,
            Before = Before,
            After = after,
            Risk = RiskLevel.Low,
            Evidence = Evidence.ToList(),
            Preconditions = new List<string>
            {
                "目标当前状态与扫描时一致",
                Scope == ChangeScope.AllUsers
                    ? "允许弹出一次管理员确认（UAC）"
                    : "无需管理员权限",
            },
            UndoNote = enable
                ? "撤销会重新写入阻止条目，恢复禁用状态。"
                : "撤销会删除本次写入的阻止条目；原本存在的值按备份写回。",
        };
    }
}

public sealed class ContextMenuScanResult
{
    public List<ContextMenuItem> Items { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
}

public static class ContextMenuChangeSetBuilder
{
    public static ChangeSet Build(IEnumerable<ContextMenuItem> items, bool enable)
    {
        var set = new ChangeSet { Feature = "contextmenu" };
        foreach (var item in items)
        {
            if (item.CanToggle && item.Target is not null)
            {
                set.Items.Add(item.ToChangeItem(enable));
            }
        }

        return set;
    }
}
