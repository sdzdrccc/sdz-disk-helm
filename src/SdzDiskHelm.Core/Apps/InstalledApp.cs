namespace SdzDiskHelm.Core.Apps;

/// <summary>应用来源：注册表卸载项，还是 Microsoft Store 应用（Appx）。</summary>
public enum AppSource
{
    Registry,
    Store,
}

/// <summary>
/// 已安装程序的一条记录。注册表来源读 Uninstall 键，Store 来源读 Appx 包仓库。
/// 只读展示，不提供卸载动作。
/// </summary>
public sealed class InstalledApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public AppSource Source { get; init; }
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public string UninstallString { get; init; } = "";
    public string IconPath { get; init; } = "";
    public DateTimeOffset? InstalledAt { get; init; }
    public long SizeBytes { get; init; }
    public bool IsAllUsers { get; init; }

    /// <summary>
    /// 可精简：系统自带的 Store 应用，但企业版 LTSC 里没有。
    /// 只做标记，卸载动作仍由用户在系统设置里完成。
    /// </summary>
    public bool IsTrimCandidate { get; init; }

    public string SizeText
    {
        get
        {
            if (SizeBytes <= 0)
            {
                return "—";
            }

            const double gb = 1024d * 1024 * 1024;
            const double mb = 1024d * 1024;
            return SizeBytes >= gb
                ? $"{SizeBytes / gb:F2} GB"
                : SizeBytes >= mb ? $"{SizeBytes / mb:F1} MB" : $"{SizeBytes / 1024d:F0} KB";
        }
    }

    public string InstalledAtText =>
        InstalledAt is { } time ? time.ToString("yyyy-MM-dd") : "—";

    public string ScopeText => IsAllUsers ? "全机" : "当前用户";

    public string SourceText => Source == AppSource.Store ? "Store 应用" : "桌面程序";
}
