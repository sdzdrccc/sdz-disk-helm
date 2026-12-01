using System.Text;
using Microsoft.Win32;
using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.Windows.Changes;

public sealed class ChangeItemApplier
{
    public void Apply(ChangeItem item, string backupDirectory) => Run(item, backupDirectory, undo: false);

    public void Undo(ChangeItem item, string backupDirectory) => Run(item, backupDirectory, undo: true);

    private static void Run(ChangeItem item, string backupDirectory, bool undo)
    {
        Directory.CreateDirectory(backupDirectory);
        switch (item.Kind)
        {
            case ChangeKind.StartupApproval:
            case ChangeKind.ShellExtensionBlock:
            case ChangeKind.ClassicContextMenu:
                ApplyRegistry(item, backupDirectory, undo);
                break;
            case ChangeKind.ScheduledTaskState:
                ApplyTask(item, backupDirectory, undo);
                break;
            default:
                throw new InvalidOperationException($"不支持的变更类型：{item.Kind}");
        }
    }

    private static void ApplyRegistry(ChangeItem item, string backupDirectory, bool undo)
    {
        var target = item.Target.Registry ?? throw new InvalidOperationException("缺少注册表目标。");
        var expected = undo ? item.After : item.Before;
        var next = undo ? item.Before : item.After;

        var key = OpenKey(target, writable: true);
        try
        {
            var current = key is null ? new ChangeValue { Exists = false } : ReadValue(key, target.ValueName);
            if (!Same(current, expected))
            {
                throw new InvalidOperationException("目标状态已变化，已跳过。");
            }

            File.WriteAllText(
                Path.Combine(backupDirectory, SafeId(item.Id) + ".before.json"),
                ChangeJson.Serialize(item.Before),
                new UTF8Encoding(false));

            if (!next.Exists)
            {
                key?.DeleteValue(target.ValueName, throwOnMissingValue: false);
                return;
            }

            // 批准表或 Shell 扩展阻止表在精简系统上可能整个不存在：只对这两类白名单键按需建键。
            key ??= CreateAllowedKey(target);

            if (next.Binary is not null)
            {
                key.SetValue(target.ValueName, next.Binary, RegistryValueKind.Binary);
                return;
            }

            if (next.Integer is int number)
            {
                key.SetValue(target.ValueName, number, RegistryValueKind.DWord);
                return;
            }

            key.SetValue(target.ValueName, next.Text ?? "", RegistryValueKind.String);
        }
        finally
        {
            key?.Dispose();
        }
    }

    private static void ApplyTask(ChangeItem item, string backupDirectory, bool undo)
    {
        var path = item.Target.ScheduledTask?.TaskPath
            ?? throw new InvalidOperationException("缺少任务路径。");
        dynamic service = TaskService.Connect();
        dynamic task = TaskService.GetTask(service, path);
        var current = (bool)task.Enabled ? 1 : 0;
        var expected = undo ? item.After.Integer : item.Before.Integer;
        if (expected != current)
        {
            throw new InvalidOperationException("任务状态已变化，已跳过。");
        }

        File.WriteAllText(
            Path.Combine(backupDirectory, SafeId(item.Id) + ".task.xml"),
            (string)task.Xml,
            new UTF8Encoding(false));

        task.Enabled = (undo ? item.Before.Integer : item.After.Integer) == 1;
    }

    // 备份文件名只允许 [A-Za-z0-9_-]，防止被篡改的 Id 写出目录。
    private static string SafeId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return "item";
        }

        var buffer = new char[id.Length];
        for (var i = 0; i < id.Length; i++)
        {
            var c = id[i];
            buffer[i] = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '_'
                || c == '-'
                ? c
                : '_';
        }

        return new string(buffer);
    }

    private static RegistryKey? OpenKey(RegistryValueTarget target, bool writable)
    {
        using var baseKey = RegistryKey.OpenBaseKey(HiveOf(target), ViewOf(target));
        return baseKey.OpenSubKey(target.KeyPath, writable);
    }

    // 只有批准表与 Shell 扩展阻止表这类白名单键允许在缺失时创建；其它键保持“键不存在”的失败语义。
    private static RegistryKey CreateAllowedKey(RegistryValueTarget target)
    {
        if (!ChangePolicy.IsApprovedKeyPath(target.KeyPath)
            && !ChangePolicy.IsShellExtBlockedKey(target.KeyPath))
        {
            throw new InvalidOperationException($"注册表键不存在：{target.KeyPath}");
        }

        using var baseKey = RegistryKey.OpenBaseKey(HiveOf(target), ViewOf(target));
        return baseKey.CreateSubKey(target.KeyPath, writable: true)
            ?? throw new InvalidOperationException($"无法创建注册表键：{target.KeyPath}");
    }

    private static RegistryHive HiveOf(RegistryValueTarget target) =>
        target.Hive == HiveKind.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;

    private static RegistryView ViewOf(RegistryValueTarget target) => target.View switch
    {
        RegistryViewKind.Registry32 => RegistryView.Registry32,
        RegistryViewKind.Registry64 => RegistryView.Registry64,
        _ => RegistryView.Default,
    };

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

    private static bool Same(ChangeValue left, ChangeValue right)
    {
        if (left.Exists != right.Exists) return false;
        if (!left.Exists) return true;
        if (left.Binary is not null || right.Binary is not null)
        {
            return left.Binary is not null && right.Binary is not null
                && left.Binary.AsSpan().SequenceEqual(right.Binary);
        }

        if (left.Integer is not null || right.Integer is not null) return left.Integer == right.Integer;
        return string.Equals(left.Text ?? "", right.Text ?? "", StringComparison.Ordinal);
    }
}
