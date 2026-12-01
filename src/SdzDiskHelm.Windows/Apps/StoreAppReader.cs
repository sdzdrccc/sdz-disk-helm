using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SdzDiskHelm.Core.Apps;

namespace SdzDiskHelm.Windows.Apps;

/// <summary>
/// 读取 Microsoft Store / 系统自带的 UWP 应用（Appx/MSIX）。
/// 注册表包仓库分不出「用户可见的应用」，会混进大量 Shell 内部组件，
/// 所以这里用 Get-AppxPackage 取官方 SignatureKind，再按清单判断有没有开始菜单入口。
/// </summary>
public sealed class StoreAppReader
{
    private const string Script = """
        [Console]::OutputEncoding=[System.Text.Encoding]::UTF8;
        Get-AppxPackage |
          Where-Object { -not $_.IsFramework -and $_.SignatureKind -in @('System','Store') } |
          Select-Object Name,
            @{N='Version'; E={ $_.Version.ToString() }},
            InstallLocation,
            @{N='SignatureKind'; E={ $_.SignatureKind.ToString() }},
            PublisherDisplayName |
          ConvertTo-Json -Compress
        """;

    /// <summary>系统内部组件：没有给用户用的入口，列表里不出现。</summary>
    private static readonly string[] ComponentHints =
    {
        "Client.CBS", "Client.Core", "Client.OOBE", "Client.Photon", "OOBE", "Lock App",
        "Text Service", "Broker", "AppRep", "Dialog", "Picker", "Eject", "Capture",
        "Print", "Shell", "HAL", "Extension", "Share", "Context Menu", "App Ext",
        "Speech", "Handwriting", "Credential", "Wallet", "Convert", "VCLibs", "NET.Native",
        "UI.Xaml", "WinUI", "Package Manager Source", "Web Experience",
        "immersivecontrolpanel",
    };

    /// <summary>厂商自带的 MSIX 包不算预装（这些包的发布者字段常为空，按包名与显示名过滤）。</summary>
    private static readonly string[] VendorHints =
    {
        "ASUS", "ASUSTeK", "Realtek", "vivo", "Dell", "Lenovo", "HP Inc", "Acer", "MSI",
        "Armoury", "Aura", "ROG", "NVIDIA",
    };

    /// <summary>
    /// LTSC 2024 里也有的应用：卸载它们会丢功能，不算“可精简”。
    /// 计算器、记事本、画图是经典版；安全中心、Store、Edge、终端属于系统必需。
    /// </summary>
    private static readonly string[] KeepHints =
    {
        "Windows Calculator", "Windows Notepad", "Paint", "MSPaint",
        "Sec Health UI", "Microsoft Store", "Microsoft Edge", "Windows Terminal",
        "Snipping Tool", "Screen Sketch",
    };

