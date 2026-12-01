using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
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
    private bool _showSystemItems = true;
    private ChangeSet? _lastChangeSet;
    private string _resultText = "";

    public StartupViewModel()
    {
        _coordinator = new ChangeSetCoordinator(_store);
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        SelectAllCommand = new RelayCommand(_ => SetAll(true));
        ClearSelectionCommand = new RelayCommand(_ => SetAll(false));
        DisableSelectedCommand = new AsyncRelayCommand(() => ToggleSelectedAsync(enable: false), CanDisable);
        EnableSelectedCommand = new AsyncRelayCommand(() => ToggleSelectedAsync(enable: true), CanEnable);
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => FindUndoable() is not null && !IsBusy);
        ExportMarkdownCommand = new RelayCommand(_ => Export(json: false), _ => _lastChangeSet is not null);
        ExportJsonCommand = new RelayCommand(_ => Export(json: true), _ => _lastChangeSet is not null);
        OpenLocationCommand = new RelayCommand(p => OpenLocation(p as StartupEntryVm));
        PinLastCommand = new RelayCommand(_ => PinLast(), _ => _lastChangeSet is not null);
        FilterCommand = new RelayCommand(p =>
        {
            if (p is not null && int.TryParse(p.ToString(), out var index))
            {
                FilterIndex = index;
            }
        });
        ToggleOneCommand = new AsyncRelayCommand<StartupEntryVm>(ToggleOneAsync, _ => !IsBusy);
    }

    public ObservableCollection<StartupEntryVm> VisibleEntries { get; } = new();
    public ObservableCollection<ChangeResultVm> Results { get; } = new();

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public AsyncRelayCommand DisableSelectedCommand { get; }
    public AsyncRelayCommand EnableSelectedCommand { get; }
    public AsyncRelayCommand UndoCommand { get; }
    public RelayCommand ExportMarkdownCommand { get; }
    public RelayCommand ExportJsonCommand { get; }
    public RelayCommand OpenLocationCommand { get; }
    public RelayCommand PinLastCommand { get; }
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
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(SelectedDetail));
                OnPropertyChanged(nameof(HasSelection));
                OpenLocationCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasSelection => _selected is not null;

    public string SelectedDetail => Selected?.DetailText ?? "选中一项查看命令、签名与来源。";

    public string ResultText
    {
        get => _resultText;
        private set => Set(ref _resultText, value);
    }

    public bool HasLastChangeSet => _lastChangeSet is not null;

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
            // 重建列表后旧选中项已不在集合里，显式清空，避免详情/打开位置指向已消失的行。
            Selected = null;
            foreach (var entry in result.Entries.OrderBy(x => x.Source).ThenBy(x => x.Name))
            {
                _all.Add(new StartupEntryVm(entry, RefreshCommands));
            }

            _loaded = true;
            ApplyFilter();
            var enabled = result.Entries.Count(x => x.IsEnabled);
            var warning = result.Entries.Count(x => x.Risk == RiskLevel.High);
            StatusText = $"共 {result.Entries.Count} 项，启用 {enabled} 项，需留意 {warning} 项"
                + (result.Warnings.Count > 0 ? $"，{result.Warnings.Count} 条读取警告" : "");

            // 启动时收尾了上次中断的变更集：让用户知道撤销入口已经可用。
            if (_recoveredInterrupted > 0)
            {
                StatusText += $"；已收尾 {_recoveredInterrupted} 个上次中断的变更集，撤销入口可用。";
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

    private void SetAll(bool selected)
    {
        foreach (var vm in VisibleEntries.Where(x => x.CanToggle))
        {
            vm.IsSelected = selected;
        }
    }

    private bool CanDisable() => !IsBusy && VisibleEntries.Any(x => x.IsSelected && x.CanToggle && x.Entry.IsEnabled);
    private bool CanEnable() => !IsBusy && VisibleEntries.Any(x => x.IsSelected && x.CanToggle && !x.Entry.IsEnabled);

    private async Task ToggleSelectedAsync(bool enable)
    {
        var chosen = VisibleEntries
            .Where(x => x.IsSelected && x.CanToggle && x.Entry.IsEnabled != enable)
            .ToList();
        if (chosen.Count == 0)
        {
            MessageBox.Show("没有可处理的选中项。", "启动项", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await ApplyToggleAsync(chosen, enable);
    }

    /// <summary>行内开关：目标状态与当前相反，走同一套确认与变更流程。</summary>
    private Task ToggleOneAsync(StartupEntryVm? vm)
    {
        if (vm is null || !vm.CanToggle)
        {
            return Task.CompletedTask;
        }

        return ApplyToggleAsync(new List<StartupEntryVm> { vm }, !vm.Entry.IsEnabled);
    }

    private async Task ApplyToggleAsync(List<StartupEntryVm> chosen, bool enable)
    {
        var adminCount = chosen.Count(x => x.Entry.Scope == ChangeScope.AllUsers
            || x.Entry.Source == StartupSource.ScheduledTask);
        var action = enable ? "启用" : "禁用";
        var message = chosen.Count == 1
            ? $"将{action}「{chosen[0].Name}」"
              + (adminCount > 0 ? "（需要管理员权限，会弹出一次 UAC）" : "")
              + "。\n\n变更会先写入备份，完成后可以撤销。\n\n继续？"
            : $"将{action} {chosen.Count} 项启动项"
              + (adminCount > 0 ? $"（其中 {adminCount} 项需要管理员权限，会弹出一次 UAC）" : "")
              + "。\n\n变更会先写入备份，完成后可以撤销。\n\n继续？";
        if (MessageBox.Show(message, "确认变更", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
            != MessageBoxResult.OK)
        {
            // 取消时把开关拨回真实状态，别让界面显示一个没发生的变更。
            foreach (var vm in chosen)
            {
                vm.IsEnabledNow = vm.Entry.IsEnabled;
            }

            return;
        }

        IsBusy = true;
        StatusText = "正在执行变更…";
        try
        {
            var set = StartupChangeSetBuilder.Build(chosen.Select(x => x.Entry), enable);
            var helper = Path.Combine(AppContext.BaseDirectory, "SdzDiskHelm.exe");
            var done = await Task.Run(() => _coordinator.Execute(set, helper));
            ShowResult(done);
            await ScanAsync();
        }
        catch (Exception ex)
        {
            StatusText = $"执行失败：{ex.Message}";
            foreach (var vm in chosen)
            {
                vm.IsEnabledNow = vm.Entry.IsEnabled;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task UndoAsync()
    {
        var set = FindUndoable();
        if (set is null)
        {
            MessageBox.Show("没有可撤销的变更。", "撤销", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show($"撤销变更集 {set.Id}？\n将恢复 {set.Items.Count(i => i.Applied)} 项的原状态。",
                "撤销变更", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var helper = Path.Combine(AppContext.BaseDirectory, "SdzDiskHelm.exe");
            var done = await Task.Run(() => _coordinator.Undo(set, helper));
            ShowResult(done);
            await ScanAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    // 只看 Applied：State/Status 会在撤销失败时降级，不能代表“系统上是否真的改过”。
    private ChangeSet? FindUndoable() => _store.List()
        .FirstOrDefault(x => x.Items.Any(i => i.Applied));

    private void ShowResult(ChangeSet set)
    {
        _lastChangeSet = set;
        Results.Clear();
        foreach (var item in set.Items)
        {
            Results.Add(new ChangeResultVm(item.Title,
                item.State switch
                {
                    ChangeItemState.Succeeded => "成功",
                    ChangeItemState.Failed => "失败",
                    ChangeItemState.Skipped => "跳过",
                    _ => "未执行",
                },
                item.Error));
        }

        ResultText = set.Status switch
        {
            ChangeSetStatus.Succeeded => $"已完成 {set.Items.Count} 项变更，可撤销。",
            ChangeSetStatus.PartiallySucceeded => $"部分完成：{set.Items.Count(x => x.State == ChangeItemState.Succeeded)} 项成功，其余失败。",
            ChangeSetStatus.Undone => "已撤销。",
            _ => $"变更未完成：{set.Items.Count(x => x.State == ChangeItemState.Failed)} 项失败。",
        };
        OnPropertyChanged(nameof(HasLastChangeSet));
        ExportMarkdownCommand.RaiseCanExecuteChanged();
        ExportJsonCommand.RaiseCanExecuteChanged();
        PinLastCommand.RaiseCanExecuteChanged();
        RefreshCommands();
    }

    private void PinLast()
    {
        if (_lastChangeSet is null)
        {
            return;
        }

        try
        {
            _lastChangeSet.Pinned = !_lastChangeSet.Pinned;
            _store.Save(_lastChangeSet);
            ResultText = _lastChangeSet.Pinned
                ? "本次变更已锁定，不会被自动清理。"
                : "本次变更已解除锁定。";
            PinLastCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"锁定状态保存失败：{ex.Message}", "锁定变更集",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Export(bool json)
    {
        if (_lastChangeSet is null)
        {
            return;
        }

        try
        {
            var dialog = new SaveFileDialog
            {
                Filter = json ? "JSON 文件|*.json" : "Markdown 文件|*.md",
                FileName = $"startup-changes-{_lastChangeSet.Id}",
            };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            var content = json
                ? ChangeJson.Serialize(_lastChangeSet)
                : ChangeSetExporter.ToMarkdown(_lastChangeSet);
            File.WriteAllText(dialog.FileName, content, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            MessageBox.Show($"报告导出失败：{ex.Message}", "导出报告",
                MessageBoxButton.OK, MessageBoxImage.Error);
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
        DisableSelectedCommand.RaiseCanExecuteChanged();
        EnableSelectedCommand.RaiseCanExecuteChanged();
        UndoCommand.RaiseCanExecuteChanged();
        ScanCommand.RaiseCanExecuteChanged();
        OpenLocationCommand.RaiseCanExecuteChanged();
    }
}

public sealed record ChangeResultVm(string Title, string StateText, string Error);
