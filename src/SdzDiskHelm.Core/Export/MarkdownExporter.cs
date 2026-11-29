using System.Text;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Export;

/// <summary>Markdown 方案导出（设计文档 §10.4）。</summary>
public static class MarkdownExporter
{
    public static string Export(PlanReport report)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# 磁盘治理方案");
        builder.AppendLine();
        builder.AppendLine($"- 生成时间：{report.GeneratedAt:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"- 扫描开始：{report.Scan.StartedAt:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"- 扫描结束：{report.Scan.FinishedAt:yyyy-MM-dd HH:mm:ss}");
        builder.AppendLine($"- 扫描完整性：{report.Scan.CompletenessText}");
        if (!report.Scan.IsComplete)
        {
            builder.AppendLine($"- 不完整原因：{report.Scan.IncompleteReason}");
        }

        builder.AppendLine("- 说明：本报告只包含建议，不包含任何已执行的迁移或删除操作。");
        builder.AppendLine();

        builder.AppendLine("## 卷信息");
        builder.AppendLine();
        builder.AppendLine("| 盘符 | 卷标 | 文件系统 | 总容量 | 可用 | 规范允许类型 |");
        builder.AppendLine("|---|---|---|---:|---:|---|");
        foreach (var volume in report.Volumes)
        {
            builder.AppendLine(
                $"| {volume.DriveLetter}: | {Escape(volume.Label)} | {volume.FileSystem} | " +
                $"{PlanItem.FormatSize(volume.TotalBytes)} | {PlanItem.FormatSize(volume.FreeBytes)} | " +
                $"{Escape(volume.AllowedTypesText)} |");
        }

        builder.AppendLine();
        builder.AppendLine("## 概览");
        builder.AppendLine();
        builder.AppendLine("| 动作 | 数量 |");
        builder.AppendLine("|---|---:|");
        foreach (var action in new[] { PlanAction.Migrate, PlanAction.ManualReview, PlanAction.Keep })
        {
            var count = report.Items.Count(i => i.Action == action);
            builder.AppendLine($"| {action.Display()} | {count} |");
        }

        builder.AppendLine();
        builder.AppendLine("## 目录明细");
        builder.AppendLine();

        var index = 1;
        foreach (var item in report.Items.OrderByDescending(i => i.Action == PlanAction.Migrate)
                     .ThenByDescending(i => i.Observation.SizeBytes))
        {
            builder.AppendLine($"### {index}. {Escape(item.What)}");
            builder.AppendLine();
            builder.AppendLine($"- 这是什么：{Escape(item.What)}");
            builder.AppendLine($"- 现在在哪、占多大：{Escape(item.Where)}，{item.SizeText}");
            builder.AppendLine($"- 为什么不符合规范：{Escape(item.WhyNotCompliant)}");
            builder.AppendLine($"- 建议移到：{Escape(item.Target)}");
            builder.AppendLine($"- 置信度与风险：{item.ConfidenceAndRisk}");
            builder.AppendLine($"- 执行前准备：{Escape(item.PreconditionsText)}");
            builder.AppendLine($"- 失败后恢复：{Escape(item.RollbackText)}");
            if (item.Note.Length > 0)
            {
                builder.AppendLine($"- 补充说明：{Escape(item.Note)}");
            }

            if (item.Observation.MatchEvidence.Length > 0)
            {
                builder.AppendLine($"- 归属证据：{Escape(item.Observation.MatchEvidence)}");
            }

            builder.AppendLine();
            index++;
        }

        return builder.ToString();
    }

    private static string Escape(string text) =>
        text.Replace("|", "\\|", StringComparison.Ordinal);
}
