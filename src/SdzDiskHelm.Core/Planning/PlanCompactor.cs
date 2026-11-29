using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Planning;

/// <summary>
/// 目录清单的“按体积精简”规则：默认只展示大项、迁移建议和体积最大的若干项，
/// 其余小目录折叠为一行汇总，避免用户面对几百条无法辨认的小目录。
/// </summary>
public static class PlanCompactor
{
    public const long DefaultBigItemThreshold = 200L * 1024 * 1024;

    public const int DefaultTopCount = 30;

    public sealed class Result
    {
        public List<PlanItem> Visible { get; } = new();
        public int HiddenCount { get; set; }
        public long HiddenBytes { get; set; }
    }

    /// <summary>
    /// 保留规则（可叠加）：所有迁移建议、所有达到大项阈值的目录、体积最大的 Top N 项；
    /// 展示顺序保持传入顺序（调用方已按建议类型与大小排序）。
    /// </summary>
    public static Result Compact(
        IReadOnlyList<PlanItem> items,
        int topCount = DefaultTopCount,
        long bigItemThreshold = DefaultBigItemThreshold)
    {
        var keep = new HashSet<PlanItem>();

        foreach (var item in items.Where(i => i.Action == PlanAction.Migrate))
        {
            keep.Add(item);
        }

        foreach (var item in items.Where(i => i.Observation.SizeBytes >= bigItemThreshold))
        {
            keep.Add(item);
        }

        foreach (var item in items.OrderByDescending(i => i.Observation.SizeBytes).Take(Math.Max(0, topCount)))
        {
            keep.Add(item);
        }

        var result = new Result();
        foreach (var item in items)
        {
            if (keep.Contains(item))
            {
                result.Visible.Add(item);
            }
            else
            {
                result.HiddenCount++;
                result.HiddenBytes += item.Observation.SizeBytes;
            }
        }

        return result;
    }
}
