using Microsoft.Win32;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Apps;

/// <summary>读取已安装应用（设计文档 §8 证据来源 1）。只读注册表，不修改任何内容。</summary>
public sealed class InstalledAppReader
{
    private static readonly (RegistryHive Hive, RegistryView View)[] Roots =
    {
        (RegistryHive.LocalMachine, RegistryView.Registry64),
        (RegistryHive.LocalMachine, RegistryView.Registry32),
        (RegistryHive.CurrentUser, RegistryView.Default),
    };

    public IReadOnlyList<ApplicationInfo> Read()
    {
        var result = new Dictionary<string, ApplicationInfo>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, view) in Roots)
        {
            ReadRoot(hive, view, result);
        }

        return result.Values.ToList();
    }

    private static void ReadRoot(RegistryHive hive, RegistryView view, Dictionary<string, ApplicationInfo> result)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            if (uninstall is null)
            {
                return;
            }

            foreach (var subKeyName in uninstall.GetSubKeyNames())
            {
                try
                {
                    using var subKey = uninstall.OpenSubKey(subKeyName);
                    if (subKey is null)
                    {
                        continue;
                    }

                    var displayName = subKey.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName))
                    {
                        continue;
                    }

                    var installLocation = (subKey.GetValue("InstallLocation") as string ?? "").Trim().TrimEnd('\\');
                    var publisher = subKey.GetValue("Publisher") as string ?? "";

                    if (result.ContainsKey(subKeyName))
                    {
                        continue;
                    }

                    result[subKeyName] = new ApplicationInfo
                    {
                        Id = subKeyName,
                        DisplayName = displayName.Trim(),
                        Publisher = publisher.Trim(),
                        InstallLocation = installLocation,
                    };
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    // 单个应用键不可读时跳过。
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // 整个根键不可读时跳过。
        }
    }
}