    public IReadOnlyList<InstalledApp> Read(List<string> warnings)
    {
        var apps = new List<InstalledApp>();
        string json;
        try
        {
            json = RunPowerShell(Script);
        }
        catch (Exception ex)
        {
            warnings.Add($"读取 Store 应用失败：{ex.Message}");
            return apps;
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            return apps;
        }

        List<AppxPackage> packages;
        try
        {
            packages = json.TrimStart().StartsWith('[')
                ? JsonSerializer.Deserialize<List<AppxPackage>>(json, JsonOptions) ?? new List<AppxPackage>()
                : new List<AppxPackage> { JsonSerializer.Deserialize<AppxPackage>(json, JsonOptions)! };
        }
        catch (JsonException ex)
        {
            warnings.Add($"解析 Store 应用失败：{ex.Message}");
            return apps;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in packages)
        {
            if (string.IsNullOrWhiteSpace(package.Name) || !seen.Add(package.Name))
            {
                continue;
            }

            var haystack = package.Name + " " + (package.PublisherDisplayName ?? "");
            if (ComponentHints.Any(hint => haystack.Contains(hint, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var manifest = ReadManifest(package.InstallLocation);
            if (manifest is null)
            {
                // 清单里没有可显示的入口（AppListEntry=none），不是用户能打开的应用。
                continue;
            }

            var display = manifest.Display;

            // 厂商包（Armoury Crate、AURA Creator、NVIDIA 控制面板）发布者字段常为空，用包名与显示名一起判。
            var vendorTarget = haystack + " " + display;
            if (VendorHints.Any(hint => vendorTarget.Contains(hint, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            // 微软的系统应用现在也走 Store 分发更新，SignatureKind 普遍是 Store，
            // 分不出“系统自带”。改看发布者与包名前缀：微软发的才算自带。
            var isMicrosoft = (package.PublisherDisplayName ?? "").Contains("Microsoft", StringComparison.OrdinalIgnoreCase)
                || package.Name.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)
                || package.Name.StartsWith("Windows.", StringComparison.OrdinalIgnoreCase);

            var friendly = FriendlyName(package.Name);
            // 清单里的显示名多是 ms-resource 资源引用，读不到中文；
            // 只要映射表里有就用中文名，保证自带应用一眼能看懂。
            var name = StoreAppNames.TryGet(package.Name, out var chinese)
                ? chinese
                : display.Length > 0 ? display : friendly;

            apps.Add(new InstalledApp
            {
                Id = "store:" + package.Name,
                Name = name,
                Source = AppSource.Store,
                Version = package.Version ?? "",
                Publisher = package.PublisherDisplayName ?? "",
                InstallLocation = package.InstallLocation ?? "",
                IconPath = manifest.Logo,
                SizeBytes = 0,
                IsAllUsers = isMicrosoft,
                // 只有微软自带才谈得上“多余”；用户从商店装的不标。
                IsTrimCandidate = isMicrosoft
                    && !KeepHints.Any(hint =>
                        display.Contains(hint, StringComparison.OrdinalIgnoreCase)
                        || friendly.Contains(hint, StringComparison.OrdinalIgnoreCase)),
            });
        }

        return apps;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private sealed record ManifestInfo(string Display, string Logo);

    /// <summary>
    /// 返回 null 表示这个包没有开始菜单入口。Display 为空串表示是资源引用，交给包名兜底。
    /// </summary>
    private static ManifestInfo? ReadManifest(string? installLocation)
    {
        if (string.IsNullOrWhiteSpace(installLocation))
        {
            return null;
        }

        var path = Path.Combine(installLocation, "AppxManifest.xml");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var doc = XDocument.Load(path);
            var root = doc.Root;
            if (root is null)
            {
                return null;
            }

            var ns = root.GetDefaultNamespace();
            XNamespace uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
            XNamespace desktop = "http://schemas.microsoft.com/appx/manifest/desktop/windows10";

            var application = root.Element(ns + "Applications")?.Elements(ns + "Application").FirstOrDefault();
            if (application is null)
            {
                return null;
            }

            var visual = application.Element(uap + "VisualElements")
                ?? application.Element(desktop + "VisualElements");
            if (visual is null)
            {
                return null;
            }

            if (string.Equals(visual.Attribute("AppListEntry")?.Value, "none", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var display = visual.Attribute("DisplayName")?.Value?.Trim() ?? "";
            if (display.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
            {
                display = "";
            }

            var logo = ResolveLogo(installLocation, visual.Attribute("Square44x44Logo")?.Value);
            return new ManifestInfo(display, logo);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 把清单里的 Square44x44Logo 解析成真实文件。清单写的是基名，
    /// 实际文件常带 scale-100 / targetsize-44 这类变体后缀，找不到基名就按前缀搜一个。
    /// </summary>
    private static string ResolveLogo(string installLocation, string? logoAttribute)
    {
        if (string.IsNullOrWhiteSpace(logoAttribute))
        {
            return "";
        }

        var direct = Path.Combine(installLocation, logoAttribute.Replace('/', '\\'));
        if (File.Exists(direct))
        {
            return direct;
        }

        try
        {
            var directory = Path.GetDirectoryName(direct);
            var stem = Path.GetFileNameWithoutExtension(direct);
            if (directory is not null && Directory.Exists(directory) && stem.Length > 0)
            {
                return Directory.EnumerateFiles(directory, stem + "*")
                    .Where(file => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(file => file.Length)
                    .FirstOrDefault() ?? "";
            }
        }
        catch (Exception)
        {
            // WindowsApps 目录可能无读取权限，退回占位图标。
        }

        return "";
    }

    /// <summary>Microsoft.WindowsCalculator → Windows Calculator；Windows.Photos → Windows Photos。</summary>
    private static string FriendlyName(string name)
    {
        var shortName = name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)
            ? name["Microsoft.".Length..]
            : name;
        shortName = shortName.Replace('.', ' ');
        return Regex.Replace(shortName, "(?<=[a-z0-9])(?=[A-Z])", " ");
    }

    private static string RunPowerShell(string script)
    {
        // 用 EncodedCommand 传脚本：多行脚本走 -Command 容易被引号与换行解析坏，进而卡住等输入。
        // 只重定向 stdout；stderr 重定向却不读会撑满缓冲导致死锁。
        var info = new ProcessStartInfo("powershell.exe")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        info.ArgumentList.Add("-NoProfile");
        info.ArgumentList.Add("-NonInteractive");
        info.ArgumentList.Add("-EncodedCommand");
        info.ArgumentList.Add(Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(script)));

        using var process = Process.Start(info);
        if (process is null)
        {
            return "";
        }

        // 两个流都要读：只读 stdout 时 stderr 会撑满缓冲把子进程卡死；不读 stderr 又会把 CLIXML 打到控制台。
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        if (!Task.WaitAll(new Task[] { outputTask, errorTask }, 30000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception)
            {
                // 进程已退出时忽略。
            }

            return "";
        }

        process.WaitForExit(5000);
        return outputTask.Result;
    }

    private sealed class AppxPackage
    {
        public string? Name { get; set; }
        public string? Version { get; set; }
        public string? InstallLocation { get; set; }
        public string? SignatureKind { get; set; }
        public string? PublisherDisplayName { get; set; }
    }
}
