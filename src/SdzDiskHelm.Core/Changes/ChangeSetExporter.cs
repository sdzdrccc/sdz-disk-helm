using System.Text;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Changes;

public static class ChangeSetExporter
{
    public static string ToMarkdown(ChangeSet set)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# 变更集 {set.Id}");
        builder.AppendLine();
        builder.AppendLine($"- 时间：{set.CreatedAt:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"- 系统版本：{set.OsBuild}");
        builder.AppendLine($"- 状态：{StatusText(set.Status)}");
        builder.AppendLine($"- 条目：{set.Items.Count}");
        builder.AppendLine();

        foreach (var item in set.Items)
        {
            builder.AppendLine($"## {item.Title}");
            builder.AppendLine();
            builder.AppendLine($"- 动作：{ActionText(item)}");
            builder.AppendLine($"- 范围：{ScopeText(item.Scope)}");
            builder.AppendLine($"- 风险：{RiskText(item.Risk)}");
            builder.AppendLine($"- 执行结果：{StateText(item.State)}");
            if (item.Error.Length > 0)
            {
                builder.AppendLine($"- 错误：{item.Error}");
            }

            builder.AppendLine($"- 命令：{item.Summary}");
            foreach (var evidence in item.Evidence)
            {
                builder.AppendLine($"- 依据：{evidence}");
            }

            builder.AppendLine($"- 撤销：{item.UndoNote}");
            builder.AppendLine();
        }

        return builder.ToString();
    }

    /// <summary>
    /// 报告是给普通用户看的，动作按“改完之后是什么状态”描述成中文短语，
    /// 不暴露 StartupApproval / ScheduledTaskState 这类内部枚举。
    /// </summary>
    private static string ActionText(ChangeItem item) => item.Kind switch
    {
        // 注册表 StartupApproved 首字节：0x03 表示禁用，其余（0x02/0x06）表示启用。
        ChangeKind.StartupApproval => item.After.Binary is { Length: > 0 } bytes && bytes[0] == 0x03
            ? "禁用启动项"
            : "启用启动项",
        // 计划任务 Enabled 值：1 表示启用，0 表示禁用。
        ChangeKind.ScheduledTaskState => item.After.Integer == 1 ? "启用计划任务" : "禁用计划任务",
        _ => "变更",
    };

    private static string ScopeText(ChangeScope scope) => scope switch
    {
        ChangeScope.CurrentUser => "当前用户",
        ChangeScope.AllUsers => "全机",
        _ => "未知",
    };

    private static string RiskText(RiskLevel risk) => risk switch
    {
        RiskLevel.Low => "低",
        RiskLevel.Medium => "中",
        RiskLevel.High => "需留意",
        _ => "未知",
    };

    private static string StateText(ChangeItemState state) => state switch
    {
        ChangeItemState.Succeeded => "成功",
        ChangeItemState.Failed => "失败",
        ChangeItemState.Skipped => "跳过",
        _ => "未执行",
    };

    /// <summary>集合状态同样面向普通用户，报告里不出现 ChangeSetStatus 的英文枚举名。</summary>
    private static string StatusText(ChangeSetStatus status) => status switch
    {
        ChangeSetStatus.Pending => "待执行",
        ChangeSetStatus.Running => "执行中",
        ChangeSetStatus.PartiallySucceeded => "部分完成",
        ChangeSetStatus.Succeeded => "成功",
        ChangeSetStatus.Failed => "失败",
        ChangeSetStatus.Undone => "已撤销",
        _ => "未知",
    };
}
