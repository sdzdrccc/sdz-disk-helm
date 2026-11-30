using System.Text;
using System.Text.RegularExpressions;

namespace SdzDiskHelm.Windows.Installers;

/// <summary>安装时能否换盘：界面可选 / 只能命令行 / 不能 / 不确定。</summary>
public enum DriveChoice
{
    Unknown,
    GuiSelectable,
    CommandLineOnly,
    NotChangeable,
}

/// <summary>安装包安装位置分析结果（只读，不执行安装包）。</summary>
public sealed record InstallerAnalysis
{
    public string FilePath { get; init; } = "";
    public string Kind { get; init; } = "";
    /// <summary>包内记录的产名（用于和本机已安装记录匹配），读不到为空。</summary>
    public string ProductName { get; init; } = "";
    public string DefaultLocation { get; init; } = "";
    /// <summary>换盘方式：界面可选 / 只能命令行 / 不能 / 不确定。</summary>
    public DriveChoice Choice { get; init; } = DriveChoice.Unknown;

    /// <summary>改盘的具体方式：安装向导目录页、命令行参数，或“无法更改”。</summary>
    public string ChangeMethod { get; init; } = "";
    public string Detail { get; init; } = "";
    /// <summary>判定依据，逐条列出（界面按行展示，便于追溯）。</summary>
    public IReadOnlyList<string> Evidence { get; init; } = Array.Empty<string>();
    public bool Success { get; init; }
}

/// <summary>
/// 离线检查安装包会装到哪里：MSI 读取安装数据库属性，EXE 识别安装器类型与常见默认目录。
/// 只读文件，绝不执行安装包。
/// </summary>
public sealed class InstallerInspector
{
    public static bool IsInstallerFile(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension is ".exe" or ".msi" or ".msix" or ".appx";
    }

    public InstallerAnalysis Inspect(string path)
    {
        if (!File.Exists(path))
        {
            return new InstallerAnalysis { FilePath = path, Detail = "文件不存在。", Success = false };
        }

        var analysis = InspectCore(path);
        if (analysis.Success && analysis.ProductName.Length == 0)
        {
            analysis = analysis with { ProductName = ReadProductName(path) };
        }

        return analysis;
    }

    private static InstallerAnalysis InspectCore(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            return extension switch
            {
                ".msi" => InspectMsi(path),
                ".msix" or ".appx" => Classify("MSIX 安装包", "固定安装到 C:\\Program Files\\WindowsApps",
                    DriveChoice.NotChangeable, "无法更改：MSIX 由系统部署，目录固定。",
                    new[]
                    {
                        "包扩展名：.msix / .appx",
                        "MSIX 由系统部署，安装目录固定",
                    },
                    path),
                _ => InspectExecutable(path),
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new InstallerAnalysis { FilePath = path, Detail = "读取失败：" + ex.Message, Success = false };
        }
    }

