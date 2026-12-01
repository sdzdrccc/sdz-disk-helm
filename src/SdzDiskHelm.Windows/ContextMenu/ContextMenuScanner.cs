using Microsoft.Win32;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Windows.Startup;

namespace SdzDiskHelm.Windows.ContextMenu;

/// <summary>
/// 只读扫描资源管理器右键菜单：COM Shell 扩展（shellex\ContextMenuHandlers）与静态动词（shell\&lt;verb&gt;）。
/// 禁用方式是写 Shell Extensions 阻止表或 LegacyDisable，原注册表位置一律不动。
/// </summary>
public sealed class ContextMenuScanner
{
    private const string ClassesPrefix = @"Software\Classes\";
    private const string BlockedKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

    private static readonly (string Root, ContextMenuPlace Place)[] Roots =
    {
        ("*", ContextMenuPlace.AllFiles),
        ("Directory", ContextMenuPlace.Directory),
        (@"Directory\Background", ContextMenuPlace.DirectoryBackground),
        ("DesktopBackground", ContextMenuPlace.DesktopBackground),
        ("Drive", ContextMenuPlace.Drive),
        ("Folder", ContextMenuPlace.Folder),
        ("AllFilesystemObjects", ContextMenuPlace.AllFilesystemObjects),
        ("LibraryFolder", ContextMenuPlace.Library),
    };

    /// <summary>此电脑与回收站只挂 shellex 扩展，根是 CLSID 而不是 Classes 子键。</summary>
    private static readonly (string Clsid, ContextMenuPlace Place)[] SpecialRoots =
    {
        ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", ContextMenuPlace.ThisPc),
        ("{645FF040-5081-101B-9F08-00AA002F954E}", ContextMenuPlace.RecycleBin),
    };

    private readonly FileTrustReader _trust = new();

