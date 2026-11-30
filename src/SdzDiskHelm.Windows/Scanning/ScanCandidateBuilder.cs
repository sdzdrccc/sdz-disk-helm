using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Scanning;

/// <summary>
/// 选择快速扫描的目录级候选（设计文档 §3.2 / §7.1）：
/// 系统卷扫描根目录（排除系统目录）、用户目录与应用数据根目录的子目录；
/// 其他卷扫描顶层目录。候选之间不重叠，避免重复统计。
/// </summary>
public static class ScanCandidateBuilder
{
    private static readonly string[] SystemVolumeSkip =
    {
        "AppData",
        "Documents",
        "Application Data",
        "Local Settings",
    };

    /// <summary>系统盘根目录下不参与扫描的系统/受保护目录，避免把 Windows 等巨量目录当候选。</summary>
    private static readonly string[] SystemRootSkip =
    {
        "Windows",
        "Users",
        "Program Files",
        "Program Files (x86)",
        "ProgramData",
        "$Recycle.Bin",
        "System Volume Information",
        "Recovery",
        "Boot",
        "$WinREAgent",
        "Documents and Settings",
        "Config.Msi",
        "MSOCache",
    };

    private static readonly string[] LocalContainersToExpand = { "Tencent", "Microsoft", "Google" };

    private static readonly string[] RoamingContainersToExpand = { "Tencent" };

    public static IReadOnlyList<ScanCandidate> Build(IReadOnlyList<VolumeRecord> volumes, string userProfile)
    {
        var result = new List<ScanCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string path, string volumeId)
        {
            try
            {
                var full = Path.GetFullPath(path);
                if (!Directory.Exists(full))
                {
                    return;
                }

                if (seen.Add(full))
                {
                    result.Add(new ScanCandidate { Path = full, VolumeId = volumeId });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 路径异常时跳过该候选。
            }
        }

        foreach (var volume in volumes)
        {
            if (volume.IsSystem)
            {
                var local = Path.Combine(userProfile, "AppData", "Local");
                var roaming = Path.Combine(userProfile, "AppData", "Roaming");

                AddChildren(volume.RootPath, volume.Id, SystemRootSkip, Add);
                AddChildren(userProfile, volume.Id, SystemVolumeSkip, Add);
                AddChildren(local, volume.Id, LocalContainersToExpand, Add);
                AddChildren(roaming, volume.Id, RoamingContainersToExpand, Add);
                AddChildren(Path.Combine(userProfile, "Documents"), volume.Id, Array.Empty<string>(), Add);

                // 大型容器目录下沉一层，避免把一堆应用混成一个无法归属的目录。
                foreach (var container in LocalContainersToExpand)
                {
                    AddChildren(Path.Combine(local, container), volume.Id, Array.Empty<string>(), Add);
                }

                foreach (var container in RoamingContainersToExpand)
                {
                    AddChildren(Path.Combine(roaming, container), volume.Id, Array.Empty<string>(), Add);
                }
            }
            else
            {
                AddChildren(volume.RootPath, volume.Id, Array.Empty<string>(), Add);
            }
        }

        return result;
    }

    private static void AddChildren(
        string parent,
        string volumeId,
        IReadOnlyCollection<string> excluded,
        Action<string, string> add)
    {
        if (!Directory.Exists(parent))
        {
            return;
        }

        try
        {
            foreach (var directory in Directory.EnumerateDirectories(parent))
            {
                var name = Path.GetFileName(directory);
                if (excluded.Any(e => string.Equals(e, name, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                add(directory, volumeId);
            }
        }
        catch (UnauthorizedAccessException)
        {
            // 父目录不可读时忽略该分支。
        }
        catch (IOException)
        {
            // 枚举期间目录变化时忽略该分支。
        }
    }
}
