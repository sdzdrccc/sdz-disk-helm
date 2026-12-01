using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

public sealed class StartupEntryVm : ObservableObject
{
    private readonly Action? _selectionChanged;
    private bool _isSelected;

    public StartupEntryVm(StartupEntry entry, Action? selectionChanged = null)
    {
        Entry = entry;
        _selectionChanged = selectionChanged;
    }

    public StartupEntry Entry { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                _selectionChanged?.Invoke();
            }
        }
    }

    public string Name => Entry.Name;
    public string Command => Entry.Command;
    public string SourceText => Entry.Source switch
    {
        StartupSource.RegistryRun or StartupSource.RegistryRunOnce => "注册表",
        StartupSource.StartupFolder => "启动文件夹",
        StartupSource.ScheduledTask => "计划任务",
        StartupSource.Service => "服务",
        _ => "其他",
    };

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
}
