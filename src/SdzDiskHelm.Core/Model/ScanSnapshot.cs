namespace SdzDiskHelm.Core.Model;

/// <summary>上一次扫描的完整快照（设计文档 §7.5 可复现）：目录观测 + 元信息 + 扫描过的卷。</summary>
public sealed class ScanSnapshot
{
    public int Version { get; set; } = 1;

    public DateTimeOffset SavedAt { get; set; }

    public ScanMeta Meta { get; set; } = new();

    public List<string> ScannedVolumeIds { get; set; } = new();

    public List<DirectoryObservation> Observations { get; set; } = new();
}
