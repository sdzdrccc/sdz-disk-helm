using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Windows.Changes;
using SdzDiskHelm.Windows.Startup;

namespace SdzDiskHelm.App.ViewModels;

public sealed class StartupViewModel : ObservableObject
{
    private readonly StartupScanner _scanner = new(new FileTrustReader());
    private readonly ChangeSetStore _store = new(ChangeSetStore.DefaultDirectory);
    private readonly ChangeSetCoordinator _coordinator;
    private readonly List<StartupEntryVm> _all = new();

    private bool _loaded;
    private bool _isBusy;
    private int _recoveredInterrupted;
    private string _statusText = "尚未扫描";
    private int _filterIndex;
    private StartupEntryVm? _selected;
    private string _searchText = "";
    private bool _showSystemItems;
    private bool _groupByAdvice = true;

    public StartupViewModel()
    {
        _coordinator = new ChangeSetCoordinator(_store);
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        OpenLocationCommand = new RelayCommand(p => OpenLocation(p as StartupEntryVm));
        FilterCommand = new RelayCommand(p =>
        {
            if (p is not null && int.TryParse(p.ToString(), out var index))
            {
                FilterIndex = index;
            }
        });
        ToggleOneCommand = new AsyncRelayCommand<StartupEntryVm>(ToggleOneAsync, _ => !IsBusy);
        EntriesView = CollectionViewSource.GetDefaultView(VisibleEntries);
        // 默认按建议分组；分组描述要在视图建好后挂上，否则首屏不分组。
        ApplyGrouping();
    }

    public ObservableCollection<StartupEntryVm> VisibleEntries { get; } = new();

    /// <summary>列表视图；开启「按建议分组」后按 建议保留 / 可以关闭 分组。</summary>
    public ICollectionView EntriesView { get; }

