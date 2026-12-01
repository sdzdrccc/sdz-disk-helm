using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.Windows.Changes;

public sealed class HelperJob
{
    public int Version { get; init; } = 1;
    public required string ChangeSetId { get; init; }
    public required string BackupDirectory { get; init; }
    public required List<ChangeItem> Items { get; init; }

    /// <summary>作业方向：false=apply，true=undo。中断恢复时据此决定合并方向。</summary>
    public bool Undo { get; init; }
}

public sealed class HelperResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = "";
    public List<HelperItemResult> Items { get; init; } = new();

    /// <summary>结果对应的方向：false=apply，true=undo。中断恢复时据此决定合并方向。</summary>
    public bool Undo { get; init; }
}

public sealed class HelperItemResult
{
    public required string Id { get; init; }
    public ChangeItemState State { get; init; }
    public string Error { get; init; } = "";
}
