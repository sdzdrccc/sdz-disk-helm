using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Core.Rules;

public sealed class ValidationResult
{
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();
    public bool IsValid => Errors.Count == 0;

    public string ErrorText => string.Join(Environment.NewLine, Errors);
}

/// <summary>
/// 规则包校验（设计文档 §9.3）。拒绝整份规则包而不是静默跳过危险规则。
/// 第一版不依赖外部 JSON Schema 库，结构校验与安全性校验均在代码中完成。
/// </summary>
public static class RulePackValidator
{
    private static readonly HashSet<string> AllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MIT",
        "Apache-2.0",
        "BSD-2-Clause",
        "BSD-3-Clause",
        "CC0-1.0",
        "CC-BY-4.0",
        "MS-PL",
        "Unlicense",
    };

    private static readonly System.Text.RegularExpressions.Regex DangerousExtensionPattern = new(
        @"\.(exe|dll|sys|ps1|bat|cmd|vbs|js|msi|scr|com)(\\|$|""|\s)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    private static readonly string[] DangerousTokens =
    {
        "powershell", "pwsh", "cmd.exe", "wscript", "cscript", "rundll32", "regsvr32",
    };

    public static ValidationResult Validate(RulePack pack)
    {
        var result = new ValidationResult();

        if (string.IsNullOrWhiteSpace(pack.Id)) result.Errors.Add("规则包缺少 id。");
        if (string.IsNullOrWhiteSpace(pack.Name)) result.Errors.Add("规则包缺少 name。");
        if (string.IsNullOrWhiteSpace(pack.Version)) result.Errors.Add("规则包缺少 version。");

        if (string.IsNullOrWhiteSpace(pack.License))
        {
            result.Errors.Add("规则包缺少 license。");
        }
        else if (!AllowedLicenses.Contains(pack.License))
        {
            result.Errors.Add($"许可证 {pack.License} 不在允许列表中。");
        }

        var ruleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in pack.Rules)
        {
            var prefix = string.IsNullOrWhiteSpace(rule.Id) ? "(无 id 规则)" : rule.Id;

            if (string.IsNullOrWhiteSpace(rule.Id))
            {
                result.Errors.Add("存在缺少 id 的规则。");
            }
            else if (!ruleIds.Add(rule.Id))
            {
                result.Errors.Add($"{prefix}: 规则 id 重复。");
            }

            if (string.IsNullOrWhiteSpace(rule.ApplicationId))
            {
                result.Errors.Add($"{prefix}: 缺少 applicationId。");
            }

            if (string.IsNullOrWhiteSpace(rule.ApplicationName))
            {
                result.Errors.Add($"{prefix}: 缺少 applicationName。");
            }

            if (rule.Match.PathPatterns.Count == 0
                && rule.Match.DirectorySignatures.Count == 0
                && rule.Match.RegistryKeys.Count == 0)
            {
                result.Errors.Add($"{prefix}: 没有任何匹配条件。");
            }

            foreach (var pattern in rule.Match.PathPatterns)
            {
                ValidatePathPattern(prefix, pattern, result);
            }

            foreach (var signature in rule.Match.DirectorySignatures)
            {
                ValidatePlainText(prefix, signature, "目录签名", result);
            }

            foreach (var key in rule.Match.RegistryKeys)
            {
                ValidateRegistryKey(prefix, key, result);
            }

            if (rule.Classification.ContentType == ContentType.Unknown)
            {
                result.Warnings.Add($"{prefix}: 分类为 Unknown，不会产生迁移建议。");
            }
        }

        return result;
    }

    private static void ValidatePathPattern(string ruleId, string pattern, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            result.Errors.Add($"{ruleId}: 路径模式为空。");
            return;
        }

        if (pattern.Contains("..", StringComparison.Ordinal))
        {
            result.Errors.Add($"{ruleId}: 路径模式不能包含 ..：{pattern}");
        }

        if (pattern.StartsWith("\\\\", StringComparison.Ordinal))
        {
            result.Errors.Add($"{ruleId}: 路径模式不能是 UNC 路径：{pattern}");
        }

        if (pattern.Length >= 2 && char.IsLetter(pattern[0]) && pattern[1] == ':')
        {
            result.Errors.Add($"{ruleId}: 路径模式不能硬编码盘符：{pattern}");
        }

        var variables = PathVariables.VariablesIn(pattern).ToList();
        if (variables.Count == 0)
        {
            result.Errors.Add($"{ruleId}: 路径模式必须使用变量开头：{pattern}");
        }

        if (variables.Count > 1)
        {
            result.Errors.Add($"{ruleId}: 路径模式只能包含一个变量：{pattern}");
        }

        if (!pattern.StartsWith('%'))
        {
            result.Errors.Add($"{ruleId}: 路径模式必须以变量开头：{pattern}");
        }

        foreach (var variable in variables)
        {
            if (!PathVariables.Allowed.Contains(variable))
            {
                result.Errors.Add($"{ruleId}: 不支持的路径变量 %{variable}%");
            }
        }

        if (pattern.Contains('*') && !pattern.EndsWith("\\*", StringComparison.Ordinal))
        {
            result.Errors.Add($"{ruleId}: 通配符只允许出现在末尾（\\*）：{pattern}");
        }

        ValidatePlainText(ruleId, pattern, "路径", result);
    }

    private static void ValidateRegistryKey(string ruleId, string key, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            result.Errors.Add($"{ruleId}: 注册表项为空。");
            return;
        }

        if (!key.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase)
            && !key.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase)
            && !key.StartsWith("HKCR\\", StringComparison.OrdinalIgnoreCase))
        {
            result.Errors.Add($"{ruleId}: 注册表项必须以 HKLM\\、HKCU\\ 或 HKCR\\ 开头：{key}");
        }

        ValidatePlainText(ruleId, key, "注册表项", result);
    }

    private static void ValidatePlainText(string ruleId, string text, string field, ValidationResult result)
    {
        var extensionMatch = DangerousExtensionPattern.Match(text);
        if (extensionMatch.Success)
        {
            result.Errors.Add($"{ruleId}: {field} 包含可执行文件/脚本扩展名 {extensionMatch.Value.Trim()}：{text}");
        }

        foreach (var token in DangerousTokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                result.Errors.Add($"{ruleId}: {field} 包含命令调用 {token}：{text}");
            }
        }

        if (text.Contains('|', StringComparison.Ordinal) || text.Contains('>', StringComparison.Ordinal))
        {
            result.Errors.Add($"{ruleId}: {field} 包含命令管道字符：{text}");
        }
    }
}
