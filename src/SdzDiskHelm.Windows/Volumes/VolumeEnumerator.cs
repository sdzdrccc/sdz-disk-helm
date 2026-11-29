using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Volumes;

/// <summary>卷资格判断（设计文档 §4.1），与 Windows API 解耦，便于单元测试。</summary>
public static class VolumeRules
{
    public static bool IsEligible(DriveType driveType, string? fileSystem, bool isReady) =>
        isReady
        && driveType == DriveType.Fixed
        && string.Equals(fileSystem, "NTFS", StringComparison.OrdinalIgnoreCase);
}

/// <summary>枚举本机固定 NTFS 卷，稳定卷 ID 使用卷 GUID 路径。</summary>
public sealed class VolumeEnumerator
{
    public IReadOnlyList<VolumeRecord> Enumerate()
    {
        var result = new List<VolumeRecord>();
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        var systemId = VolumeNative.TryGetVolumeGuidPath(systemRoot);

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!VolumeRules.IsEligible(drive.DriveType, drive.DriveFormat, drive.IsReady))
                {
                    continue;
                }

                var root = drive.RootDirectory.FullName;
                var id = VolumeNative.TryGetVolumeGuidPath(root) ?? root;
                var isSystem = systemId is not null
                    ? string.Equals(id, systemId, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(root, systemRoot, StringComparison.OrdinalIgnoreCase);

                result.Add(new VolumeRecord
                {
                    Id = id,
                    DriveLetter = drive.Name.Length > 0 ? drive.Name[0] : '?',
                    Label = drive.VolumeLabel,
                    FileSystem = drive.DriveFormat,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace,
                    IsSystem = isSystem,
                });
            }
            catch (IOException)
            {
                // 卷在枚举过程中消失，跳过。
            }
            catch (UnauthorizedAccessException)
            {
                // 无权限读取卷信息，跳过。
            }
        }

        return result.OrderBy(v => v.DriveLetter).ToList();
    }
}
