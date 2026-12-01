using System.Windows.Media;
using SdzDiskHelm.App.Services;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

public sealed class StartupEntryVm : ObservableObject
{
    private bool _isEnabledNow;
    private bool _isExpanded;

    public StartupEntryVm(StartupEntry entry)
    {
        Entry = entry;
        _isEnabledNow = entry.IsEnabled;
        Icon = AppIconLoader.Load(entry.ExecutablePath);
        VersionText = AppIconLoader.ReadVersion(entry.ExecutablePath);
        FileDescriptionText = AppIconLoader.ReadDescription(entry.ExecutablePath);
        Advice = EvaluateAdvice(entry);
        DetailRows = BuildDetailRows();
    }

    /// <summary>关掉是否安全：系统组件与硬件必需项建议保留，其余只影响软件自启。</summary>
    public StartupAdvice Advice { get; }

    public string AdviceText => Advice == StartupAdvice.Keep ? "保留" : "可关";

    public string AdviceBrush => Advice == StartupAdvice.Keep ? "#0E9F6E" : "#98A2B3";

    /// <summary>分组名，按建议分组时作为组头。</summary>
    public string AdviceGroup => Advice == StartupAdvice.Keep ? "建议保留" : "可以关闭";

    /// <summary>
    /// 判定规则只有两条，都可解释：
    /// 1) 程序位于 Windows 目录 = 系统组件（只看路径，避免把 OneDrive 这类微软应用也算进来）；
    /// 2) 名称/命令/发布者命中硬件与外设关键词（风扇、音频、显卡容器、华硕 ATK、反作弊）。
    /// 其余一律算“可关”——它只影响某个软件自己要不要开机启动。
    /// </summary>
    private static StartupAdvice EvaluateAdvice(StartupEntry entry)
    {
        var publisher = entry.Publisher ?? "";
        var path = entry.ExecutablePath ?? "";
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (windows.Length > 0
            && path.StartsWith(windows.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return StartupAdvice.Keep;
        }

        var text = entry.Name + " " + entry.Command + " " + publisher;
        foreach (var hint in KeepHints)
        {
            if (text.Contains(hint, StringComparison.OrdinalIgnoreCase))
            {
                return StartupAdvice.Keep;
            }
        }

        return StartupAdvice.Optional;
    }

    private static readonly string[] KeepHints =
    {
        "Fan", "Audio", "音频", "Container", "Com Service", "ATK", "Vanguard",
    };

    /// <summary>与资源管理器一致的 32×32 文件图标；取不到时为 null，界面退回来源徽标。</summary>
    public ImageSource? Icon { get; }

    public bool HasIcon => Icon is not null;
    public string VersionText { get; }

    /// <summary>文件自带的说明文字，可读时用来回答“这是什么软件”。</summary>
    public string FileDescriptionText { get; }

    public IReadOnlyList<DetailRow> DetailRows { get; }

    /// <summary>行内详情是否展开。</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    public StartupEntry Entry { get; }

    /// <summary>
    /// 显示名：注册表值名像包名（如 com.ymm.qwenwork.desktop.win）时改用程序自带的文件说明，
    /// 否则用原名。原始值名在详情里保留。
    /// </summary>
    public string Name => UseDescriptionAsName ? FileDescriptionText : Entry.Name;

    /// <summary>
    /// 名称下方补一行程序名：值名是 ctfmon、WpsUpdateLogonTask 这类技术名时，
    /// 让用户直接看到“腾讯电脑管家”“WPS Office”这样的可读名。与主名相同则不显示。
    /// </summary>
    public string SubtitleText =>
        FileDescriptionText.Length > 0
        && !string.Equals(FileDescriptionText, Name, StringComparison.OrdinalIgnoreCase)
            ? FileDescriptionText
            : "";

    public bool HasSubtitle => SubtitleText.Length > 0;

    private bool UseDescriptionAsName =>
        FileDescriptionText.Length > 0
        && !Entry.Name.Contains(' ')
        && Entry.Name.Count(c => c == '.') >= 1;
    public string Command => Entry.Command;
    public string SourceText => Entry.Source switch
    {
        StartupSource.RegistryRun or StartupSource.RegistryRunOnce => "注册表启动",
        StartupSource.StartupFolder => "启动文件夹",
        StartupSource.ScheduledTask => "计划任务",
        StartupSource.Service => "服务",
        _ => "其他",
    };

    /// <summary>行内开关的显示值。变更确认被取消时用它复位，避免开关停在与实际相反的位置。</summary>
    public bool IsEnabledNow
    {
        get => _isEnabledNow;
        set => Set(ref _isEnabledNow, value);
    }

    /// <summary>系统自带项：发布者为微软，或可执行文件位于 Windows 目录下。</summary>
    /// <summary>
    /// 是否系统自带项。只看程序是否位于 Windows 目录，与「建议保留」的判定保持一致；
    /// 不再按发布者判断，否则 OneDrive 这类微软应用会被判成系统项、却又能关，自相矛盾。
    /// </summary>
    public bool IsSystemEntry =>
        Entry.ExecutablePath is { Length: > 0 } path
        && path.StartsWith(WindowsRoot, StringComparison.OrdinalIgnoreCase);

    /// <summary>行首徽标：没有图标提取，用来源单字区分，避免依赖字形字体。</summary>
    public string BadgeText => Entry.Source switch
    {
        StartupSource.RegistryRun or StartupSource.RegistryRunOnce => "注",
        StartupSource.StartupFolder => "启",
        StartupSource.ScheduledTask => "任",
        StartupSource.Service => "服",
        _ => "其",
    };

    public string BadgeBackground => Entry.Source switch
    {
        StartupSource.RegistryRun or StartupSource.RegistryRunOnce => "#EAF0FF",
        StartupSource.StartupFolder => "#E6F6EF",
        StartupSource.ScheduledTask => "#FFF3E2",
        StartupSource.Service => "#F0EDFE",
        _ => "#F1F4FA",
    };

    public string BadgeForeground => Entry.Source switch
    {
        StartupSource.RegistryRun or StartupSource.RegistryRunOnce => "#2F6BFF",
        StartupSource.StartupFolder => "#0E9F6E",
        StartupSource.ScheduledTask => "#C27803",
        StartupSource.Service => "#6B4EE6",
        _ => "#6B7688",
    };

    /// <summary>风险只在“需留意”时占位，低/中风险不抢视线。</summary>
    public bool ShowRisk => Entry.Risk == RiskLevel.High;

    public bool Matches(string keyword) =>
        Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || Command.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || PublisherText.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || SourceText.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    private static readonly string WindowsRoot = BuildWindowsRoot();

    private static string BuildWindowsRoot()
    {
        var dir = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows);
        return string.IsNullOrEmpty(dir)
            ? "\0"
            : dir.TrimEnd('\\') + "\\";
    }

