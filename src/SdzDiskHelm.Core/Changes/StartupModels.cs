using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Changes;

public sealed class StartupEntry
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required StartupSource Source { get; init; }
    public required ChangeScope Scope { get; init; }
    public string? ExecutablePath { get; init; }
    public string Publisher { get; init; } = "";
    public SignatureState Signature { get; init; } = SignatureState.Unknown;
    public bool IsEnabled { get; init; } = true;
    public bool StateKnown { get; init; } = true;
    public bool CanToggle { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Unknown;
    public List<string> Evidence { get; init; } = new();
    public ChangeTarget? Target { get; init; }
    public ChangeValue Before { get; init; } = new() { Exists = false };
    public string ReadOnlyReason { get; init; } = "";

    public ChangeItem ToChangeItem(bool enable)
    {
        if (Target is null)
        {
            throw new InvalidOperationException("该项不可变更。");
        }

        var after = Target.Kind == ChangeKind.StartupApproval
            ? new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(enable) }
            : new ChangeValue { Exists = true, Integer = enable ? 1 : 0 };

        return new ChangeItem
        {
            Title = Name,
            Summary = Command,
            Kind = Target.Kind,
            Scope = Scope,
            Target = Target,
            Before = Before,
            After = after,
            Risk = Risk,
            Evidence = Evidence.ToList(),
            Preconditions = new List<string>
            {
                "目标当前状态与扫描时一致",
                Scope == ChangeScope.AllUsers || Target.Kind == ChangeKind.ScheduledTaskState
                    ? "允许弹出一次管理员确认（UAC）"
                    : "无需管理员权限",
            },
            UndoNote = Target.Kind == ChangeKind.StartupApproval
                ? "撤销会写回改动前的 StartupApproved 原始值；改动前不存在则删除该值。"
                : "撤销会恢复计划任务的启用状态；任务 XML 已留底。",
        };
    }
}

public sealed class StartupScanResult
{
    public List<StartupEntry> Entries { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
}