    private static InstallerAnalysis InspectMsi(string path)
    {
        var installDir = "";
        var wixInstallDir = "";
        var namedDir = "";
        var rootDrive = "";
        var targetDir = "";
        var productName = "";
        var comRead = false;
        var sequenceDirDialog = false;
        var dirControls = new List<string>();

        try
        {
            var type = Type.GetTypeFromProgID("WindowsInstaller.Installer");
            if (type is not null)
            {
                dynamic installer = Activator.CreateInstance(type)!;
                dynamic? database = null;
                try
                {
                    database = installer.OpenDatabase(path, 0);
                    comRead = true;

                    installDir = ReadProperty(database, "INSTALLDIR");
                    wixInstallDir = ReadProperty(database, "WIXUI_INSTALLDIR");
                    if (wixInstallDir.Length > 0)
                    {
                        namedDir = ReadProperty(database, wixInstallDir);
                    }

                    rootDrive = ReadProperty(database, "ROOTDRIVE");
                    targetDir = ReadProperty(database, "TARGETDIR");
                    productName = ReadProperty(database, "ProductName");

                    // 目录控件必须挂在界面序列里才算“向导能选盘”：只带不显示的对话框不算。
                    List<string>? sequencedDialogs = ReadSequencedDialogs(database);
                    ReadDirControls(database, dirControls, sequencedDialogs);
                    sequenceDirDialog = sequencedDialogs is not null
                                        && sequencedDialogs.Any(IsDirectoryDialogName);
                }
                finally
                {
                    // 显式释放 COM，避免检查完仍独占 .msi 文件。
                    if (database is not null)
                    {
                        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(database);
                    }

                    System.Runtime.InteropServices.Marshal.FinalReleaseComObject(installer);
                }
            }
        }
        catch
        {
            // COM 不可用时退回通用判断。
        }

        // WiX 系安装包常见：目录页绑定的属性名放在 WIXUI_INSTALLDIR，
        // INSTALLDIR / INSTALLFOLDER 本身在建包时为空，安装时才由界面写入。
        var hasDirPage = wixInstallDir.Length > 0 || dirControls.Count > 0 || sequenceDirDialog;
        var location = installDir.Length > 0
            ? installDir
            : namedDir.Length > 0
                ? $"{wixInstallDir}={namedDir}"
                : rootDrive.Length > 0
                    ? $"由 ROOTDRIVE 决定（当前 {rootDrive}，安装器会按可用空间选择）"
                    : "由 MSI 内部目录表决定（默认通常是 C:\\Program Files）";

        var evidence = new List<string>();
        if (wixInstallDir.Length > 0)
        {
            evidence.Add($"WIXUI_INSTALLDIR={wixInstallDir}（界面目录页绑定的属性）");
        }

        if (installDir.Length > 0)
        {
            evidence.Add($"INSTALLDIR={installDir}");
        }
        else if (namedDir.Length > 0)
        {
            evidence.Add($"{wixInstallDir}={namedDir}");
        }

        if (dirControls.Count > 0)
        {
            evidence.Add("目录控件：" + string.Join("、", dirControls.Take(3))
                         + (dirControls.Count > 3 ? " 等" : ""));
        }
        else if (sequenceDirDialog)
        {
            evidence.Add("InstallUISequence 挂着目录相关对话框");
        }

        if (rootDrive.Length > 0)
        {
            evidence.Add($"ROOTDRIVE={rootDrive}（安装器按可用空间选根盘）");
        }

        if (targetDir.Length > 0)
        {
            evidence.Add($"TARGETDIR={targetDir}");
        }

        if (!comRead)
        {
            evidence.Add("安装数据库读取失败（Windows Installer COM 不可用）");
        }
        else if (!hasDirPage && installDir.Length == 0 && namedDir.Length == 0)
        {
            evidence.Add("安装数据库里没找到目录属性，也没找到目录页");
        }

        DriveChoice choice;
        string method;
        if (hasDirPage)
        {
            choice = DriveChoice.GuiSelectable;
            method = "安装界面里有目录页，安装时直接选 D 盘即可，不需要命令行";
        }
        else if (installDir.Length > 0 || namedDir.Length > 0)
        {
            choice = DriveChoice.CommandLineOnly;
            method = "安装界面里没找到目录页；需要用命令行 msiexec /i \"包.msi\" INSTALLDIR=\"D:\\路径\"";
        }
        else
        {
            choice = DriveChoice.Unknown;
            method = "没读到目录属性、也没找到目录页，只能安装时看向导有没有选择位置";
        }

        return Classify("MSI 安装包", location, choice, method, evidence, path) with { ProductName = productName };
    }

    /// <summary>读取 Property 表里的一项（失败返回空串）。</summary>
    private static string ReadProperty(object database, string name)
    {
        dynamic? view = null;
        try
        {
            dynamic db = database;
            view = db.OpenView($"SELECT `Value` FROM `Property` WHERE `Property`='{name}'");
            view.Execute();
            dynamic record = view.Fetch();
            return record is null ? "" : (string)record.StringData(1);
        }
        catch
        {
            return "";
        }
        finally
        {
            if (view is not null)
            {
                try { view.Close(); } catch { }
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(view);
            }
        }
    }

