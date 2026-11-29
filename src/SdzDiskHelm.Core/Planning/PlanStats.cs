using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Planning;

/// <summary>按体积统计识别覆盖：内容类型未知的目录计为“未知”，其余计为“已识别”。</summary>
public static class PlanStats
{
    public sealed class Coverage
    {
        public long KnownBytes { get; set; }
        public long UnknownBytes { get; set; }

        public long TotalBytes => KnownBytes + UnknownBytes;

        public double Percent => TotalBytes == 0 ? 0 : (double)KnownBytes / TotalBytes * 100;
    }

    public static Coverage Compute(IReadOnlyList<PlanItem> items)
    {
        var coverage = new Coverage();
        foreach (var item in items)
        {
            if (item.Observation.ContentType == ContentType.Unknown)
            {
                coverage.UnknownBytes += item.Observation.SizeBytes;
            }
            else
            {
                coverage.KnownBytes += item.Observation.SizeBytes;
            }
        }

        return coverage;
    }
}
