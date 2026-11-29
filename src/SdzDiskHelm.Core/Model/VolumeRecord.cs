namespace SdzDiskHelm.Core.Model;

/// <summary>可管理卷（设计文档 §4.1 / §6.1）。Id 为稳定卷标识，盘符只用于显示。</summary>
public sealed class VolumeRecord
{
    public string Id { get; init; } = "";
    public char DriveLetter { get; init; }
    public string Label { get; init; } = "";
    public string FileSystem { get; init; } = "";
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
    public bool IsSystem { get; init; }
    public bool UserConfirmed { get; set; }

    /// <summary>规范允许的内容类型集合，由 DiskSpecification 填充，不随卷枚举产生。</summary>
    public HashSet<ContentType> AllowedTypes { get; } = new();

    public string RootPath => $"{DriveLetter}:\\";
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedRatio => TotalBytes <= 0 ? 0 : (double)UsedBytes / TotalBytes;

    public string AllowedTypesText =>
        AllowedTypes.Count == 0
            ? "未配置"
            : string.Join(" · ", AllowedTypes.OrderBy(t => t).Select(EnumText.Display));

    public void SetAllowedTypes(IEnumerable<ContentType> types)
    {
        AllowedTypes.Clear();
        foreach (var type in types)
        {
            AllowedTypes.Add(type);
        }
    }
}

/// <summary>磁盘规范（设计文档 §4）。</summary>
public sealed class DiskSpecification
{
    public int Version { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public List<VolumePolicy> Volumes { get; set; } = new();
    public List<PathOverride> Overrides { get; set; } = new();

    public VolumePolicy? PolicyFor(string volumeId) =>
        Volumes.FirstOrDefault(v => string.Equals(v.VolumeId, volumeId, StringComparison.OrdinalIgnoreCase));

    public VolumePolicy EnsurePolicy(string volumeId)
    {
        var policy = PolicyFor(volumeId);
        if (policy is null)
        {
            policy = new VolumePolicy { VolumeId = volumeId };
            Volumes.Add(policy);
        }

        return policy;
    }
}

/// <summary>单块卷的规范策略。</summary>
public sealed class VolumePolicy
{
    public string VolumeId { get; set; } = "";
    public string DriveLetter { get; set; } = "";
    public List<ContentType> AllowedTypes { get; set; } = new();
    public List<string> RootDirectories { get; set; } = new();
}

/// <summary>用户对单个目录归属的纠正，优先级最高（设计文档 §4.5 / §8）。</summary>
public sealed class PathOverride
{
    public string Path { get; set; } = "";
    public string ApplicationId { get; set; } = "";
    public string ApplicationName { get; set; } = "";
    public ContentType ContentType { get; set; } = ContentType.Unknown;
    public string Note { get; set; } = "";
}
