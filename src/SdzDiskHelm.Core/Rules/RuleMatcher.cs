using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Rules;

public sealed class RuleMatch
{
    public PathRule? Rule { get; init; }
    public RuleSource Source { get; init; } = RuleSource.Builtin;
    public string ApplicationId { get; init; } = "";
    public string ApplicationName { get; init; } = "";
    public ContentType ContentType { get; init; } = ContentType.Unknown;
    public string Purpose { get; init; } = "";
    public bool Regenerable { get; init; }
    public Sensitivity Sensitivity { get; init; } = Sensitivity.Medium;
    public bool Migratable { get; init; } = true;
    public bool OfficialMigration { get; init; }
    public Confidence Confidence { get; init; } = Confidence.Unknown;
    public string Evidence { get; init; } = "";
    public int Specificity { get; init; }
}

/// <summary>
/// 应用归属匹配（设计文档 §8）。证据来源叠加，按 用户 &gt; 社区 &gt; 内置 的优先级选取；
/// 同源内按匹配路径的具体程度（更长前缀）排序。
/// </summary>
public sealed class RuleMatcher
{
    private readonly List<(RulePack Pack, PathRule Rule)> _rules;
    private readonly IReadOnlyDictionary<string, string> _variables;
    private readonly IReadOnlyList<ApplicationInfo> _installedApps;
    private readonly List<PathOverride> _overrides;

    public RuleMatcher(
        IEnumerable<RulePack> packs,
        IReadOnlyDictionary<string, string> variables,
        IReadOnlyList<ApplicationInfo> installedApps,
        IEnumerable<PathOverride> overrides)
    {
        _rules = packs
            .SelectMany(pack => pack.Rules.Select(rule => (Pack: pack, Rule: rule)))
            .ToList();
        _variables = variables;
        _installedApps = installedApps;
        _overrides = overrides.ToList();
    }

