namespace SdzDiskHelm.Core.Model;

/// <summary>内容类型（设计文档 §4.2）。</summary>
public enum ContentType
{
    System,
    Application,
    Game,
    Project,
    Cache,
    UserData,
    Media,
    Archive,
    Unknown,
}

/// <summary>归属置信度，仅三档（设计文档 §8）。</summary>
public enum Confidence
{
    Unknown,
    Possible,
    Probable,
    Confirmed,
}

/// <summary>目录扫描状态（设计文档 §6.2 / §7.4）。</summary>
public enum ScanState
{
    Complete,
    PermissionDenied,
    Busy,
    Skipped,
    Unstable,
}

/// <summary>第一版方案动作（设计文档 §10.1）。</summary>
public enum PlanAction
{
    Keep,
    Migrate,
    ManualReview,
}

/// <summary>风险等级（设计文档 §10.3）。</summary>
public enum RiskLevel
{
    Unknown,
    Low,
    Medium,
    High,
}

/// <summary>规则来源，数值越小优先级越高（设计文档 §4.5）。</summary>
public enum RuleSource
{
    User = 0,
    Community = 1,
    Builtin = 2,
}

/// <summary>数据敏感性。</summary>
public enum Sensitivity
{
    Low,
    Medium,
    High,
}

public static class EnumText
{
    public static string Display(this ContentType type) => type switch
    {
        ContentType.System => "系统",
        ContentType.Application => "应用",
        ContentType.Game => "游戏",
        ContentType.Project => "项目",
        ContentType.Cache => "缓存",
        ContentType.UserData => "用户数据",
        ContentType.Media => "媒体",
        ContentType.Archive => "归档",
        _ => "未知",
    };

    public static string Display(this Confidence confidence) => confidence switch
    {
        Confidence.Confirmed => "确认",
        Confidence.Probable => "可能",
        Confidence.Possible => "疑似",
        _ => "未知",
    };

    public static string Display(this ScanState state) => state switch
    {
        ScanState.Complete => "完整",
        ScanState.PermissionDenied => "权限不足",
        ScanState.Busy => "被占用",
        ScanState.Skipped => "已跳过",
        _ => "不稳定",
    };

    public static string Display(this PlanAction action) => action switch
    {
        PlanAction.Keep => "保留",
        PlanAction.Migrate => "迁移建议",
        _ => "人工确认",
    };

    public static string Display(this RiskLevel risk) => risk switch
    {
        RiskLevel.Low => "低",
        RiskLevel.Medium => "中",
        RiskLevel.High => "高",
        _ => "未知",
    };

    public static string Display(this RuleSource source) => source switch
    {
        RuleSource.User => "用户规则",
        RuleSource.Community => "社区规则包",
        _ => "内置规则",
    };

    public static string Display(this Sensitivity sensitivity) => sensitivity switch
    {
        Sensitivity.Low => "低",
        Sensitivity.Medium => "中",
        _ => "高",
    };
}