    /// <summary>收集 Control 表里的目录选择控件（PathEdit / DirectoryCombo / DirectoryList）。</summary>
    private static void ReadDirControls(object database, List<string> evidence, IReadOnlyCollection<string>? sequenced)
    {
        var sequencedSet = sequenced is null
            ? null
            : new HashSet<string>(sequenced, StringComparer.OrdinalIgnoreCase);
        var collected = new List<(string Dialog, string Text)>();
        dynamic? view = null;
        try
        {
            dynamic db = database;
            view = db.OpenView("SELECT `Dialog_`,`Control`,`Type` FROM `Control`");
            view.Execute();
            while (true)
            {
                dynamic record = view.Fetch();
                if (record is null)
                {
                    break;
                }

                var type = (string)record.StringData(3);
                if (type is not ("DirectoryCombo" or "DirectoryList" or "PathEdit"))
                {
                    continue;
                }

                var dialog = (string)record.StringData(1);
                if (sequencedSet is not null && !sequencedSet.Contains(dialog))
                {
                    continue;
                }

                collected.Add((dialog, $"{dialog}/{record.StringData(2)}（{type}）"));
            }

            // 目录页本身排在浏览页前面，依据更直观。
            foreach (var item in collected.OrderByDescending(c => IsDirectoryDialogName(c.Dialog)))
            {
                evidence.Add(item.Text);
            }
        }
        catch
        {
            // 没有 Control 表或读取失败时按无控件处理。
        }
        finally
        {
            if (view is not null)
            {
                try { view.Close(); } catch { }
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(view);
            }
        }
    }

