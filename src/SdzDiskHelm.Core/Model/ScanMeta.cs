namespace SdzDiskHelm.Core.Model;

/// <summary>一次扫描的元信息，导出与界面必须一致（设计文档 §7.5 / §10.4）。</summary>
public sealed class ScanMeta
{
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset FinishedAt { get; set; }
    public int CandidatesTotal { get; set; }
    public int CandidatesCompleted { get; set; }
    public int DeniedDirectories { get; set; }
    public int BusyDirectories { get; set; }
    public int SkippedLinks { get; set; }
    public bool Cancelled { get; set; }
    public bool IsComplete => !Cancelled && DeniedDirectories == 0 && BusyDirectories == 0 && SkippedLinks == 0;

    public string CompletenessText => IsComplete ? "完整" : "不完整";

    public string IncompleteReason
    {
        get
        {
            var parts = new List<string>();
            if (Cancelled)
            {
                parts.Add("扫描被取消");
            }

            if (DeniedDirectories > 0)
            {
                parts.Add($"{DeniedDirectories} 个目录权限不足");
            }

            if (BusyDirectories > 0)
            {
                parts.Add($"{BusyDirectories} 个目录扫描期间被占用或发生变化");
            }

            if (SkippedLinks > 0)
            {
                parts.Add($"{SkippedLinks} 个 Junction/符号链接未跟随");
            }

            return parts.Count == 0 ? "" : string.Join("；", parts);
        }
    }
}
