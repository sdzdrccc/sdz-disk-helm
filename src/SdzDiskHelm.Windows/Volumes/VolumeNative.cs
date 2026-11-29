using System.Runtime.InteropServices;
using System.Text;

namespace SdzDiskHelm.Windows.Volumes;

internal static class VolumeNative
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPoint(
        string volumeMountPoint,
        StringBuilder volumeName,
        uint bufferLength);

    /// <summary>取卷 GUID 路径，失败返回 null。</summary>
    public static string? TryGetVolumeGuidPath(string rootPath)
    {
        var buffer = new StringBuilder(1024);
        return GetVolumeNameForVolumeMountPoint(rootPath, buffer, (uint)buffer.Capacity)
            ? buffer.ToString()
            : null;
    }
}
