using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Core.Rules;

namespace SdzDiskHelm.Windows.Identification;

/// <summary>
/// 规则未命中时的第二层识别（设计文档 §7.2 / §8）：按目录位置、目录内容签名、
/// 可执行文件版本信息和已安装应用做离线推断。只读取文件名与 exe 元数据，不读文件内容。
/// </summary>
public sealed class DirectoryDescriber
{
    private static readonly string[] BrowserMarkers =
    {
        "History", "Cookies", "Bookmarks", "Login Data", "Web Data", "Preferences", "Favicons", "Top Sites",
    };

    private static readonly string[] ProjectMarkers = { ".git", "package.json", ".vs", ".idea" };

    private static readonly string[] ProjectExtensions = { ".sln", ".csproj", ".uproject", ".slnx" };

    private static readonly string[] GameMarkers = { "steamapps", "UnityPlayer.dll", "UE4Game.exe", "UE5Game.exe" };

    private const int MaxEntries = 160;

    private static readonly HashSet<string> CacheNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Cache2", "GPUCache", "Code Cache", "ShaderCache", "CachedData", "Service Worker",
        "blob_storage", "Local Storage", "Session Storage", "IndexedDB", "GPU Cache", "CacheStorage",
        "Crashpad", "logs", "Logs", "CrashDumps", "tmp",
    };

    private readonly IReadOnlyDictionary<string, string> _variables;

    public DirectoryDescriber(IReadOnlyDictionary<string, string> variables)
    {
        _variables = variables;
    }

    public sealed class Result
    {
        public string ApplicationId { get; init; } = "";
        public string ApplicationName { get; init; } = "";
        public ContentType ContentType { get; init; } = ContentType.Unknown;
        public Confidence Confidence { get; init; } = Confidence.Possible;
        public string Purpose { get; init; } = "";
        public string Evidence { get; init; } = "";
        public bool Regenerable { get; init; }
        public Sensitivity Sensitivity { get; init; } = Sensitivity.Medium;
        public bool Migratable { get; init; } = true;
    }

    public Result? Describe(DirectoryObservation observation, IReadOnlyList<ApplicationInfo> installedApps)
    {
        try
        {
            return DescribeCore(observation, installedApps);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private Result? DescribeCore(DirectoryObservation observation, IReadOnlyList<ApplicationInfo> installed)
    {
        var path = observation.Path.TrimEnd('\\');
        var folder = System.IO.Path.GetFileName(path);
        if (folder.Length == 0)
        {
            return null;
        }

        var entries = ListEntries(path);

        var exe = FindExecutableInfo(path);
        if (exe is not null)
        {
            var product = FirstNonEmpty(exe.ProductName, exe.FileDescription, folder);
            return new Result
            {
                ApplicationName = product,
                ContentType = ContentType.Application,
                Confidence = Confidence.Probable,
                Purpose = "应用安装目录（目录内含可执行文件）",
                Evidence = $"目录内可执行文件：{product}" +
                           (string.IsNullOrWhiteSpace(exe.CompanyName) ? "" : $"（{exe.CompanyName}）"),
                Sensitivity = Sensitivity.Low,
            };
        }

        if (HasAny(entries, BrowserMarkers))
        {
            return new Result
            {
                ApplicationName = folder,
                ContentType = ContentType.UserData,
                Confidence = Confidence.Probable,
                Purpose = "浏览器用户数据（历史、Cookie、书签等）",
                Evidence = "目录内含 History / Cookies / Bookmarks 等浏览器数据文件",
                Sensitivity = Sensitivity.Medium,
            };
        }

        if (HasAny(entries, ProjectMarkers) || entries.Any(e => ProjectExtensions.Any(ext =>
                e.EndsWith(ext, StringComparison.OrdinalIgnoreCase))))
        {
            return new Result
            {
                ApplicationName = folder,
                ContentType = ContentType.Project,
                Confidence = Confidence.Probable,
                Purpose = "代码或工程目录",
                Evidence = "目录内含 .git / package.json / 解决方案文件等项目标志",
                Sensitivity = Sensitivity.Medium,
            };
        }

        if (HasAny(entries, GameMarkers) || entries.Any(e => e.EndsWith(".pak", StringComparison.OrdinalIgnoreCase)))
        {
            return new Result
            {
                ApplicationName = folder,
                ContentType = ContentType.Game,
                Confidence = Confidence.Probable,
                Purpose = "游戏或游戏资源目录",
                Evidence = "目录内含 .pak / steamapps / UnityPlayer 等游戏标志",
                Sensitivity = Sensitivity.Medium,
            };
        }

        if (entries.Count > 0 && entries.All(e => CacheNames.Contains(e)))
        {
            return new Result
            {
                ApplicationName = folder,
                ContentType = ContentType.Cache,
                Confidence = Confidence.Probable,
                Purpose = "缓存目录（可由应用重新生成）",
                Evidence = "目录内只有 Cache / GPUCache / logs 等缓存子项",
                Regenerable = true,
                Sensitivity = Sensitivity.Low,
            };
        }

        var installedMatch = MatchInstalled(folder, path, installed);
        if (installedMatch is not null)
        {
            return new Result
            {
                ApplicationId = installedMatch.Id,
                ApplicationName = installedMatch.DisplayName,
                ContentType = installedMatch.ContentType,
                Confidence = Confidence.Probable,
                Purpose = "与已安装应用对应的数据或安装目录",
                Evidence = $"与已安装应用匹配：{installedMatch.DisplayName}",
                Sensitivity = installedMatch.Sensitivity,
            };
        }

        return DescribeByLocation(path, folder);
    }

    private Result? DescribeByLocation(string path, string folder)
    {
        var local = Var("LOCALAPPDATA");
        var roaming = Var("APPDATA");
        var profile = Var("USERPROFILE");

        if (local.Length > 0)
        {
            var programs = System.IO.Path.Combine(local, "Programs");
            if (string.Equals(path, programs, StringComparison.OrdinalIgnoreCase))
            {
                return new Result
                {
                    ApplicationName = "用户级程序安装目录",
                    ContentType = ContentType.Application,
                    Confidence = Confidence.Possible,
                    Purpose = "用户级应用安装目录（容器，通常由安装器写入）",
                    Evidence = "位于 AppData\\Local\\Programs",
                    Sensitivity = Sensitivity.Low,
                };
            }

            if (PathVariables.IsSameOrUnder(path, programs))
            {
                return new Result
                {
                    ApplicationName = folder,
                    ContentType = ContentType.Application,
                    Confidence = Confidence.Possible,
                    Purpose = "用户级应用安装目录（按目录名推断）",
                    Evidence = "位于 AppData\\Local\\Programs 下",
                    Sensitivity = Sensitivity.Low,
                };
            }

            if (PathVariables.IsSameOrUnder(path, local))
            {
                return AppDataGuess(folder, "AppData\\Local");
            }
        }

        if (roaming.Length > 0 && PathVariables.IsSameOrUnder(path, roaming))
        {
            return AppDataGuess(folder, "AppData\\Roaming");
        }

        if (profile.Length > 0)
        {
            var documents = System.IO.Path.Combine(profile, "Documents");
            if (PathVariables.IsSameOrUnder(path, documents))
            {
                return new Result
                {
                    ApplicationName = folder,
                    ContentType = ContentType.UserData,
                    Confidence = Confidence.Possible,
                    Purpose = "文档目录中的用户数据（按位置推断）",
                    Evidence = "位于用户文档目录下",
                    Sensitivity = Sensitivity.Medium,
                };
            }
        }

        return null;
    }

    private static Result AppDataGuess(string folder, string root) => new()
    {
        ApplicationName = folder,
        ContentType = ContentType.UserData,
        Confidence = Confidence.Possible,
        Purpose = "应用数据或缓存（按目录位置推断，建议确认归属）",
        Evidence = $"位于 {root}\\{folder}",
        Sensitivity = Sensitivity.Medium,
    };

    private ApplicationInfo? MatchInstalled(string folder, string path, IReadOnlyList<ApplicationInfo> installed)
    {
        if (installed.Count == 0 || folder.Length < 3)
        {
            return null;
        }

        var key = Normalize(folder);
        if (key.Length < 3)
        {
            return null;
        }

        ApplicationInfo? best = null;
        var bestScore = 0;

        foreach (var app in installed)
        {
            if (app.InstallLocation.Length > 0 && PathVariables.IsSameOrUnder(path, app.InstallLocation))
            {
                return app;
            }

            var nameKey = Normalize(app.DisplayName);
            if (nameKey.Length < 3)
            {
                continue;
            }

            var score = 0;
            if (string.Equals(nameKey, key, StringComparison.Ordinal))
            {
                score = 3;
            }
            else if (nameKey.StartsWith(key, StringComparison.Ordinal) || key.StartsWith(nameKey, StringComparison.Ordinal))
            {
                score = key.Length >= 4 ? 2 : 0;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = app;
            }
        }

        return best;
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

    private List<string> ListEntries(string path)
    {
        var names = new List<string>();
        try
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                AttributesToSkip = 0,
            };

            foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", options))
            {
                names.Add(System.IO.Path.GetFileName(entry));
                if (names.Count >= MaxEntries)
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 读取失败时按“无签名”处理。
        }

        return names;
    }

    private ExecutableInfo? FindExecutableInfo(string path)
    {
        try
        {
            var files = Directory
                .EnumerateFiles(path, "*.exe", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 })
                .Take(3);

            foreach (var file in files)
            {
                try
                {
                    var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(file);
                    var product = version.ProductName?.Trim() ?? "";
                    var company = version.CompanyName?.Trim() ?? "";
                    var description = version.FileDescription?.Trim() ?? "";

                    if (product.Length == 0 && company.Length == 0 && description.Length == 0)
                    {
                        continue;
                    }

                    return new ExecutableInfo(product, company, description);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 单个文件读不到就跳过。
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 目录不可读时不提供 exe 证据。
        }

        return null;
    }

    private static bool HasAny(IReadOnlyCollection<string> entries, IEnumerable<string> markers) =>
        entries.Any(e => markers.Any(m => string.Equals(e, m, StringComparison.OrdinalIgnoreCase)));

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";

    private string Var(string name) =>
        _variables.TryGetValue(name, out var value) ? value.TrimEnd('\\') : "";

    private sealed record ExecutableInfo(string ProductName, string CompanyName, string FileDescription);
}
