namespace SdzDiskHelm.Core.Changes;

public static class ChangePolicy
{
    public const string StartupApprovedRun =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string StartupApprovedRun32 =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32";
    public const string StartupApprovedFolder =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    /// <summary>Shell 扩展阻止表：写入以 CLSID 为名、空串为值的条目即可禁用对应扩展。</summary>
    public const string ShellExtBlocked =
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";

    /// <summary>允许出现静态右键动词的 Classes 根，只认这几类，避免被指向任意注册表位置。</summary>
    private static readonly string[] ShellMenuRoots =
    {
        "*",
        "Directory",
        @"Directory\Background",
        "DesktopBackground",
        "Drive",
        "Folder",
        "AllFilesystemObjects",
        "LibraryFolder",
    };

    public static bool IsShellExtBlockedKey(string? keyPath) =>
        string.Equals(keyPath, ShellExtBlocked, StringComparison.OrdinalIgnoreCase);

    /// <summary>静态动词键格式：Software\Classes\&lt;根&gt;\shell\&lt;动词&gt;，动词不允许再分层。</summary>
    public static bool IsShellVerbKeyPath(string? keyPath)
    {
        if (string.IsNullOrWhiteSpace(keyPath))
        {
            return false;
        }

        const string prefix = @"Software\Classes\";
        if (!keyPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var rest = keyPath[prefix.Length..];
        foreach (var root in ShellMenuRoots)
        {
            var head = root + @"\shell\";
            if (!rest.StartsWith(head, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var verb = rest[head.Length..];
            return verb.Length > 0
                && !verb.Contains('\\')
                && !verb.Contains("..")
                && verb != ".";
        }

        return false;
    }

    private static readonly HashSet<string> AllowedApprovedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        StartupApprovedRun,
        StartupApprovedRun32,
        StartupApprovedFolder,
    };

    /// <summary>
    /// 批准表键是否允许在缺失时创建。只有这三个白名单键可以，启动项本体键（Run/RunOnce）永远不建。
    /// </summary>
    public static bool IsApprovedKeyPath(string? keyPath) =>
        !string.IsNullOrWhiteSpace(keyPath) && AllowedApprovedKeys.Contains(keyPath);

    public static bool IsAllowed(ChangeItem? item, out string reason)
    {
        reason = "";
        if (item is null)
        {
            reason = "缺少变更项。";
            return false;
        }

        var target = item.Target;
        if (target is null)
        {
            reason = "缺少变更目标。";
            return false;
        }

        if (item.Kind != target.Kind)
        {
            reason = "变更类型与目标类型不一致。";
            return false;
        }

        if (target.Kind == ChangeKind.StartupApproval)
        {
            var registry = target.Registry;
            if (registry is null)
            {
                reason = "缺少注册表目标。";
                return false;
            }

            var (expectedHive, expectedView) = item.Scope switch
            {
                ChangeScope.CurrentUser => (HiveKind.CurrentUser, RegistryViewKind.Default),
                ChangeScope.AllUsers => (HiveKind.LocalMachine, RegistryViewKind.Registry64),
                _ => (default(HiveKind), default(RegistryViewKind)),
            };
            if (item.Scope is not (ChangeScope.CurrentUser or ChangeScope.AllUsers))
            {
                reason = "变更范围不合法。";
                return false;
            }

            if (registry.Hive != expectedHive)
            {
                reason = "变更范围与注册表配置单元不一致。";
                return false;
            }

            if (registry.View != expectedView)
            {
                reason = "变更范围与注册表视图不一致。";
                return false;
            }
        }

        return IsAllowed(target, out reason);
    }

    public static bool IsAllowed(ChangeTarget? target, out string reason)
    {
        reason = "";
        if (target is null)
        {
            reason = "缺少变更目标。";
            return false;
        }

        if (target.Kind is not (ChangeKind.StartupApproval
            or ChangeKind.ScheduledTaskState
            or ChangeKind.ShellExtensionBlock
            or ChangeKind.ClassicContextMenu))
        {
            reason = "本期不支持该变更类型。";
            return false;
        }

        if (target.Kind == ChangeKind.StartupApproval)
        {
            var registry = target.Registry;
            if (registry is null)
            {
                reason = "缺少注册表目标。";
                return false;
            }

            if (!AllowedApprovedKeys.Contains(registry.KeyPath))
            {
                reason = "目标不在启动项白名单内。";
                return false;
            }

            if (string.IsNullOrWhiteSpace(registry.ValueName))
            {
                reason = "值名不合法。";
                return false;
            }

            return true;
        }

        if (target.Kind == ChangeKind.ShellExtensionBlock)
        {
            var registry = target.Registry;
            if (registry is null)
            {
                reason = "缺少注册表目标。";
                return false;
            }

            if (!IsShellExtBlockedKey(registry.KeyPath))
            {
                reason = "目标不是 Shell 扩展阻止表。";
                return false;
            }

            // 阻止表值名必须是 CLSID，避免被用来写任意值名。
            if (!Guid.TryParse(registry.ValueName, out _))
            {
                reason = "阻止表的值名必须是 CLSID。";
                return false;
            }

            return true;
        }

        if (target.Kind == ChangeKind.ClassicContextMenu)
        {
            var registry = target.Registry;
            if (registry is null)
            {
                reason = "缺少注册表目标。";
                return false;
            }

            if (!string.Equals(registry.ValueName, "LegacyDisable", StringComparison.OrdinalIgnoreCase))
            {
                reason = "静态动词只允许写 LegacyDisable。";
                return false;
            }

            if (!IsShellVerbKeyPath(registry.KeyPath))
            {
                reason = "目标不在右键菜单动词白名单内。";
                return false;
            }

            return true;
        }

        var task = target.ScheduledTask;
        if (task is null || string.IsNullOrWhiteSpace(task.TaskPath))
        {
            reason = "缺少任务路径。";
            return false;
        }

        if (!task.TaskPath.StartsWith('\\') || task.TaskPath.Contains("..") || task.TaskPath.Contains(@"\\"))
        {
            reason = "任务路径不合法。";
            return false;
        }

        if (task.TaskPath.StartsWith(@"\Microsoft\Windows", StringComparison.OrdinalIgnoreCase))
        {
            reason = "系统任务不在本期范围。";
            return false;
        }

        return true;
    }
}
