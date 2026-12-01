using Microsoft.Win32;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Startup;

/// <summary>
/// 只读列出自动启动的第三方服务。系统服务（映像位于 Windows 目录，含 svchost 托管项）
/// 对用户既不可操作也无清理意义，一律不列出。
/// </summary>
public sealed class ServiceStartupReader
{
    private readonly FileTrustReader _trust = new();

    public IReadOnlyList<StartupEntry> Read()
    {
        var entries = new List<StartupEntry>();
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\')
            + Path.DirectorySeparatorChar;

        try
        {
            using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (services is null)
            {
                return entries;
            }

            foreach (var name in services.GetSubKeyNames())
            {
                try
                {
                    using var key = services.OpenSubKey(name);
                    if (key is null)
                    {
                        continue;
                    }

                    var start = key.GetValue("Start") is int s ? s : -1;
                    var type = key.GetValue("Type") is int t ? t : 0;
                    // Win32 服务有独立进程（0x10）与 svchost 共享进程（0x20）两种；两者都算自动启动服务，驱动（0x01）排除。
                    if (start != 2 || (type & 0x30) == 0 || (type & 0x01) != 0)
                    {
                        continue;
                    }

                    var image = key.GetValue("ImagePath") as string ?? "";
                    var imagePath = ExpandImagePath(image);
                    // 映像在 Windows 目录下即为系统服务，对用户没有操作意义，不列出。
                    if (IsSystemImage(imagePath, windowsDir))
                    {
                        continue;
                    }

                    var display = ReadDisplayName(key, name);
                    var executable = StartupCommandParser.ExtractExecutable(imagePath) ?? imagePath;
                    var publisher = executable.Length > 0 ? _trust.ReadPublisher(executable) : "";

                    entries.Add(new StartupEntry
                    {
                        Id = "service:" + name,
                        Name = display,
                        Command = image,
                        Source = StartupSource.Service,
                        Scope = ChangeScope.AllUsers,
                        ExecutablePath = executable.Length > 0 ? executable : null,
                        Publisher = publisher,
                        IsEnabled = true,
                        CanToggle = false,
                        Risk = RiskLevel.Low,
                        Evidence = new List<string>
                        {
                            $"来源：服务 {name}",
                            $"映像：{image}",
                            $"发布者：{(publisher.Length == 0 ? "未知" : publisher)}",
                        },
                        ReadOnlyReason = "服务本期只读展示。",
                    });
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    // 单个服务不可读时跳过。
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ObjectDisposedException)
        {
            // 注册表整体不可读时仍返回已收集的部分列表，只读、不抛。
            return entries;
        }

        return entries;
    }

    /// <summary>展开环境变量并去掉命令行参数，得到服务映像路径。</summary>
    private static string ExpandImagePath(string image)
    {
        if (string.IsNullOrWhiteSpace(image))
        {
            return "";
        }

        var trimmed = image.Trim();
        if (trimmed.StartsWith('"'))
        {
            var end = trimmed.IndexOf('"', 1);
            if (end > 1)
            {
                return Environment.ExpandEnvironmentVariables(trimmed[1..end]);
            }
        }

        var space = trimmed.IndexOf(' ');
        var path = space > 0 ? trimmed[..space] : trimmed;
        return Environment.ExpandEnvironmentVariables(path.Trim('"'));
    }

    private static bool IsSystemImage(string path, string windowsDir) =>
        path.Length > 0 && path.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase);

    /// <summary>显示名是 “@%SystemRoot%\...dll,-501” 这类资源引用时解析不了，退回服务键名。</summary>
    private static string ReadDisplayName(RegistryKey key, string name)
    {
        var display = key.GetValue("DisplayName") as string;
        if (string.IsNullOrWhiteSpace(display))
        {
            return name;
        }

        return display.TrimStart().StartsWith('@') ? name : display.Trim();
    }
}
