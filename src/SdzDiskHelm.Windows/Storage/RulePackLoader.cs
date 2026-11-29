using System.Text;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Core.Rules;

namespace SdzDiskHelm.Windows.Storage;

/// <summary>用户/社区规则包加载（设计文档 §9.4）。校验失败整包拒绝，不静默跳过。</summary>
public sealed class RulePackLoader
{
    public sealed class LoadResult
    {
        public List<RulePack> Packs { get; } = new();
        public List<string> Errors { get; } = new();
    }

    public LoadResult Load(string rulesDirectory)
    {
        var result = new LoadResult();
        if (!Directory.Exists(rulesDirectory))
        {
            return result;
        }

        foreach (var file in Directory.EnumerateFiles(rulesDirectory, "*.json", SearchOption.TopDirectoryOnly))
        {
            try
            {
                var pack = RulePackJson.Deserialize(File.ReadAllText(file, Encoding.UTF8));
                var validation = RulePackValidator.Validate(pack);
                if (!validation.IsValid)
                {
                    result.Errors.Add($"{Path.GetFileName(file)}: {validation.ErrorText}");
                    continue;
                }

                if (pack.Source == RuleSource.Builtin)
                {
                    pack.Source = RuleSource.Community;
                }

                result.Packs.Add(pack);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
            {
                result.Errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }

        return result;
    }
}
