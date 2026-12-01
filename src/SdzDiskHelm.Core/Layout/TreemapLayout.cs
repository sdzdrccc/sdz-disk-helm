namespace SdzDiskHelm.Core.Layout;

/// <summary>树图里一个矩形块的位置和尺寸。</summary>
public readonly record struct TreemapRect(double X, double Y, double Width, double Height);

/// <summary>
/// Squarified Treemap 布局：把权重映射成尽量接近正方形的矩形，按权重降序排列。
/// 只做纯几何计算，不依赖 WPF，便于单独测试。
/// </summary>
public static class TreemapLayout
{
    public static IReadOnlyList<TreemapRect> Squarify(IReadOnlyList<double> weights, TreemapRect bounds)
    {
        var result = new TreemapRect[weights.Count];
        if (weights.Count == 0 || bounds.Width <= 0 || bounds.Height <= 0)
        {
            return result;
        }

        var items = weights
            .Select((weight, index) => (Index: index, Weight: Math.Max(0, weight)))
            .OrderByDescending(item => item.Weight)
            .ToList();

        var total = items.Sum(item => item.Weight);
        if (total <= 0)
        {
            return result;
        }

        var scale = bounds.Width * bounds.Height / total;
        var scaled = items.Select(item => (item.Index, Area: item.Weight * scale)).ToList();

        var remaining = bounds;
        var cursor = 0;
        var row = new List<(int Index, double Area)>();

        while (cursor < scaled.Count)
        {
            var shortSide = Math.Min(remaining.Width, remaining.Height);
            if (shortSide <= 0)
            {
                break;
            }

            row.Clear();
            while (cursor < scaled.Count)
            {
                var candidate = new List<(int Index, double Area)>(row) { scaled[cursor] };
                if (row.Count > 0 && Worst(candidate, shortSide) > Worst(row, shortSide))
                {
                    break;
                }

                row.Add(scaled[cursor]);
                cursor++;
            }

            if (row.Count == 0)
            {
                break;
            }

            var rowArea = row.Sum(item => item.Area);
            var horizontal = remaining.Width >= remaining.Height;
            var thickness = horizontal ? rowArea / remaining.Height : rowArea / remaining.Width;
            if (!double.IsFinite(thickness) || thickness <= 0)
            {
                break;
            }

            var offset = 0d;
            foreach (var item in row)
            {
                var length = thickness > 0 ? item.Area / thickness : 0;
                result[item.Index] = horizontal
                    ? new TreemapRect(remaining.X, remaining.Y + offset, thickness, length)
                    : new TreemapRect(remaining.X + offset, remaining.Y, length, thickness);
                offset += length;
            }

            remaining = horizontal
                ? new TreemapRect(remaining.X + thickness, remaining.Y, remaining.Width - thickness, remaining.Height)
                : new TreemapRect(remaining.X, remaining.Y + thickness, remaining.Width, remaining.Height - thickness);
        }

        return result;
    }

    /// <summary>一行的最大宽高比；越小越接近正方形。</summary>
    private static double Worst(IReadOnlyList<(int Index, double Area)> row, double shortSide)
    {
        if (row.Count == 0 || shortSide <= 0)
        {
            return double.MaxValue;
        }

        var sum = row.Sum(item => item.Area);
        var max = row.Max(item => item.Area);
        var min = row.Min(item => item.Area);
        if (sum <= 0 || min <= 0)
        {
            return double.MaxValue;
        }

        var side2 = shortSide * shortSide;
        return Math.Max(side2 * max / (sum * sum), (sum * sum) / (side2 * min));
    }
}
