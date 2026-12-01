namespace SdzDiskHelm.Core.Apps;

/// <summary>
/// 已安装程序的一条记录，来自注册表 Uninstall 键。只读展示，不提供卸载动作。
/// </summary>
public sealed class InstalledApp
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string Version { get; init; } = "";
    public string Publisher { get; init; } = "";
    public string InstallLocation { get; init; } = "";
    public string UninstallString { get; init; } = "";
    public string IconPath { get; init; } = "";
    public DateTimeOffset? InstalledAt { get; init; }
    public long SizeBytes { get; init; }
    public bool IsAllUsers { get; init; }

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
}
