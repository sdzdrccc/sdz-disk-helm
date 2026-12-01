using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Changes;

public sealed class ChangeItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public required string Title { get; init; }
    public string Summary { get; init; } = "";
    public required ChangeKind Kind { get; init; }
    public required ChangeScope Scope { get; init; }
    public required ChangeTarget Target { get; init; }
    public ChangeValue Before { get; init; } = new() { Exists = false };
    public required ChangeValue After { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Unknown;
    public List<string> Evidence { get; init; } = new();
    public List<string> Preconditions { get; init; } = new();
    public string UndoNote { get; init; } = "";
    public bool RequiresAdmin => Scope == ChangeScope.AllUsers || Target.Kind == ChangeKind.ScheduledTaskState;
    public ChangeItemState State { get; set; } = ChangeItemState.Pending;

    /// <summary>
    /// 该条是否已在系统上生效（随 JSON 持久化）。撤销候选只看它：
    /// 只有真正写入成功的项才可撤销，失败或从未执行的项不会被撤销。
    /// </summary>
    public bool Applied { get; set; }

    public string Error { get; set; } = "";
}
