using System.Text;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Core.Rules;

namespace SdzDiskHelm.Core.Planning;

public sealed class PlanResult
{
    public List<Finding> Findings { get; } = new();
    public List<PlanItem> Items { get; } = new();
}

/// <summary>
/// 方案生成器（设计文档 §10）。只生成保留／迁移建议／人工确认，不执行任何操作。
/// </summary>
public sealed class PlanGenerator
{
    public PlanResult Generate(
        IReadOnlyList<DirectoryObservation> observations,
        IReadOnlyList<VolumeRecord> volumes,
        DiskSpecification specification,
        IReadOnlyList<RulePack> packs)
    {
        var rules = packs
            .SelectMany(p => p.Rules)
            .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var result = new PlanResult();

        foreach (var observation in observations)
        {
            var volume = volumes.FirstOrDefault(v =>
                string.Equals(v.Id, observation.VolumeId, StringComparison.OrdinalIgnoreCase));
            if (volume is null)
            {
                continue;
            }

            var compliant = SpecEvaluator.IsCompliant(observation, volume, out var reason);
            var item = BuildItem(observation, volume, volumes, specification, rules, compliant, reason);
            result.Items.Add(item);

            result.Findings.Add(new Finding
            {
                Observation = observation,
                Volume = volume,
                IsCompliant = compliant,
                Difference = compliant ? "" : item.ReasonNotCompliant,
                Evidence = observation.MatchEvidence,
            });
        }

        return result;
    }

    private static PlanItem BuildItem(
        DirectoryObservation observation,
        VolumeRecord volume,
        IReadOnlyList<VolumeRecord> volumes,
        DiskSpecification specification,
        IReadOnlyDictionary<string, PathRule> rules,
        bool compliant,
        string reason)
    {
        PathRule? rule = observation.MatchedRuleId is { Length: > 0 } id && rules.TryGetValue(id, out var found)
            ? found
            : null;

        if (observation.ContentType == ContentType.Unknown || observation.Confidence == Confidence.Unknown)
        {
            return Manual(observation, "未识别归属，按规范不生成迁移建议。", "未知内容不被视为垃圾。");
        }

        if (observation.ScanState != ScanState.Complete)
        {
            return Manual(
                observation,
                $"扫描状态为{observation.ScanState.Display()}，无法给出可靠建议。",
                "状态不稳定或权限不足的内容需要人工确认。");
        }

        if (compliant)
        {
            return new PlanItem
            {
                Observation = observation,
                Action = PlanAction.Keep,
                Risk = RiskFor(observation),
                Note = "符合当前磁盘规范。",
                Preconditions = new List<string>(),
                Rollback = new List<string>(),
            };
        }

        if (observation.Confidence == Confidence.Possible)
        {
            return Manual(
                observation,
                "归属为按位置推断的疑似结果，确认归属后才生成迁移建议。",
                "点“确认归属”可升级为确定，随后自动重算方案。");
        }

        if (!observation.Migratable)
        {
            return Manual(observation, "该内容被规则标记为不可迁移。", "需人工评估。");
        }

        var target = ChooseTarget(observation, volume, volumes, specification, rule, out var targetNote);
        if (target is null)
        {
            return Manual(observation, reason, targetNote);
        }

        var (targetVolume, targetPath, enoughSpace) = target.Value;
        var risk = RiskFor(observation);
        if (!enoughSpace)
        {
            risk = RiskLevel.High;
        }

        var preconditions = PreconditionsFor(observation, rule);
        var rollback = RollbackFor(observation);

        return new PlanItem
        {
            Observation = observation,
            Action = PlanAction.Migrate,
            Risk = risk,
            TargetVolumeId = targetVolume.Id,
            TargetDriveLetter = targetVolume.DriveLetter,
            TargetPath = targetPath,
            ReasonNotCompliant = reason,
            Note = targetNote,
            Preconditions = preconditions,
            Rollback = rollback,
        };
    }

    private static PlanItem Manual(DirectoryObservation observation, string reason, string note) => new()
    {
        Observation = observation,
        Action = PlanAction.ManualReview,
        Risk = RiskLevel.Unknown,
        ReasonNotCompliant = reason,
        Note = note,
        Preconditions = new List<string> { "人工确认内容归属与可迁移性" },
        Rollback = new List<string> { "未执行任何操作，无需回滚" },
    };

