namespace SdzDiskHelm.Core.Model;

/// <summary>目录观测结果（设计文档 §6.2）。扫描器只读产生，规则引擎只读消费。</summary>
public sealed class DirectoryObservation
{
    public string Path { get; set; } = "";
    public string VolumeId { get; set; } = "";
    public string? ParentPath { get; set; }
    public long SizeBytes { get; set; }
    public int FileCount { get; set; }
    public int DirectoryCount { get; set; }
    public DateTimeOffset? LastWriteFrom { get; set; }
    public DateTimeOffset? LastWriteTo { get; set; }
    public bool IsReparsePoint { get; set; }
    public ScanState ScanState { get; set; } = ScanState.Complete;

    /// <summary>子树中因权限不足未能统计的目录数，用于标记扫描不完整。</summary>
    public int DeniedDirectories { get; set; }

    /// <summary>子树中因 Junction/符号链接被跳过的链接数。</summary>
    public int SkippedLinks { get; set; }

    /// <summary>目录入口名（仅根目录收集，用于目录签名证据）。</summary>
    public List<string> ChildNames { get; set; } = new();

    public string? MatchedRuleId { get; set; }
    public string? AppId { get; set; }
    public string? AppName { get; set; }
    public ContentType ContentType { get; set; } = ContentType.Unknown;
    public string Purpose { get; set; } = "";
    public string MatchEvidence { get; set; } = "";
    public Confidence Confidence { get; set; } = Confidence.Unknown;
    public bool Regenerable { get; set; }
    public Sensitivity Sensitivity { get; set; } = Sensitivity.Medium;
    public bool Migratable { get; set; } = true;

    /// <summary>名称回退：用于界面在无归属时显示目录名。</summary>
    public string DisplayName =>
        !string.IsNullOrWhiteSpace(AppName)
            ? AppName!
            : System.IO.Path.GetFileName(Path.TrimEnd('\\')) is { Length: > 0 } name
                ? name
                : Path;
}