    public RuleMatch? Match(DirectoryObservation observation)
    {
        var path = PathVariables.Normalize(observation.Path);

        var userOverride = _overrides
            .Where(o => o.ContentType != ContentType.Unknown
                        && string.Equals(PathVariables.Normalize(o.Path), path, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(o => PathVariables.Normalize(o.Path).Length)
            .FirstOrDefault();

        if (userOverride is not null)
        {
            return new RuleMatch
            {
                Source = RuleSource.User,
                ApplicationId = userOverride.ApplicationId,
                ApplicationName = string.IsNullOrWhiteSpace(userOverride.ApplicationName)
                    ? observation.DisplayName
                    : userOverride.ApplicationName,
                ContentType = userOverride.ContentType,
                Purpose = userOverride.Note,
                Confidence = Confidence.Confirmed,
                Evidence = $"用户纠正：{userOverride.Path}",
                Specificity = PathVariables.Normalize(userOverride.Path).Length,
            };
        }

        RuleMatch? best = null;

        foreach (var (pack, rule) in _rules)
        {
            var candidate = MatchRule(pack, rule, path, observation);
            if (candidate is null)
            {
                continue;
            }

            if (best is null || IsBetter(candidate, best))
            {
                best = candidate;
            }
        }

        if (best is not null)
        {
            return best;
        }

        // 没有任何路径规则命中时，退回“已安装应用安装位置”这一条强证据。
        var installed = _installedApps
            .Where(app => app.InstallLocation.Length > 0
                          && PathVariables.IsSameOrUnder(path, app.InstallLocation))
            .OrderByDescending(app => app.InstallLocation.Length)
            .FirstOrDefault();

        if (installed is not null)
        {
            return new RuleMatch
            {
                ApplicationId = installed.Id,
                ApplicationName = installed.DisplayName,
                ContentType = installed.ContentType,
                Purpose = "已安装应用的安装目录",
                Sensitivity = installed.Sensitivity,
                Confidence = Confidence.Probable,
                Evidence = $"注册表安装位置：{installed.InstallLocation}",
                Specificity = installed.InstallLocation.Length,
            };
        }

        return null;
    }

    private static bool IsBetter(RuleMatch candidate, RuleMatch current)
    {
        if (candidate.Source != current.Source)
        {
            return candidate.Source < current.Source;
        }

        if (candidate.Specificity != current.Specificity)
        {
            return candidate.Specificity > current.Specificity;
        }

        return string.CompareOrdinal(candidate.Rule?.Id, current.Rule?.Id) < 0;
    }

    private RuleMatch? MatchRule(RulePack pack, PathRule rule, string path, DirectoryObservation observation)
    {
        var strongPath = false;
        var weakPath = false;
        var matchedPrefix = "";
        var specificity = 0;
        string? matchedPattern = null;
        string? expandError = null;

        foreach (var pattern in rule.Match.PathPatterns)
        {
            if (!PathVariables.TryExpand(pattern, _variables, out var expandedRaw, out var error))
            {
                expandError = error;
                continue;
            }

            var expanded = PathVariables.Normalize(expandedRaw);
            var wildcard = expanded.EndsWith("\\*", StringComparison.Ordinal);
            var basePath = wildcard ? PathVariables.Normalize(expanded[..^2]) : expanded;

            bool hit;
            if (wildcard)
            {
                var wildcardParent = GetParent(path);
                hit = wildcardParent is not null
                      && string.Equals(wildcardParent, basePath, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                hit = PathVariables.IsSameOrUnder(path, basePath);
            }

            if (!hit)
            {
                continue;
            }

            var variableRoot = ExpandVariableRoot(pattern);
            var depth = variableRoot is null
                ? PathVariables.Depth(basePath)
                : PathVariables.Depth(basePath) - PathVariables.Depth(variableRoot);
            var strong = depth >= 2;

            if (!strong && strongPath)
            {
                continue;
            }

            strongPath |= strong;
            weakPath |= !strong;
            if (basePath.Length >= specificity)
            {
                specificity = basePath.Length;
                matchedPrefix = basePath;
                matchedPattern = pattern;
            }
        }

        var signature = rule.Match.DirectorySignatures.Any(s =>
            observation.ChildNames.Any(n => string.Equals(n, s, StringComparison.OrdinalIgnoreCase)));

        var registry = rule.Match.RegistryKeys.Count > 0
                       && _installedApps.Any(app =>
                           app.InstallLocation.Length > 0
                           && PathVariables.IsSameOrUnder(path, app.InstallLocation));

        if (!strongPath && !weakPath && !signature && !registry)
        {
            return null;
        }

        var strongCount = (strongPath ? 1 : 0) + (registry ? 1 : 0);
        var confidence = strongCount >= 2 || (strongCount >= 1 && signature)
            ? Confidence.Confirmed
            : strongCount >= 1 || weakPath || signature
                ? Confidence.Probable
                : Confidence.Unknown;

        var evidenceParts = new List<string>();
        if (strongPath)
        {
            evidenceParts.Add($"路径精确匹配 {matchedPattern} → {matchedPrefix}");
        }
        else if (weakPath)
        {
            evidenceParts.Add($"路径宽泛匹配 {matchedPattern} → {matchedPrefix}");
        }

        if (signature)
        {
            evidenceParts.Add("目录签名命中");
        }

        if (registry)
        {
            evidenceParts.Add("注册表安装位置命中");
        }

        if (expandError is not null && evidenceParts.Count == 0)
        {
            return null;
        }

        return new RuleMatch
        {
            Rule = rule,
            Source = pack.Source,
            ApplicationId = rule.ApplicationId,
            ApplicationName = rule.ApplicationName,
            ContentType = rule.Classification.ContentType,
            Purpose = rule.Classification.Purpose,
            Regenerable = rule.Classification.Regenerable,
            Sensitivity = rule.Classification.Sensitivity,
            Migratable = rule.Classification.Migratable,
            OfficialMigration = rule.Metadata.OfficialMigration,
            Confidence = confidence,
            Evidence = string.Join("；", evidenceParts),
            Specificity = specificity,
        };
    }

    private string? ExpandVariableRoot(string pattern)
    {
        var match = System.Text.RegularExpressions.Regex.Match(pattern, @"%([^%]+)%");
        if (!match.Success)
        {
            return null;
        }

        var name = match.Groups[1].Value;
        var key = _variables.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        return key is null ? null : PathVariables.Normalize(_variables[key]);
    }

    private static string? GetParent(string path)
    {
        var normalized = PathVariables.Normalize(path);
        var index = normalized.LastIndexOf('\\');
        if (index <= 2)
        {
            return null;
        }

        return normalized[..index];
    }
}
