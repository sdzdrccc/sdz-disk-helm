using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Planning;

/// <summary>规范对照（设计文档 §4.3 / §4.5）。</summary>
public static class SpecEvaluator
{
    public static bool IsCompliant(
        DirectoryObservation observation,
        VolumeRecord volume,
        out string reason)
    {
        reason = "";

        if (observation.ContentType == ContentType.Unknown)
        {
            reason = "未识别内容，无法判断是否符合规范。";
            return false;
        }

        if (volume.AllowedTypes.Contains(observation.ContentType))
        {
            return true;
        }

        reason = volume.IsSystem
            ? $"位于系统盘，规范要求系统盘只放系统内容；当前为{observation.ContentType.Display()}。"
            : $"当前盘未允许{observation.ContentType.Display()}，规范差异。";
        return false;
    }
}