    /// <summary>读界面序列里的对话框名；表读不到时返回 null（区别于“没有对话框”）。</summary>
    private static List<string>? ReadSequencedDialogs(object database)
    {
        dynamic? view = null;
        try
        {
            dynamic db = database;
            view = db.OpenView("SELECT `Dialog_` FROM `InstallUISequence`");
            view.Execute();
            var names = new List<string>();
            while (true)
            {
                dynamic record = view.Fetch();
                if (record is null)
                {
                    return names;
                }

                var name = (string)record.StringData(1);
                if (name.Length > 0)
                {
                    names.Add(name);
                }
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            if (view is not null)
            {
                try { view.Close(); } catch { }
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(view);
            }
        }
    }

    private static bool IsDirectoryDialogName(string name) =>
        name.Contains("InstallDir", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Destination", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Customize", StringComparison.OrdinalIgnoreCase);

    private static InstallerAnalysis InspectExecutable(string path)
    {
        var text = ReadHeadText(path, 8 * 1024 * 1024);

        var fileName = Path.GetFileName(path);
        var userSetupHint = fileName.Contains("UserSetup", StringComparison.OrdinalIgnoreCase)
                            || text.Contains("per-user install", StringComparison.OrdinalIgnoreCase);

        // 有真实 Inno setup header（CRC 校验通过）时优先按 Inno 判，避免包内捆绑的 NSIS 组件误判。
        var innoHeaderConfirmed = InnoHeaderProbe.HasSetupData(path);
        var isInno = innoHeaderConfirmed || text.Contains("Inno Setup", StringComparison.OrdinalIgnoreCase);

        // 自定义套壳安装器（Tauri/Rust 常见）：有目标目录命令和 /D= 支持。
        if (!isInno
            && text.Contains("get_default_install_path", StringComparison.OrdinalIgnoreCase)
            && text.Contains("targetDir", StringComparison.OrdinalIgnoreCase)
            && text.Contains("installDir", StringComparison.OrdinalIgnoreCase))
        {
            return Classify("自定义安装程序（Tauri/Rust）",
                "由安装界面决定（默认通常是 C:\\Program Files\\产品名）",
                DriveChoice.GuiSelectable,
                "自定义安装界面支持指定目标目录，安装时改到 D 盘即可；静默安装可用 /D=D:\\路径",
                new[]
                {
                    "命中安装路径相关命令：get_default_install_path / targetDir / installDir",
                    "支持 /D= 静默参数",
                },
                path);
        }

        var isNsis = !isInno
                     && (text.Contains("Nullsoft", StringComparison.OrdinalIgnoreCase)
                         || NsisHeaderReader.HasSignature(path));
        if (isNsis)
        {
            var level = ReadExecutionLevel(text);
            var kind = level.Equals("requireAdministrator", StringComparison.OrdinalIgnoreCase)
                ? "NSIS 安装器（机器级）"
                : level.Equals("asInvoker", StringComparison.OrdinalIgnoreCase)
                    ? "NSIS 安装器（用户级）"
                    : "NSIS 安装器";
            var location = level.Equals("requireAdministrator", StringComparison.OrdinalIgnoreCase)
                ? "默认 C:\\Program Files（由安装器决定产品子目录）"
                : "通常装到当前用户目录（C 盘下的 AppData 用户程序目录）";

            var pageTable = NsisHeaderReader.Read(path);
            if (pageTable.Found)
            {
                if (pageTable.HasDirectoryPage)
                {
                    return Classify(kind, location, DriveChoice.GuiSelectable,
                        "页面表里有标准“选择安装位置”页，安装时直接选 D 盘；静默安装用 /D=D:\\路径（最后一个参数）",
                        new[]
                        {
                            $"NSIS 页面表：{pageTable.PageCount} 页",
                            "含标准目录页（PWP_DIR）",
                        },
                        path);
                }

                if (pageTable.HasCustomPage)
                {
                    var xml = NsisFileExtractor.FindPathPickerXml(path);
                    if (xml.Found && xml.HasPathPicker)
                    {
                        return Classify(kind, location, DriveChoice.GuiSelectable,
                            "自定义安装界面里有安装路径输入/更改按钮，安装时把路径改到 D 盘即可；静默安装用 /D=D:\\路径",
                            new[]
                            {
                                $"NSIS 页面表：{pageTable.PageCount} 页，含自定义页",
                                $"自定义界面 {xml.FileName}：{xml.Evidence}",
                            },
                            path);
                    }

                    var labels = NsisFileExtractor.FindPathLabelsInHeader(path);
                    if (labels.Found)
                    {
                        return Classify(kind, location, DriveChoice.GuiSelectable,
                            "自定义安装界面里有安装路径文案/入口，安装时把路径改到 D 盘即可；静默安装用 /D=D:\\路径",
                            new[]
                            {
                                $"NSIS 页面表：{pageTable.PageCount} 页，含自定义页",
                                $"自定义界面路径文案：{labels.Evidence}",
                            },
                            path);
                    }

                    if (xml.Found)
                    {
                        return Classify(kind, location, DriveChoice.Unknown,
                            "自定义安装界面里没发现路径输入框，可能不能选盘；请向导里确认，静默可用 /D=D:\\路径 尝试",
                            new[]
                            {
                                $"NSIS 页面表：{pageTable.PageCount} 页，含自定义页",
                                $"自定义界面 {xml.FileName}：未发现路径输入框",
                            },
                            path);
                    }

                    return Classify(kind, location, DriveChoice.Unknown,
                        "安装器用的是自定义界面（不是标准目录页），可能带安装路径输入；" +
                        "请看向导里有没有“安装位置/更改/浏览”，有就直接选 D 盘；没有就用 /D=D:\\路径 尝试静默安装",
                        new[]
                        {
                            $"NSIS 页面表：{pageTable.PageCount} 页，只有自定义页",
                            "自定义界面未解出配置，无法确认路径控件",
                        },
                        path);
                }

                return Classify(kind, location, DriveChoice.CommandLineOnly,
                    "页面表里没有目录页，向导不能选盘；静默安装用 /D=D:\\路径（必须是最后一个参数）",
                    new[]
                    {
                        $"NSIS 页面表：{pageTable.PageCount} 页",
                        "无目录页（PWP_DIR 未命中）",
                    },
                    path);
            }

            return Classify(kind, location, DriveChoice.Unknown,
                "读不到 NSIS 页面表，无法确认向导里有没有目录页；请以安装向导为准，静默可用 /D=D:\\路径",
                new[]
                {
                    "命中 Nullsoft / NSIS 签名",
                    "页面表解析失败：" + (pageTable.Error.Length > 0 ? pageTable.Error : "未知原因"),
                },
                path);
        }

        if (isInno)
        {
            // Inno Setup 的 DisableDirPage 默认是 auto：只有检测到旧安装时才隐藏目录页，
            // 首次安装默认显示“选择目标位置”页（官方文档明确）。头能解析时以头里的取值为准。
            var innoLevel = ReadExecutionLevel(text);
            var kind = innoLevel.Equals("requireAdministrator", StringComparison.OrdinalIgnoreCase)
                ? "Inno Setup 安装器（机器级）"
                : innoLevel.Equals("asInvoker", StringComparison.OrdinalIgnoreCase)
                    ? "Inno Setup 安装器（用户级）"
                    : "Inno Setup 安装器";

            var header = InnoHeaderReader.Read(path);
            var location = "默认 {autopf}（通常是 C:\\Program Files）";
            if (header.Found
                && header.DefaultDirName.Length > 0
                && header.DefaultDirName != "?ERROR?")
            {
                location = $"DefaultDirName={header.DefaultDirName}";
            }

            var disableText = header.DisableDirPage switch
            {
                InnoDirPage.Yes => "yes",
                InnoDirPage.No => "no",
                InnoDirPage.Auto => "auto",
                _ => "未知",
            };
            var evidence = new List<string>();
            if (header.Found)
            {
                var versionText = header.Version.StartsWith("Inno Setup Setup Data", StringComparison.Ordinal)
                    ? header.Version["Inno Setup Setup Data".Length..].Trim()
                    : header.Version;
                evidence.Add($"Inno Setup 头解析成功：版本 {versionText}");
                evidence.Add($"DisableDirPage={disableText}");
            }
            else if (innoHeaderConfirmed)
            {
                evidence.Add("Inno Setup 头 CRC 校验通过");
                evidence.Add("头字段未解析（" + (header.Error.Length > 0 ? header.Error : "字段缺失") + "），按框架默认判断");
            }
            else
            {
                evidence.Add("命中 Inno Setup 文本特征（头未做 CRC 校验）");
            }

            if (header.Found && header.DisableDirPage == InnoDirPage.Yes)
            {
                return Classify(kind,
                    location,
                    DriveChoice.CommandLineOnly,
                    "脚本把目录页关掉了，向导里选不了盘；静默安装用 /VERYSILENT /SUPPRESSMSGBOXES /DIR=\"D:\\路径\"",
                    evidence, path);
            }

            var method = header.DisableDirPage switch
            {
                InnoDirPage.No =>
                    "头里读到 DisableDirPage=no：向导一定显示“选择目标位置”页，直接选 D 盘；静默安装用 /DIR= 指定",
                InnoDirPage.Auto =>
                    "头里读到 DisableDirPage=auto：首次安装显示目录页，检测到旧安装时隐藏并沿用上次目录；" +
                    "直接选 D 盘，没有目录页就用 /DIR=\"D:\\路径\"",
                _ =>
                    "Inno Setup 默认显示“选择目标位置”页（首次安装；作者可关闭，已装过时也可能沿用上次目录）；" +
                    "直接选 D 盘即可，没有目录页就用 /DIR=\"D:\\路径\" 指定",
            };

            return Classify(kind,
                location,
                DriveChoice.GuiSelectable,
                method,
                evidence, path);
        }

        if (userSetupHint)
        {
            return Classify("用户级安装包（UserSetup）",
                "通常装到当前用户 %LOCALAPPDATA%\\Programs（C 盘用户目录）",
                DriveChoice.Unknown,
                "用户级安装包，但没识别出安装器类型；向导里若有目录页可直接选 D 盘，静默可试 /D= 或 /DIR=",
                new[]
                {
                    "命中 UserSetup 文件名或 per-user install 文案",
                    "安装器类型未识别，无法读目录页配置",
                },
                path);
        }

        if (text.Contains("Squirrel", StringComparison.OrdinalIgnoreCase))
        {
            return Classify("Squirrel 安装器",
                "固定安装到当前用户 %LOCALAPPDATA%（C 盘）",
                DriveChoice.NotChangeable,
                "无法更改：路径由 Squirrel 框架固定，装到 C 盘用户目录。",
                new[]
                {
                    "命中 Squirrel 特征",
                    "Squirrel 框架把安装目录固定在用户目录",
                },
                path);
        }

        if (text.Contains("AppxManifest", StringComparison.OrdinalIgnoreCase)
            || text.Contains("WindowsAppRuntime", StringComparison.OrdinalIgnoreCase))
        {
            return Classify("MSIX / 应用包",
                "固定安装到 C:\\Program Files\\WindowsApps",
                DriveChoice.NotChangeable,
                "无法更改：MSIX 由系统部署，目录固定。",
                new[]
                {
                    "命中 AppxManifest / WindowsAppRuntime 特征",
                    "MSIX 由系统部署，安装目录固定",
                },
                path);
        }

        // InstallShield：目录页由安装脚本决定，脚本在压缩资源里，静态读不到 —— 保持不确定，给出可操作的验证建议。
        if (text.Contains("InstallShield", StringComparison.OrdinalIgnoreCase))
        {
            return Classify("InstallShield 安装器",
                "无法离线判断（通常默认 C:\\Program Files\\产品名）",
                DriveChoice.Unknown,
                "不确定：安装脚本在压缩资源里，静态读不到目录页；先运行向导看有没有“安装位置/更改”页，" +
                "或试静默参数 /s /v\"INSTALLDIR=D:\\路径\"（各版本参数不同）",
                new[]
                {
                    "命中 InstallShield 特征字符串",
                    "未做深度逆向：目录页与默认路径由安装脚本决定",
                },
                path);
        }

        // 没有安装器特征时，检查是否是便携程序（例如 Sysinternals 工具）：直接复制运行，不存在安装位置问题。
        try
        {
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            var company = version.CompanyName ?? "";
            if (company.Contains("Sysinternals", StringComparison.OrdinalIgnoreCase)
                || company.Contains("Microsoft Corporation", StringComparison.OrdinalIgnoreCase)
                    && (version.ProductName ?? "").Contains("Sysinternals", StringComparison.OrdinalIgnoreCase))
            {
                return Classify("便携程序（免安装）",
                    "无安装过程：直接放在任意目录运行",
                    DriveChoice.NotChangeable,
                    "无需安装：把程序文件复制到数据盘的工具目录即可，不占系统盘。",
                    new[]
                    {
                        "命中 Sysinternals 便携程序特征",
                        "没有安装过程，不存在安装位置问题",
                    },
                    path);
            }
        }
        catch
        {
            // 读不到版本信息时继续按未识别处理。
        }

        return Classify("未识别的安装器",
            "无法离线判断默认目录",
            DriveChoice.Unknown,
            "不确定：请在安装向导里看有没有目录选择页；也可能只支持静默参数，需要查该软件文档。",
            new[]
            {
                "未命中已知安装器特征（NSIS / Inno Setup / InstallShield / Squirrel / MSIX）",
                "可运行向导观察有没有目录页，或查该软件的静默安装参数",
            },
            path);
    }

    private static InstallerAnalysis Classify(
        string kind,
        string location,
        DriveChoice choice,
        string changeMethod,
        IReadOnlyList<string> evidence,
        string path) => new()
    {
        FilePath = path,
        Kind = kind,
        DefaultLocation = location,
        Choice = choice,
        ChangeMethod = changeMethod,
        Detail = string.Join("；", evidence),
        Evidence = evidence,
        Success = true,
    };

    /// <summary>读取 PE 清单里的执行级别：asInvoker=用户级，requireAdministrator=机器级。</summary>
    private static string ReadExecutionLevel(string text)
    {
        var match = Regex.Match(text,
            "requestedExecutionLevel[^>]*level\\s*=\\s*\"([A-Za-z]+)\"",
            RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : "";
    }

    /// <summary>读取安装包自身的产名（exe 版本资源），用于匹配本机已安装记录。</summary>
    private static string ReadProductName(string path)
    {
        try
        {
            var version = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            return (version.ProductName ?? "").Trim();
        }
        catch
        {
            return "";
        }
    }

    private static string ReadHeadText(string path, int maxBytes)
    {
        using var stream = File.OpenRead(path);
        var buffer = new byte[Math.Min(maxBytes, stream.Length)];
        var read = stream.Read(buffer, 0, buffer.Length);
        var bytes = read == buffer.Length ? buffer : buffer[..read];
        var ascii = Encoding.ASCII.GetString(bytes);
        var unicode = Encoding.Unicode.GetString(bytes);
        return ascii + "\n" + unicode;
    }
}