    public ContextMenuScanResult Scan(CancellationToken cancellationToken = default)
    {
        var result = new ContextMenuScanResult();
        var blocked = ReadBlocked(result.Warnings);
        var seenRegistration = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenClsid = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenVerb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, view, scope) in Hives())
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var (root, place) in Roots)
            {
                ReadShellExtensions(hive, view, scope, root, place, blocked,
                    seenRegistration, seenClsid, result);
                ReadStaticVerbs(hive, view, scope, root, place, seenVerb, result);
            }

            foreach (var (clsid, place) in SpecialRoots)
            {
                ReadSpecialExtensions(hive, view, scope, clsid, place, blocked,
                    seenRegistration, seenClsid, result);
            }
        }

        AddOrphans(blocked, seenClsid, result);
        return result;
    }

    private static IEnumerable<(RegistryHive Hive, RegistryView View, ChangeScope Scope)> Hives()
    {
        yield return (RegistryHive.LocalMachine, RegistryView.Registry64, ChangeScope.AllUsers);
        yield return (RegistryHive.LocalMachine, RegistryView.Registry32, ChangeScope.AllUsers);
        yield return (RegistryHive.CurrentUser, RegistryView.Default, ChangeScope.CurrentUser);
    }

    /// <summary>阻止表以 HKLM 64 位视图为准；HKCU 只读取用于显示，不写入。</summary>
    private static Dictionary<string, ChangeValue> ReadBlocked(List<string> warnings)
    {
        var map = new Dictionary<string, ChangeValue>(StringComparer.OrdinalIgnoreCase);
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, hive == RegistryHive.LocalMachine
                    ? RegistryView.Registry64
                    : RegistryView.Default);
                using var key = baseKey.OpenSubKey(BlockedKeyPath);
                if (key is null)
                {
                    continue;
                }

                foreach (var name in key.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(name) || map.ContainsKey(name))
                    {
                        continue;
                    }

                    map[name] = ReadValue(key, name);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                warnings.Add($"读取 Shell 扩展阻止表失败（{hive}）：{ex.Message}");
            }
        }

        return map;
    }

    private void ReadShellExtensions(
        RegistryHive hive,
        RegistryView view,
        ChangeScope scope,
        string root,
        ContextMenuPlace place,
        Dictionary<string, ChangeValue> blocked,
        HashSet<string> seenRegistration,
        HashSet<string> seenClsid,
        ContextMenuScanResult result)
    {
        var keyPath = ClassesPrefix + root + @"\shellex\ContextMenuHandlers";
        ReadHandlerKey(hive, view, scope, keyPath, place, root, blocked, seenRegistration, seenClsid, result);
    }

    private void ReadSpecialExtensions(
        RegistryHive hive,
        RegistryView view,
        ChangeScope scope,
        string clsidRoot,
        ContextMenuPlace place,
        Dictionary<string, ChangeValue> blocked,
        HashSet<string> seenRegistration,
        HashSet<string> seenClsid,
        ContextMenuScanResult result)
    {
        var keyPath = $@"CLSID\{clsidRoot}\shellex\ContextMenuHandlers";
        ReadHandlerKey(hive, view, scope, keyPath, place, clsidRoot, blocked, seenRegistration, seenClsid, result);
    }

    private void ReadHandlerKey(
        RegistryHive hive,
        RegistryView view,
        ChangeScope scope,
        string keyPath,
        ContextMenuPlace place,
        string root,
        Dictionary<string, ChangeValue> blocked,
        HashSet<string> seenRegistration,
        HashSet<string> seenClsid,
        ContextMenuScanResult result)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var handlers = baseKey.OpenSubKey(keyPath);
            if (handlers is null)
            {
                return;
            }

            foreach (var name in handlers.GetSubKeyNames())
            {
                using var handler = handlers.OpenSubKey(name);
                var clsid = NormalizeClsid(handler?.GetValue(null));
                if (clsid.Length == 0)
                {
                    continue;
                }

                if (!seenRegistration.Add(clsid + "|" + place + "|" + root))
                {
                    continue;
                }

                seenClsid.Add(clsid);
                var isBlocked = blocked.TryGetValue(clsid, out var before);
                var executable = ResolveInprocServer(clsid);
                var publisher = CleanPublisher(_trust.ReadPublisher(executable));
                var missing = executable.Length > 0 && !File.Exists(executable);

                result.Items.Add(new ContextMenuItem
                {
                    Id = $"shellex:{hive}:{view}:{root}:{clsid}",
                    Name = string.IsNullOrWhiteSpace(name) || name.StartsWith('{') ? clsid : name,
                    Kind = ContextMenuKind.ShellExtension,
                    Place = place,
                    Scope = ChangeScope.AllUsers,
                    Clsid = clsid,
                    ExecutablePath = executable,
                    Publisher = publisher,
                    IsEnabled = !isBlocked,
                    CanToggle = true,
                    IsOrphan = false,
                    IsMissingComponent = missing,
                    Location = HiveText(hive) + @"\" + keyPath + @"\" + name,
                    Target = BlockedTarget(clsid),
                    Before = isBlocked ? before! : new ChangeValue { Exists = false },
                    ReadOnlyReason = "",
                    Evidence = new List<string>
                    {
                        "来源：" + HiveText(hive) + @"\" + keyPath + @"\" + name,
                        $"CLSID：{clsid}",
                        $"组件：{(executable.Length == 0 ? "未登记 InprocServer32" : executable)}",
                        $"阻止表：{(isBlocked ? "已禁用" : "未禁用")}",
                    },
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            result.Warnings.Add($"读取 {HiveText(hive)}{keyPath} 失败：{ex.Message}");
        }
    }

    private void ReadStaticVerbs(
        RegistryHive hive,
        RegistryView view,
        ChangeScope scope,
        string root,
        ContextMenuPlace place,
        HashSet<string> seenVerb,
        ContextMenuScanResult result)
    {
        var keyPath = ClassesPrefix + root + @"\shell";
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var shell = baseKey.OpenSubKey(keyPath);
            if (shell is null)
            {
                return;
            }

            foreach (var verb in shell.GetSubKeyNames())
            {
                if (string.IsNullOrWhiteSpace(verb))
                {
                    continue;
                }

                // 64/32 视图对 shell 动词常返回同一份键；按 Hive+根+动词 去重，保留先读到的 64 位视图。
                if (!seenVerb.Add(hive + "|" + root + "|" + verb))
                {
                    continue;
                }

                using var verbKey = shell.OpenSubKey(verb);
                if (verbKey is null)
                {
                    continue;
                }

                var legacy = ReadValue(verbKey, "LegacyDisable");
                var display = ReadDisplayName(verbKey, verb);
                var command = ReadVerbCommand(verbKey);
                // 静态动词没有 InprocServer32，从 command 里取可执行文件再读发布者，分组才有意义。
                var executable = StartupCommandParser.ExtractExecutable(command) ?? "";
                if (executable.Length == 0)
                {
                    executable = ResolveBareExecutable(command);
                }

                var publisher = CleanPublisher(_trust.ReadPublisher(executable));
                var target = new ChangeTarget
                {
                    Kind = ChangeKind.ClassicContextMenu,
                    Registry = new RegistryValueTarget
                    {
                        Hive = hive == RegistryHive.CurrentUser ? HiveKind.CurrentUser : HiveKind.LocalMachine,
                        View = view switch
                        {
                            RegistryView.Registry32 => RegistryViewKind.Registry32,
                            RegistryView.Registry64 => RegistryViewKind.Registry64,
                            _ => RegistryViewKind.Default,
                        },
                        KeyPath = keyPath + @"\" + verb,
                        ValueName = "LegacyDisable",
                    },
                };

                result.Items.Add(new ContextMenuItem
                {
                    Id = $"verb:{hive}:{view}:{root}:{verb}",
                    Name = display,
                    Kind = ContextMenuKind.StaticVerb,
                    Place = place,
                    Scope = scope,
                    ExecutablePath = executable,
                    Publisher = publisher,
                    IsEnabled = !legacy.Exists,
                    CanToggle = true,
                    IsOrphan = false,
                    Location = HiveText(hive) + @"\" + keyPath + @"\" + verb,
                    Target = target,
                    Before = legacy,
                    ReadOnlyReason = "",
                    Evidence = new List<string>
                    {
                        "来源：" + HiveText(hive) + @"\" + keyPath + @"\" + verb,
                        $"命令：{(command.Length == 0 ? "未登记" : command)}",
                        $"LegacyDisable：{(legacy.Exists ? "已设置" : "未设置")}",
                    },
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            result.Warnings.Add($"读取 {HiveText(hive)}{keyPath} 失败：{ex.Message}");
        }
    }

    /// <summary>阻止表里存在、但注册表中已没有对应扩展的 CLSID：列出以便清理。</summary>
    private static void AddOrphans(
        Dictionary<string, ChangeValue> blocked,
        HashSet<string> seenClsid,
        ContextMenuScanResult result)
    {
        foreach (var (clsid, before) in blocked)
        {
            if (seenClsid.Contains(clsid))
            {
                continue;
            }

            result.Items.Add(new ContextMenuItem
            {
                Id = "orphan:" + clsid,
                Name = "残留扩展 " + clsid,
                Kind = ContextMenuKind.ShellExtension,
                Place = ContextMenuPlace.Other,
                Scope = ChangeScope.AllUsers,
                Clsid = clsid,
                IsEnabled = false,
                CanToggle = true,
                IsOrphan = true,
                Location = $@"HKLM\{BlockedKeyPath}",
                Target = BlockedTarget(clsid),
                Before = before,
                ReadOnlyReason = "",
                Evidence = new List<string>
                {
                    "阻止表中有该 CLSID，但当前注册表里找不到对应扩展。",
                    "“启用”会删除阻止表条目；残留不会影响资源管理器。",
                },
            });
        }
    }

    private static ChangeTarget BlockedTarget(string clsid) => new()
    {
        Kind = ChangeKind.ShellExtensionBlock,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.LocalMachine,
            View = RegistryViewKind.Registry64,
            KeyPath = ChangePolicy.ShellExtBlocked,
            ValueName = clsid,
        },
    };

    private static string NormalizeClsid(object? raw) =>
        raw switch
        {
            string text when Guid.TryParse(text.Trim(), out var guid) => "{" + guid.ToString("D").ToUpperInvariant() + "}",
            _ => "",
        };

    private static string ResolveInprocServer(string clsid)
    {
        // 32 位扩展的 CLSID 只注册在 Wow6432Node，必须两个视图都查。
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var classes = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view);
                using var key = classes.OpenSubKey($@"CLSID\{clsid}\InprocServer32");
                var path = key?.GetValue(null) as string;
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                return Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // 换下一个视图继续试。
            }
        }

        return "";
    }

    private static string ReadDisplayName(RegistryKey verbKey, string fallback)
    {
        var mui = verbKey.GetValue("MUIVerb") as string;
        if (!string.IsNullOrWhiteSpace(mui) && !mui.TrimStart().StartsWith('@'))
        {
            return mui.Trim();
        }

        // 默认值可能是 "@shell32.dll,-123" 这类资源引用，解析不了就退回动词名。
        var value = verbKey.GetValue(null) as string;
        return string.IsNullOrWhiteSpace(value) || value.TrimStart().StartsWith('@')
            ? fallback
            : value.Trim();
    }

    private static string ReadVerbCommand(RegistryKey verbKey)
    {
        using var command = verbKey.OpenSubKey("command");
        return command?.GetValue(null) as string ?? "";
    }

    /// <summary>
    /// 有些动词直接写 `notepad.exe %1`，没有目录部分。补成 System32 下的完整路径，
    /// 这样才读得到发布者；解析不出就返回空，不硬猜。
    /// </summary>
    private static string ResolveBareExecutable(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return "";
        }

        var first = command.Trim().Trim('"').Split(' ', 2)[0];
        if (!first.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        if (first.Contains('\\') || first.Contains('/'))
        {
            return first;
        }

        var candidate = Path.Combine(Environment.SystemDirectory, first);
        return File.Exists(candidate) ? candidate : "";
    }

    private static ChangeValue ReadValue(RegistryKey key, string name)
    {
        var exists = key.GetValueNames().Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
        if (!exists)
        {
            return new ChangeValue { Exists = false };
        }

        var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return raw switch
        {
            byte[] bytes => new ChangeValue { Exists = true, Binary = bytes },
            int number => new ChangeValue { Exists = true, Integer = number },
            string text => new ChangeValue { Exists = true, Text = text },
            _ => new ChangeValue { Exists = true, Text = raw?.ToString() ?? "" },
        };
    }

    private static string HiveText(RegistryHive hive) =>
        hive == RegistryHive.CurrentUser ? "HKCU" : "HKLM";

    /// <summary>文件版本信息里的占位符（如 “TODO: &lt;公司名&gt;”）不是有效发布者，按空处理。</summary>
    private static string CleanPublisher(string publisher)
    {
        var text = publisher.Trim();
        return text.StartsWith("TODO", StringComparison.OrdinalIgnoreCase) || text.Contains('<')
            ? ""
            : text;
    }
}
