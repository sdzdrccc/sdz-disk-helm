using System.Text;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Storage;

/// <summary>磁盘规范的本地存储（设计文档 §5.3）：版本化 JSON，本机目录。</summary>
public sealed class SpecStore
{
    public SpecStore(string directory)
    {
        DirectoryPath = directory;
        FilePath = Path.Combine(directory, "spec.json");
    }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SdzDiskHelm");

    public string DirectoryPath { get; }

    public string FilePath { get; }

    public DiskSpecification LoadOrCreate(IReadOnlyList<VolumeRecord> volumes)
    {
        DiskSpecification spec;
        if (File.Exists(FilePath))
        {
            try
            {
                spec = RulePackJson.DeserializeSpec(File.ReadAllText(FilePath, Encoding.UTF8));
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
            {
                var backup = FilePath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                try
                {
                    File.Copy(FilePath, backup, overwrite: true);
                }
                catch (IOException)
                {
                    // 备份失败不阻塞启动。
                }

                spec = CreateDefault(volumes);
            }
        }
        else
        {
            spec = CreateDefault(volumes);
        }

        MergeMissingPolicies(spec, volumes);
        Apply(spec, volumes);
        return spec;
    }

    public void Save(DiskSpecification spec)
    {
        spec.UpdatedAt = DateTimeOffset.Now;
        // 惰性建目录：只有真正需要落盘时才创建，扫描与启动不产生任何文件夹。
        Directory.CreateDirectory(DirectoryPath);
        File.WriteAllText(FilePath, RulePackJson.SerializeSpec(spec), new UTF8Encoding(false));
    }

    public static void Apply(DiskSpecification spec, IReadOnlyList<VolumeRecord> volumes)
    {
        foreach (var volume in volumes)
        {
            var policy = spec.PolicyFor(volume.Id);
            if (volume.IsSystem)
            {
                volume.SetAllowedTypes(new[] { ContentType.System });
                continue;
            }

            volume.SetAllowedTypes(policy?.AllowedTypes ?? new List<ContentType>());
        }
    }

    public static DiskSpecification CreateDefault(IReadOnlyList<VolumeRecord> volumes)
    {
        var spec = new DiskSpecification { Version = 1, UpdatedAt = DateTimeOffset.Now };

        foreach (var volume in volumes.OrderBy(v => v.DriveLetter))
        {
            var policy = new VolumePolicy
            {
                VolumeId = volume.Id,
                DriveLetter = volume.DriveLetter.ToString(),
                AllowedTypes = volume.IsSystem
                    ? new List<ContentType> { ContentType.System }
                    : DefaultTypesFor(volume),
                RootDirectories = volume.IsSystem ? new List<string>() : DefaultRootsFor(volume),
            };
            spec.Volumes.Add(policy);
        }

        return spec;
    }

    private static void MergeMissingPolicies(DiskSpecification spec, IReadOnlyList<VolumeRecord> volumes)
    {
        foreach (var volume in volumes)
        {
            if (spec.PolicyFor(volume.Id) is null)
            {
                spec.Volumes.Add(new VolumePolicy
                {
                    VolumeId = volume.Id,
                    DriveLetter = volume.DriveLetter.ToString(),
                    AllowedTypes = volume.IsSystem
                        ? new List<ContentType> { ContentType.System }
                        : DefaultTypesFor(volume),
                    RootDirectories = volume.IsSystem ? new List<string>() : DefaultRootsFor(volume),
                });
            }
        }

        // 系统卷永远是 SystemOnly，不接受外部配置放宽。
        foreach (var volume in volumes.Where(v => v.IsSystem))
        {
            var policy = spec.PolicyFor(volume.Id);
            if (policy is not null)
            {
                policy.AllowedTypes = new List<ContentType> { ContentType.System };
            }
        }
    }

    private static List<ContentType> DefaultTypesFor(VolumeRecord volume) => volume.DriveLetter switch
    {
        'D' => new List<ContentType> { ContentType.Application, ContentType.Game, ContentType.Cache },
        'E' => new List<ContentType> { ContentType.Game, ContentType.Project, ContentType.UserData, ContentType.Media },
        'F' => new List<ContentType> { ContentType.Archive, ContentType.Project, ContentType.Game },
        _ => new List<ContentType> { ContentType.Application, ContentType.Cache },
    };

    private static List<string> DefaultRootsFor(VolumeRecord volume) => volume.DriveLetter switch
    {
        'D' => new List<string> { "Apps", "Games", "Cache" },
        'E' => new List<string> { "Games", "Projects", "UserData", "Media" },
        'F' => new List<string> { "Archive", "Projects", "Games" },
        _ => new List<string> { "Data" },
    };
}