    public string ScopeText => Entry.Scope == ChangeScope.AllUsers ? "全机" : "当前用户";
    public string StateText => !Entry.StateKnown ? "状态未知" : Entry.IsEnabled ? "已启用" : "已禁用";
    public string RiskText => Entry.Risk == RiskLevel.High ? "需留意" : Entry.Risk.Display();
    public string RiskBrush => Entry.Risk switch
    {
        RiskLevel.Low => "#0E9F6E",
        RiskLevel.Medium => "#C27803",
        RiskLevel.High => "#D64545",
        _ => "#98A2B3",
    };
    public string PublisherText => string.IsNullOrWhiteSpace(Entry.Publisher) ? "发布者未知" : Entry.Publisher;
    public string SignatureText => Entry.Signature switch
    {
        SignatureState.SignedTrusted or SignatureState.SignedUntrusted => "已签名（内嵌）",
        SignatureState.Unsigned => "无内嵌签名",
        _ => "签名未知",
    };

    public string DetailText => string.Join("\n", new[]
    {
        $"命令：{Entry.Command}",
        $"来源：{SourceDetail}",
        $"发布者：{PublisherText}（{SignatureText}）",
        $"范围：{ScopeText}",
        Entry.ReadOnlyReason.Length > 0 ? $"说明：{Entry.ReadOnlyReason}" : "",
    }.Where(x => x.Length > 0));

    /// <summary>扫描器给的依据已自带“来源：”前缀，这里去掉重复的一层。</summary>
    private string SourceDetail
    {
        get
        {
            var evidence = Entry.Evidence.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(evidence))
            {
                return SourceText;
            }

            const string prefix = "来源：";
            return evidence.StartsWith(prefix, StringComparison.Ordinal)
                ? evidence[prefix.Length..]
                : evidence;
        }
    }

    public bool CanToggle => Entry.CanToggle;

    private IReadOnlyList<DetailRow> BuildDetailRows()
    {
        var rows = new List<DetailRow>
        {
            new("这是什么", ExplainSource(Entry.Source)),
        };

        if (FileDescriptionText.Length > 0)
        {
            rows.Add(new("文件说明", FileDescriptionText));
        }

        if (UseDescriptionAsName)
        {
            rows.Add(new("注册表项名", Entry.Name));
        }

        rows.Add(new("版本", VersionText.Length > 0 ? VersionText : "未读取到"));
        rows.Add(new("启动类型", $"{SourceText} · {ScopeText}"));
        rows.Add(new("启动配置", SourceDetail));
        rows.Add(new("启动命令", Command));
        rows.Add(new("数字签名", SignatureText));
        rows.Add(new("发布者", PublisherText));
        rows.Add(new("状态", StateText));
        return rows;
    }

    /// <summary>用白话说明这类启动项是怎么跑起来的，以及关掉之后会怎样。</summary>
    private static string ExplainSource(StartupSource source) => source switch
    {
        StartupSource.RegistryRun => "登录后由系统自动运行的程序，写在注册表 Run 项里；关掉后仍可手动打开。",
        StartupSource.RegistryRunOnce => "一次性自启程序，运行一次后系统会自动移除这条记录。",
        StartupSource.StartupFolder => "启动文件夹里的快捷方式，登录后由系统自动运行；关掉不删除快捷方式。",
        StartupSource.ScheduledTask => "登录或开机时由 Windows 任务计划程序自动触发；关掉不影响程序手动运行。",
        StartupSource.Service => "后台服务，开机即启动并常驻运行；本期只读展示，不提供开关。",
        StartupSource.PackagedStartupTask => "应用商店应用注册的自启任务。",
        _ => "开机或登录时自动运行的项目。",
    };
}

/// <summary>行内详情的一行：字段名与值。</summary>
public sealed record DetailRow(string Label, string Value);

/// <summary>关掉是否安全：Keep 建议保留，Optional 可以关闭。</summary>
public enum StartupAdvice
{
    Keep,
    Optional,
}
