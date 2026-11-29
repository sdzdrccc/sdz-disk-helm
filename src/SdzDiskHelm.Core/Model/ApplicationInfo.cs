namespace SdzDiskHelm.Core.Model;

/// <summary>已安装应用（设计文档 §6.3），第一版主要作为归属证据来源。</summary>
public sealed class ApplicationInfo
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Publisher { get; set; } = "";
    public string InstallLocation { get; set; } = "";
    public List<string> DataDirectories { get; set; } = new();
    public ContentType ContentType { get; set; } = ContentType.Application;
    public Sensitivity Sensitivity { get; set; } = Sensitivity.Medium;
}
