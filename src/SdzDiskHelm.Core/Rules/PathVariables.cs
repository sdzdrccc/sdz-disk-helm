using System.Text.RegularExpressions;

namespace SdzDiskHelm.Core.Rules;

/// <summary>规则路径变量展开与合法性校验（设计文档 §9.2 / §9.3）。</summary>
public static class PathVariables
{
    private static readonly HashSet<string> AllowedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "LOCALAPPDATA",
        "APPDATA",
        "PROGRAMDATA",
        "USERPROFILE",
        "PUBLIC",
        "PROGRAMFILES",
        "PROGRAMFILES(X86)",
        "WINDIR",
        "SYSTEMROOT",
        "TEMP",
        "TMP",
    };

    private static readonly Regex VariablePattern = new(@"%([^%]+)%", RegexOptions.Compiled);

    public static IReadOnlySet<string> Allowed => AllowedNames;

    /// <summary>取路径模式中的全部变量名。</summary>
    public static IEnumerable<string> VariablesIn(string pattern) =>
        VariablePattern.Matches(pattern).Select(m => m.Groups[1].Value);

    /// <summary>展开变量；任一变量缺失返回 false。</summary>
    public static bool TryExpand(
        string pattern,
        IReadOnlyDictionary<string, string> variables,
        out string expanded,
        out string error)
    {
        expanded = "";
        error = "";

        foreach (Match match in VariablePattern.Matches(pattern))
        {
            var name = match.Groups[1].Value;
            if (!AllowedNames.Contains(name))
            {
                error = $"不支持的路径变量 %{name}%";
                return false;
            }

            var key = variables.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
            if (key is null || string.IsNullOrEmpty(variables[key]))
            {
                error = $"路径变量 %{name}% 在本机不可用";
                return false;
            }
        }

        expanded = VariablePattern.Replace(pattern, match =>
        {
            var key = variables.Keys.FirstOrDefault(k =>
                string.Equals(k, match.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
            return key is null ? match.Value : variables[key];
        });

        if (expanded.Contains('%'))
        {
            error = "路径展开后仍包含未解析变量";
            return false;
        }

        return true;
    }

    public static string Normalize(string path)
    {
        var trimmed = path.Trim();
        if (trimmed.Length == 0)
        {
            return trimmed;
        }

        return trimmed.Length > 3 && trimmed.EndsWith('\\') ? trimmed.TrimEnd('\\') : trimmed;
    }

    public static bool IsSameOrUnder(string path, string root)
    {
        var p = Normalize(path);
        var r = Normalize(root);
        if (r.Length == 0)
        {
            return false;
        }

        return string.Equals(p, r, StringComparison.OrdinalIgnoreCase)
               || p.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public static int Depth(string path)
    {
        var normalized = Normalize(path);
        return normalized.Count(c => c == '\\');
    }
}
