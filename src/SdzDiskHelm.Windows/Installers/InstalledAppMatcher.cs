using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Installers;

/// <summary>本机已安装记录里与某个安装包对应的一条匹配。</summary>
public sealed record InstalledAppMatch(ApplicationInfo App, int Score, string Reason);

/// <summary>
/// 把安装包和卸载注册表里的已安装应用对上：先比对包内产名，再比对文件名（去掉 setup/x64/版本号等噪声）。
/// 只读内存数据，不修改注册表。
/// </summary>
public static class InstalledAppMatcher
{
    private static readonly string[] SuffixNoise =
    {
        "usersetup", "setup", "installer", "install", "x64", "x86", "win32", "win64",
        "portable", "online", "web", "full", "update",
    };

    /// <summary>
    /// 在已安装应用里找最可能对应这个安装包的一条；找不到返回 null。
    /// </summary>
    public static InstalledAppMatch? Find(
        string installerPath,
        string productName,
        IEnumerable<ApplicationInfo> apps)
    {
        var product = NormalizeProduct(productName);
        var stem = NormalizeStem(Path.GetFileNameWithoutExtension(installerPath));

        InstalledAppMatch? best = null;

        foreach (var app in apps)
        {
            var display = Normalize(app.DisplayName);
            if (display.Length < 3 || IsNoise(display))
            {
                continue;
            }

            var (score, reason) = Score(display, product, stem);
            if (score < 70)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(app.InstallLocation) && Directory.Exists(app.InstallLocation))
            {
                score += 5;
            }

            if (best is null || score > best.Score)
            {
                best = new InstalledAppMatch(app, score, reason);
            }
        }

        return best;
    }

    private static (int Score, string Reason) Score(string display, string product, string stem)
    {
        if (product.Length >= 3)
        {
            if (display == product)
            {
                return (100, "产名完全一致");
            }

            if (product.Length >= 4 && display.Contains(product, StringComparison.Ordinal))
            {
                return (85, "产名包含");
            }

            if (display.Length >= 4 && product.Contains(display, StringComparison.Ordinal))
            {
                return (75, "产名互相包含");
            }
        }

        if (stem.Length >= 3)
        {
            if (display == stem)
            {
                return (90, "文件名一致");
            }

            if (stem.Length >= 4 && display.Contains(stem, StringComparison.Ordinal))
            {
                return (72, "文件名包含");
            }

            if (display.Length >= 4 && stem.Contains(display, StringComparison.Ordinal))
            {
                return (70, "文件名互相包含");
            }
        }

        return (0, "");
    }

    private static string NormalizeProduct(string productName)
    {
        var value = Normalize(productName);
        if (value.Contains("nullsoft", StringComparison.Ordinal)
            || value.Contains("innosetup", StringComparison.Ordinal)
            || value is "setup" or "installer" or "install")
        {
            return "";
        }

        return value;
    }

    private static string NormalizeStem(string fileName)
    {
        var value = Normalize(fileName);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var noise in SuffixNoise)
            {
                if (value.EndsWith(noise, StringComparison.Ordinal) && value.Length > noise.Length)
                {
                    value = value[..^noise.Length];
                    changed = true;
                }
            }

            var end = value.Length;
            while (end > 0 && char.IsDigit(value[end - 1]))
            {
                end--;
            }

            if (end > 0 && end < value.Length)
            {
                value = value[..end];
                changed = true;
            }
        }

        return IsNoise(value) ? "" : value;
    }

    private static string Normalize(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
        }

        return builder.ToString();
    }

    private static bool IsNoise(string value) =>
        value is "setup" or "installer" or "install" or "app" or "update" or "installerx64"
            or "installerx86" or "program" or "client";
}