    public bool GroupByAdvice
    {
        get => _groupByAdvice;
        set
        {
            if (Set(ref _groupByAdvice, value))
            {
                ApplyGrouping();
            }
        }
    }

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand OpenLocationCommand { get; }
    public RelayCommand FilterCommand { get; }
    public AsyncRelayCommand<StartupEntryVm> ToggleOneCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(EmptyText));
                RefreshCommands();
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set
        {
            if (Set(ref _statusText, value))
            {
                OnPropertyChanged(nameof(EmptyText));
            }
        }
    }

    /// <summary>列表是否无行可显示：筛选到 0 项、扫描失败、首次扫描前都为 true。</summary>
    public bool IsEmpty => VisibleEntries.Count == 0;

    public string EmptyText
    {
        get
        {
            if (IsBusy)
            {
                return "正在扫描启动项…";
            }

            if (StatusText.Contains("扫描失败", StringComparison.Ordinal))
            {
                return "扫描失败，点“重新扫描”再试。";
            }

            return "当前筛选下没有启动项。换个筛选或点“重新扫描”。";
        }
    }

    /// <summary>列表搜索词：匹配名称、命令、发布者与来源文字。</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    /// <summary>是否显示系统自带项（发布者为微软或位于 Windows 目录）。</summary>
    public bool ShowSystemItems
    {
        get => _showSystemItems;
        set
        {
            if (Set(ref _showSystemItems, value))
            {
                ApplyFilter();
            }
        }
    }

    public int AllCount => _all.Count;
    public int EnabledCount => _all.Count(x => x.Entry.IsEnabled);
    public int DisabledCount => _all.Count(x => !x.Entry.IsEnabled && x.Entry.StateKnown);
    public int WarningCount => _all.Count(x => x.Entry.Risk == RiskLevel.High);

    public string AllTabText => $"全部 {AllCount}";
    public string EnabledTabText => $"已启用 {EnabledCount}";
    public string DisabledTabText => $"已禁用 {DisabledCount}";
    public string WarningTabText => $"需留意 {WarningCount}";

    public int FilterIndex
    {
        get => _filterIndex;
        set
        {
            if (Set(ref _filterIndex, value))
            {
                ApplyFilter();
            }
        }
    }

    public StartupEntryVm? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public void EnsureLoaded()
    {
        if (!_loaded && !IsBusy)
        {
            _recoveredInterrupted = _coordinator.RecoverInterrupted();
            _ = ScanAsync();
        }
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        StatusText = "正在扫描启动项…";
        try
        {
            var result = await Task.Run(() => _scanner.Scan());
            _all.Clear();
            Selected = null;
            foreach (var entry in result.Entries.OrderBy(x => x.Source).ThenBy(x => x.Name))
            {
                _all.Add(new StartupEntryVm(entry));
            }

            _loaded = true;
            ApplyFilter();
            // 统计数字已由顶部展示，这里只留异常信息，避免重复。
            StatusText = result.Warnings.Count > 0 ? $"读取警告 {result.Warnings.Count} 条" : "";

            if (_recoveredInterrupted > 0)
            {
                StatusText += $"；已收尾 {_recoveredInterrupted} 个上次中断的变更集。";
                _recoveredInterrupted = 0;
            }
        }
        catch (Exception ex)
        {
            StatusText = $"扫描失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyFilter()
    {
        VisibleEntries.Clear();
        var keyword = _searchText.Trim();
        foreach (var vm in _all)
        {
            if (!_showSystemItems && vm.IsSystemEntry)
            {
                continue;
            }

            if (keyword.Length > 0 && !vm.Matches(keyword))
            {
                continue;
            }

            var match = FilterIndex switch
            {
                1 => vm.Entry.IsEnabled,
                2 => !vm.Entry.IsEnabled && vm.Entry.StateKnown,
                3 => vm.Entry.Risk == RiskLevel.High,
                4 => vm.Entry.Scope == ChangeScope.AllUsers,
                _ => true,
            };
            if (match)
            {
                VisibleEntries.Add(vm);
            }
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        NotifyCounts();
    }

    private void ApplyGrouping()
    {
        EntriesView.GroupDescriptions.Clear();
        if (_groupByAdvice)
        {
            EntriesView.GroupDescriptions.Add(
                new PropertyGroupDescription(nameof(StartupEntryVm.AdviceGroup)));
        }
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(DisabledCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(AllTabText));
        OnPropertyChanged(nameof(EnabledTabText));
        OnPropertyChanged(nameof(DisabledTabText));
        OnPropertyChanged(nameof(WarningTabText));
    }

    /// <summary>行内开关：目标状态与当前相反，走同一套确认、备份与执行流程。</summary>
    private Task ToggleOneAsync(StartupEntryVm? vm)
    {
        if (vm is null || !vm.CanToggle)
        {
            return Task.CompletedTask;
        }

        return ApplyToggleAsync(vm, !vm.Entry.IsEnabled);
    }

    private async Task ApplyToggleAsync(StartupEntryVm vm, bool enable)
    {
        var needsAdmin = vm.Entry.Scope == ChangeScope.AllUsers
            || vm.Entry.Source == StartupSource.ScheduledTask;
        var action = enable ? "启用" : "禁用";
        var message = $"将{action}「{vm.Name}」"
            + (needsAdmin ? "（需要管理员权限，会弹出一次 UAC）" : "")
            + "。\n\n变更会先备份，随时可以再点开关恢复。\n\n继续？";
        if (MessageBox.Show(message, "确认变更", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
            != MessageBoxResult.OK)
        {
            // 取消时把开关拨回真实状态，别让界面显示一个没发生的变更。
            vm.IsEnabledNow = vm.Entry.IsEnabled;
            return;
        }

        IsBusy = true;
        StatusText = "正在执行变更…";
        try
        {
            var set = StartupChangeSetBuilder.Build(new[] { vm.Entry }, enable);
            var helper = Path.Combine(AppContext.BaseDirectory, "SdzDiskHelm.exe");
            var done = await Task.Run(() => _coordinator.Execute(set, helper));
            var succeeded = done.Items.Count(x => x.State == ChangeItemState.Succeeded);
            var failure = done.Items.FirstOrDefault(x => x.State == ChangeItemState.Failed)?.Error;
            await ScanAsync();
            StatusText = succeeded > 0
                ? $"已{action}「{vm.Name}」。"
                : $"变更未成功：{(string.IsNullOrWhiteSpace(failure) ? "未知原因" : failure)}";
        }
        catch (Exception ex)
        {
            StatusText = $"执行失败：{ex.Message}";
            vm.IsEnabledNow = vm.Entry.IsEnabled;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OpenLocation(StartupEntryVm? vm)
    {
        var path = vm?.Entry.ExecutablePath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            MessageBox.Show("找不到该程序的文件位置。", "打开位置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法打开文件位置：{ex.Message}", "打开位置",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshCommands()
    {
        ScanCommand.RaiseCanExecuteChanged();
        ToggleOneCommand.RaiseCanExecuteChanged();
    }
}
