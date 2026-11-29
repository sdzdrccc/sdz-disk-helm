using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Export;

/// <summary>导出报告模型：界面、Markdown 与 JSON 均消费同一份数据（设计文档 §10.4）。</summary>
public sealed class PlanReport
{
    public required DiskSpecification Specification { get; init; }
    public required IReadOnlyList<VolumeRecord> Volumes { get; init; }
    public required IReadOnlyList<PlanItem> Items { get; init; }
    public required ScanMeta Scan { get; init; }
    public DateTimeOffset GeneratedAt { get; init; } = DateTimeOffset.Now;
}
