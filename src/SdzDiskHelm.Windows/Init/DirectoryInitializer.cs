using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Init;

public enum InitStatus
{
    Created,
    SkippedExistingEmpty,
    RefusedNonEmpty,
    RefusedInvalid,
    Failed,
}

public sealed class InitEntry
{
    public string Path { get; init; } = "";
    public InitStatus Status { get; init; }
    public string Message { get; init; } = "";
}

public sealed class InitReport
{
    public List<InitEntry> Entries { get; } = new();
    public int CreatedCount => Entries.Count(e => e.Status == InitStatus.Created);
    public int SkippedCount => Entries.Count(e => e.Status == InitStatus.SkippedExistingEmpty);
    public int RefusedCount => Entries.Count(e => e.Status is InitStatus.RefusedNonEmpty or InitStatus.RefusedInvalid);
    public int FailedCount => Entries.Count(e => e.Status == InitStatus.Failed);
}

/// <summary>
/// 新电脑空目录初始化（设计文档 §12.1）：只创建空目录，不覆盖、不移动、不写系统目录。
/// </summary>
public sealed class DirectoryInitializer
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static bool IsSafeVolume(VolumeRecord volume) =>
        !volume.IsSystem && string.Equals(volume.FileSystem, "NTFS", StringComparison.OrdinalIgnoreCase);

    public InitReport CreateUnder(string rootPath, IEnumerable<string> names)
    {
        var report = new InitReport();
        var root = Path.GetFullPath(rootPath);
        if (!Directory.Exists(root))
        {
            report.Entries.Add(new InitEntry
            {
                Path = root,
                Status = InitStatus.RefusedInvalid,
                Message = "根目录不存在。",
            });
            return report;
        }

        foreach (var name in names)
        {
            var entry = CreateOne(root, name);
            report.Entries.Add(entry);
        }

        return report;
    }

    private static InitEntry CreateOne(string root, string name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0
            || trimmed is "." or ".."
            || trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || trimmed.Contains('\\')
            || trimmed.Contains('/')
            || ReservedNames.Contains(trimmed))
        {
            return new InitEntry
            {
                Path = Path.Combine(root, trimmed),
                Status = InitStatus.RefusedInvalid,
                Message = "目录名不合法。",
            };
        }

        var path = Path.Combine(root, trimmed);
        if (!string.Equals(Path.GetDirectoryName(path)?.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return new InitEntry
            {
                Path = path,
                Status = InitStatus.RefusedInvalid,
                Message = "目标不在选定根目录下。",
            };
        }

        try
        {
            if (File.Exists(path))
            {
                return new InitEntry
                {
                    Path = path,
                    Status = InitStatus.RefusedInvalid,
                    Message = "同名文件已存在，拒绝覆盖。",
                };
            }

            if (Directory.Exists(path))
            {
                var isEmpty = !Directory.EnumerateFileSystemEntries(path).Any();
                return new InitEntry
                {
                    Path = path,
                    Status = isEmpty ? InitStatus.SkippedExistingEmpty : InitStatus.RefusedNonEmpty,
                    Message = isEmpty ? "目录已存在且为空，跳过。" : "目录已存在且非空，拒绝写入。",
                };
            }

            Directory.CreateDirectory(path);
            return new InitEntry
            {
                Path = path,
                Status = InitStatus.Created,
                Message = "已创建空目录。",
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new InitEntry
            {
                Path = path,
                Status = InitStatus.Failed,
                Message = ex.Message,
            };
        }
    }
}
