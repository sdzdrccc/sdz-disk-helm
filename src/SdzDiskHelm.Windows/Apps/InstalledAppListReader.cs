using System.Globalization;
using Microsoft.Win32;
using SdzDiskHelm.Core.Apps;

namespace SdzDiskHelm.Windows.Apps;

/// <summary>
/// 应用管理用的完整读取器：在安装包匹配那套精简读取之外，补上版本、图标、安装日期、
/// 占用大小与卸载命令。只读注册表，不执行任何卸载动作。
/// </summary>
public sealed class InstalledAppListReader
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public IReadOnlyList<InstalledApp> Read(List<string> warnings)
    {
        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, view, allUsers) in Roots())
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(UninstallKey);
                if (uninstall is null)
                {
                    continue;
                }

                foreach (var sub in uninstall.GetSubKeyNames())
                {
                    try
                    {
                        using var key = uninstall.OpenSubKey(sub);
                        if (key is null)
                        {
                            continue;
                        }

                        var name = (key.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(name))
                        {
                            continue;
                        }

                        // 系统组件、补丁子项、KB 补丁都不算用户装的应用。
                        if (key.GetValue("SystemComponent") is int systemComponent && systemComponent == 1)
                        {
                            continue;
                        }

                        if (key.GetValue("ParentKeyName") is string parent && parent.Length > 0)
                        {
                            continue;
                        }

                        if (IsPatchEntry(name))
                        {
                            continue;
                        }

                        var version = (key.GetValue("DisplayVersion") as string)?.Trim() ?? "";
                        if (!seen.Add(name + "|" + version))
                        {
                            continue;
                        }

                        var icon = CleanPath(key.GetValue("DisplayIcon") as string);
                        var location = (key.GetValue("InstallLocation") as string)?.Trim().Trim('"') ?? "";
                        if (location.Length == 0 && icon.Length > 0)
                        {
                            location = Path.GetDirectoryName(icon) ?? "";
                        }

                        var sizeKb = key.GetValue("EstimatedSize") is int size && size > 0 ? size : 0;

                        apps.Add(new InstalledApp
                        {
                            Id = $"{hive}:{view}:{sub}",
                            Name = name,
                            Version = version,
                            Publisher = (key.GetValue("Publisher") as string)?.Trim() ?? "",
                            InstallLocation = location,
                            UninstallString = (key.GetValue("UninstallString") as string)?.Trim() ?? "",
                            IconPath = icon,
                            InstalledAt = ParseDate(key.GetValue("InstallDate") as string),
                            SizeBytes = sizeKb * 1024L,
                            IsAllUsers = allUsers,
                        });
                    }
                    catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
                    {
                        // 单个应用不可读时跳过。
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                warnings.Add($"读取已安装程序失败（{hive}）：{ex.Message}");
            }
        }

        return apps;
    }

    private static IEnumerable<(RegistryHive Hive, RegistryView View, bool AllUsers)> Roots()
    {
        yield return (RegistryHive.LocalMachine, RegistryView.Registry64, true);
        yield return (RegistryHive.LocalMachine, RegistryView.Registry32, true);
        yield return (RegistryHive.CurrentUser, RegistryView.Default, false);
    }

    /// <summary>KB 补丁与 “Update for …” 这类系统更新，不算用户装的应用。</summary>
    private static bool IsPatchEntry(string name) =>
        (name.Length > 4
         && name.StartsWith("KB", StringComparison.OrdinalIgnoreCase)
         && char.IsDigit(name[2]))
        || name.StartsWith("Update for", StringComparison.OrdinalIgnoreCase);

    /// <summary>DisplayIcon 常写成 “C:\app\a.exe,0”，去掉末尾资源索引并展开环境变量。</summary>
    private static string CleanPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        var text = raw.Trim().Trim('"');
        var comma = text.LastIndexOf(',');
        if (comma > 2 && int.TryParse(text[(comma + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            text = text[..comma].Trim().Trim('"');
        }

        return Environment.ExpandEnvironmentVariables(text);
    }

    private static DateTimeOffset? ParseDate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !DateTime.TryParseExact(
                raw.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return null;
        }

        return new DateTimeOffset(date);
    }
}
