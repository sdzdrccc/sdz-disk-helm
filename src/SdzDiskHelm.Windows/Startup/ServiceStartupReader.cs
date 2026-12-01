using Microsoft.Win32;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Startup;

public sealed class ServiceStartupReader
{
    public IReadOnlyList<StartupEntry> Read()
    {
        var entries = new List<StartupEntry>();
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

                    var display = key.GetValue("DisplayName") as string ?? name;
                    var image = key.GetValue("ImagePath") as string ?? "";
                    entries.Add(new StartupEntry
                    {
                        Id = "service:" + name,
                        Name = display,
                        Command = image,
                        Source = StartupSource.Service,
                        Scope = ChangeScope.AllUsers,
                        IsEnabled = true,
                        CanToggle = false,
                        Risk = RiskLevel.Low,
                        Evidence = new List<string> { $"来源：服务 {name}", $"映像：{image}" },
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
}
