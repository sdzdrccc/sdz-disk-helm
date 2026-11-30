using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SdzDiskHelm.Windows.Defaults;

/// <summary>一条“默认位置”检测结果：Windows 已知文件夹、浏览器下载目录或游戏库。</summary>
public sealed class DefaultLocationItem
{
    public string Category { get; init; } = "";
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Hint { get; init; } = "";
    public bool Exists { get; init; }
    public bool IsOnSystemDrive { get; init; }
}

/// <summary>
/// 只读探测本机“默认写 C 盘”的位置（设计文档 §3.1 新电脑场景的指引数据）：
/// Windows 已知文件夹、Edge/Chrome 的下载目录、Steam 库目录。不修改任何设置。
/// </summary>
public sealed class DefaultLocationProbe
{
    private static readonly string SystemDrive =
        (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:").TrimEnd(':');

    public IReadOnlyList<DefaultLocationItem> Probe()
    {
        var items = new List<DefaultLocationItem>();
        items.AddRange(ReadKnownFolders());
        items.AddRange(ReadBrowserDownload("Microsoft Edge", Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "Edge", "User Data", "Default", "Preferences"), "设置 → 下载 → 位置"));
        items.AddRange(ReadBrowserDownload("Google Chrome", Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google", "Chrome", "User Data", "Default", "Preferences"), "设置 → 下载内容 → 位置"));
        items.AddRange(ReadSteamLibraries());
        return items;
    }

    private static IEnumerable<DefaultLocationItem> ReadKnownFolders()
    {
        var folders = new (string Name, string Key)[]
        {
            ("桌面", "Desktop"),
            ("下载", "{374DE290-123F-4565-9164-39C4925E467B}"),
            ("文档", "Personal"),
            ("图片", "My Pictures"),
            ("视频", "My Video"),
            ("音乐", "My Music"),
        };

        foreach (var (name, key) in folders)
        {
            var path = ReadShellFolder(key);
            yield return Build("系统文件夹", name, path, "右键该文件夹 → 属性 → 位置 → 移动");
        }
    }

    private static string ReadShellFolder(string key)
    {
        try
        {
            using var registry = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            var raw = registry?.GetValue(key) as string;
            return string.IsNullOrWhiteSpace(raw) ? "" : Environment.ExpandEnvironmentVariables(raw);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private static IEnumerable<DefaultLocationItem> ReadBrowserDownload(string browser, string preferencesPath, string hint)
    {
        if (!File.Exists(preferencesPath))
        {
            yield break;
        }

        string path = "";
        try
        {
            using var stream = File.OpenRead(preferencesPath);
            using var document = JsonDocument.Parse(stream);
            if (document.RootElement.TryGetProperty("download", out var download)
                && download.TryGetProperty("default_directory", out var directory))
            {
                path = directory.GetString() ?? "";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            yield break;
        }

        if (path.Length == 0)
        {
            yield break;
        }

        yield return Build("浏览器", $"{browser} 下载目录", path, hint);
    }

    private static IEnumerable<DefaultLocationItem> ReadSteamLibraries()
    {
        string installPath;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            installPath = key?.GetValue("SteamPath") as string ?? "";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            yield break;
        }

        if (installPath.Length == 0)
        {
            yield break;
        }

        installPath = installPath.Replace('/', '\\');
        var libraryFile = Path.Combine(installPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(libraryFile))
        {
            yield break;
        }

        string[] libraries;
        try
        {
            libraries = Regex
                .Matches(File.ReadAllText(libraryFile), "\"path\"\\s+\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\"))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        for (var i = 0; i < libraries.Length; i++)
        {
            yield return Build("游戏平台", $"Steam 库 {i + 1}", libraries[i], "Steam → 设置 → 存储空间 → 添加库文件夹");
        }
    }

    private static DefaultLocationItem Build(string category, string name, string path, string hint)
    {
        var exists = path.Length > 0 && Directory.Exists(path);
        var onSystem = path.Length > 0
            && path.Length >= 2
            && char.ToUpperInvariant(path[0]).ToString() == SystemDrive;
        return new DefaultLocationItem
        {
            Category = category,
            Name = name,
            Path = path,
            Hint = hint,
            Exists = exists,
            IsOnSystemDrive = onSystem,
        };
    }
}
