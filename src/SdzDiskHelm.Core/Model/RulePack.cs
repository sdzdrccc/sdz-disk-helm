using System.Text.Json;
using System.Text.Json.Serialization;

namespace SdzDiskHelm.Core.Model;

/// <summary>声明式规则包（设计文档 §9）。规则只能描述匹配、分类、路由和元数据。</summary>
public sealed class RulePack
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string License { get; set; } = "";
    public RuleSource Source { get; set; } = RuleSource.Builtin;
    public string Description { get; set; } = "";
    public DateTimeOffset? VerifiedAt { get; set; }
    public List<PathRule> Rules { get; set; } = new();
}

public sealed class PathRule
{
    public string Id { get; set; } = "";
    public string ApplicationId { get; set; } = "";
    public string ApplicationName { get; set; } = "";
    public List<string> Aliases { get; set; } = new();
    public string Publisher { get; set; } = "";
    public MatchSpec Match { get; set; } = new();
    public Classification Classification { get; set; } = new();
    public RoutingSpec Routing { get; set; } = new();
    public RuleMeta Metadata { get; set; } = new();
}

public sealed class MatchSpec
{
    /// <summary>路径模式，使用 %LOCALAPPDATA% 等变量；以 \* 结尾表示仅匹配直接子目录。</summary>
    public List<string> PathPatterns { get; set; } = new();

    /// <summary>目录签名：目录入口名，命中即作为归属证据。</summary>
    public List<string> DirectorySignatures { get; set; } = new();

    /// <summary>注册表项（第一版仅作为资料与证据标注，不读取键值）。</summary>
    public List<string> RegistryKeys { get; set; } = new();
}

public sealed class Classification
{
    public ContentType ContentType { get; set; } = ContentType.Unknown;
    public string Purpose { get; set; } = "";
    public bool Regenerable { get; set; }
    public Sensitivity Sensitivity { get; set; } = Sensitivity.Medium;
    public bool Migratable { get; set; } = true;
}

public sealed class RoutingSpec
{
    /// <summary>允许存放该数据的目标内容类型集合；为空表示不额外限制。</summary>
    public List<ContentType> AllowedTypes { get; set; } = new();

    public string Note { get; set; } = "";
}

public sealed class RuleMeta
{
    public DateTimeOffset? VerifiedAt { get; set; }
    public string Notes { get; set; } = "";

    /// <summary>应用是否提供官方迁移/存储位置设置。</summary>
    public bool OfficialMigration { get; set; }
}

public static class RulePackJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static RulePack Deserialize(string json) =>
        JsonSerializer.Deserialize<RulePack>(json, Options)
        ?? throw new InvalidOperationException("规则包为空或格式不正确。");

    public static string Serialize(RulePack pack) => JsonSerializer.Serialize(pack, Options);

    public static DiskSpecification DeserializeSpec(string json) =>
        JsonSerializer.Deserialize<DiskSpecification>(json, Options)
        ?? throw new InvalidOperationException("规范文件为空或格式不正确。");

    public static string SerializeSpec(DiskSpecification spec) => JsonSerializer.Serialize(spec, Options);
}

/// <summary>内置保守规则包（随应用发布，设计文档 §9.4）。</summary>
public static class BuiltInRulePack
{
    public static string Json
    {
        get
        {
            using var stream = typeof(BuiltInRulePack).Assembly
                .GetManifestResourceStream("SdzDiskHelm.Core.builtin.rules.json");
            if (stream is null)
            {
                throw new InvalidOperationException("内置规则包资源缺失。");
            }

            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }

    public static RulePack Load()
    {
        var pack = RulePackJson.Deserialize(Json);
        pack.Source = RuleSource.Builtin;
        return pack;
    }
}
