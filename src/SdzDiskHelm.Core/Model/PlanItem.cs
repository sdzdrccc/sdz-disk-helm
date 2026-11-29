namespace SdzDiskHelm.Core.Model;

/// <summary>方案条目（设计文档 §6.6 / §10）。第一版不包含删除动作和自动执行标志。</summary>
public sealed class PlanItem
{
    public required DirectoryObservation Observation { get; init; }
    public required PlanAction Action { get; init; }
    public RiskLevel Risk { get; init; } = RiskLevel.Unknown;
    public Confidence Confidence => Observation.Confidence;

    public string? TargetVolumeId { get; init; }
    public char? TargetDriveLetter { get; init; }
    public string? TargetPath { get; init; }

    /// <summary>为什么不符合规范；符合时为空。</summary>
    public string ReasonNotCompliant { get; init; } = "";

    /// <summary>规划器补充的说明（容量不足、无法识别等）。</summary>
    public string Note { get; init; } = "";

    public List<string> Preconditions { get; init; } = new();
    public List<string> Rollback { get; init; } = new();

    public bool RequiresConfirmation => Action != PlanAction.Keep;

    // ---- 方案七问（设计文档 §10.2），界面与导出一致消费 ----

    public string What => Observation.AppName is { Length: > 0 } name
        ? $"{name}（{Observation.ContentType.Display()}）"
        : $"{Observation.DisplayName}（{Observation.ContentType.Display()}）";

    public string Where => Observation.Path;

    public string WhyNotCompliant => Action switch
    {
        PlanAction.Keep => "符合规范，无需处理。",
        PlanAction.ManualReview => ReasonNotCompliant.Length > 0
            ? ReasonNotCompliant
            : "信息不足，需人工确认。",
        _ => ReasonNotCompliant,
    };

    public string Target => Action switch
    {
        PlanAction.Migrate => TargetPath is { Length: > 0 } path
            ? path
            : $"盘符 {TargetDriveLetter}",
        PlanAction.Keep => "保持当前位置",
        _ => "待人工确认",
    };

    public string ConfidenceAndRisk => $"置信度 {Confidence.Display()}，风险 {Risk.Display()}";

    public string PreconditionsText => Preconditions.Count == 0 ? "无" : string.Join("；", Preconditions);

    public string RollbackText => Rollback.Count == 0 ? "将文件复制回原位置并恢复应用设置" : string.Join("；", Rollback);

    public string SizeText => FormatSize(Observation.SizeBytes);

    /// <summary>目录名以 . 开头（如 .cache、.gradle），界面需要与普通目录区分显示。</summary>
    public bool IsDotFolder
    {
        get
        {
            var trimmed = System.IO.Path.TrimEndingDirectorySeparator(Observation.Path);
            var name = System.IO.Path.GetFileName(trimmed);
            return name.StartsWith(".", StringComparison.Ordinal);
        }
    }

    public string ActionText => Action.Display();

    public string TypeText => Observation.ContentType.Display();

    public string ConfidenceText => Confidence.Display();

    public string RiskText => Risk.Display();

    public string SuggestionText => Action switch
    {
        PlanAction.Migrate => $"移到 {TargetDriveLetter}:",
        PlanAction.Keep => "保留",
        _ => "人工确认",
    };

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }
}