    private static (VolumeRecord Volume, string Path, bool EnoughSpace)? ChooseTarget(
        DirectoryObservation observation,
        VolumeRecord source,
        IReadOnlyList<VolumeRecord> volumes,
        DiskSpecification specification,
        PathRule? rule,
        out string note)
    {
        note = "";

        var candidates = volumes
            .Where(v => !v.IsSystem)
            .Where(v => !string.Equals(v.Id, source.Id, StringComparison.OrdinalIgnoreCase))
            .Where(v => v.AllowedTypes.Contains(observation.ContentType))
            .Where(v => rule is null
                        || rule.Routing.AllowedTypes.Count == 0
                        || rule.Routing.AllowedTypes.Contains(observation.ContentType))
            .OrderByDescending(v => v.FreeBytes)
            .ToList();

        if (candidates.Count == 0)
        {
            note = "没有允许存放该类型的非系统卷。";
            return null;
        }

        var required = observation.SizeBytes + Math.Max(512L * 1024 * 1024, (long)(observation.SizeBytes * 0.05));
        var best = candidates[0];
        var enough = best.FreeBytes >= required;
        if (!enough)
        {
            note = $"候选卷剩余空间可能不足（需要约 {PlanItem.FormatSize(required)}）。";
        }

        var policy = specification.PolicyFor(best.Id);
        var root = ChooseRoot(policy, observation.ContentType);
        var folderName = TargetFolderName(observation);
        var path = $"{best.RootPath}{root}\\{folderName}";

        return (best, path, enough);
    }

    private static string ChooseRoot(VolumePolicy? policy, ContentType type)
    {
        var preferred = type switch
        {
            ContentType.Cache => "Cache",
            ContentType.Application => "Apps",
            ContentType.Game => "Games",
            ContentType.Project => "Projects",
            ContentType.UserData => "UserData",
            ContentType.Media => "Media",
            ContentType.Archive => "Archive",
            _ => "Data",
        };

        if (policy is null || policy.RootDirectories.Count == 0)
        {
            return preferred;
        }

        var match = policy.RootDirectories.FirstOrDefault(r =>
            string.Equals(r, preferred, StringComparison.OrdinalIgnoreCase));
        return match ?? policy.RootDirectories[0];
    }

    /// <summary>
    /// 目标目录名只用 ASCII：优先用应用标识（tencent.wechat → tencent-wechat），
    /// 其次用本身已是 ASCII 的名称；中文等非 ASCII 名称退化为稳定的短哈希目录名。
    /// </summary>
    private static string TargetFolderName(DirectoryObservation observation)
    {
        var byId = ToAsciiSlug(observation.AppId);
        if (byId.Length > 0)
        {
            return byId;
        }

        foreach (var candidate in new[] { observation.AppName, observation.DisplayName })
        {
            var slug = ToAsciiSlug(candidate);
            if (slug.Length > 0)
            {
                return slug;
            }
        }

        return "app-" + StableHash(observation.Path);
    }

    private static string ToAsciiSlug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
            else if (builder.Length > 0 && builder[^1] != '-')
            {
                builder.Append('-');
            }
        }

        return builder.ToString().Trim('-');
    }

    private static string StableHash(string text)
    {
        var hash = 2166136261u;
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        return hash.ToString("x8");
    }

    private static RiskLevel RiskFor(DirectoryObservation observation)
    {
        if (observation.Regenerable)
        {
            return RiskLevel.Low;
        }

        return observation.ContentType switch
        {
            ContentType.Media or ContentType.Archive => RiskLevel.Low,
            ContentType.Cache => RiskLevel.Low,
            ContentType.UserData => observation.Sensitivity == Sensitivity.High
                ? RiskLevel.High
                : RiskLevel.Medium,
            ContentType.Application or ContentType.Game or ContentType.Project => RiskLevel.Medium,
            ContentType.System => RiskLevel.High,
            _ => RiskLevel.Unknown,
        };
    }

    private static List<string> PreconditionsFor(DirectoryObservation observation, PathRule? rule)
    {
        var list = new List<string>();

        if (rule?.Metadata.OfficialMigration == true)
        {
            list.Add(observation.ContentType == ContentType.UserData && rule.Id.StartsWith("user.", StringComparison.Ordinal)
                ? "优先使用 Windows 的库/存储位置设置迁移"
                : "优先使用应用自带的存储位置/迁移设置");
        }

        switch (observation.ContentType)
        {
            case ContentType.Cache:
                list.Add("确认没有程序正在使用该缓存");
                list.Add("确认缓存可被应用重建");
                break;
            case ContentType.UserData:
                list.Add("关闭对应应用并完成备份");
                list.Add("确认应用支持修改数据目录，或使用官方迁移功能");
                break;
            case ContentType.Application:
                list.Add("通过应用安装器改变安装位置，不要直接剪切");
                break;
            case ContentType.Game:
                list.Add("关闭游戏平台客户端，使用平台自带移动功能或重装");
                break;
            case ContentType.Project:
                list.Add("关闭 IDE 或编辑器");
                break;
            case ContentType.Media:
            case ContentType.Archive:
                list.Add("关闭占用该目录的播放器或压缩工具");
                break;
        }

        if (list.Count == 0)
        {
            list.Add("人工确认执行方式");
        }

        return list;
    }

    private static List<string> RollbackFor(DirectoryObservation observation) => new()
    {
        "复制完成并校验后再处理原目录，失败时保留原位置",
        "若应用按绝对路径记录位置，将设置改回原路径",
    };
}
