using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Windows.Changes;
using SdzDiskHelm.Windows.ContextMenu;

namespace SdzDiskHelm.App.ViewModels;

public sealed class ContextMenuViewModel : ObservableObject
{
    private readonly ContextMenuScanner _scanner = new();
    private readonly ChangeSetStore _store = new(ChangeSetStore.DefaultDirectory);
    private readonly ChangeSetCoordinator _coordinator;
    private readonly List<ContextMenuEntryVm> _all = new();

    private bool _loaded;
    private bool _isBusy;
    private int _recoveredInterrupted;
    private string _statusText = "尚未扫描";
    private string _searchText = "";
    private int _filterIndex;
    private ContextMenuCategoryVm? _selectedCategory;
    private ContextMenuEntryVm? _selected;
    private string _resultText = "";
    private ChangeSet? _lastChangeSet;
    private bool _groupByApp;

    public ContextMenuViewModel()
    {
        _coordinator = new ChangeSetCoordinator(_store);
        Categories = new ObservableCollection<ContextMenuCategoryVm>
        {
            new("全部菜单", null),
            new("文件", ContextMenuPlace.AllFiles),
            new("文件夹", ContextMenuPlace.Directory),
            new("文件夹空白处", ContextMenuPlace.DirectoryBackground),
            new("桌面空白处", ContextMenuPlace.DesktopBackground),
            new("磁盘", ContextMenuPlace.Drive),
            new("文件和文件夹通用项", ContextMenuPlace.AllFilesystemObjects),
            new("文件夹通用", ContextMenuPlace.Folder),
            new("此电脑", ContextMenuPlace.ThisPc),
            new("回收站", ContextMenuPlace.RecycleBin),
            new("库", ContextMenuPlace.Library),
            new("残留项", null, orphanOnly: true),
        };
        _selectedCategory = Categories[0];
        EntriesView = CollectionViewSource.GetDefaultView(VisibleEntries);

        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        SelectAllCommand = new RelayCommand(_ => SetAll(true));
        ClearSelectionCommand = new RelayCommand(_ => SetAll(false));
        DisableSelectedCommand = new AsyncRelayCommand(() => ToggleSelectedAsync(enable: false), CanDisable);
        EnableSelectedCommand = new AsyncRelayCommand(() => ToggleSelectedAsync(enable: true), CanEnable);
        UndoCommand = new AsyncRelayCommand(UndoAsync, () => FindUndoable() is not null && !IsBusy);
        ToggleOneCommand = new AsyncRelayCommand<ContextMenuEntryVm>(ToggleOneAsync, _ => !IsBusy);
        FilterCommand = new RelayCommand(p =>
        {
            if (p is not null && int.TryParse(p.ToString(), out var index))
            {
                FilterIndex = index;
            }
        });
    }

    public ObservableCollection<ContextMenuCategoryVm> Categories { get; }
    public ObservableCollection<ContextMenuEntryVm> VisibleEntries { get; } = new();

    /// <summary>列表视图；开启“按应用分组”后按发布者分组显示。</summary>
    public ICollectionView EntriesView { get; }

    public bool GroupByApp
    {
        get => _groupByApp;
        set
        {
            if (Set(ref _groupByApp, value))
            {
                ApplyGrouping();
            }
        }
    }

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand SelectAllCommand { get; }
    public RelayCommand ClearSelectionCommand { get; }
    public AsyncRelayCommand DisableSelectedCommand { get; }
    public AsyncRelayCommand EnableSelectedCommand { get; }
    public AsyncRelayCommand UndoCommand { get; }
    public AsyncRelayCommand<ContextMenuEntryVm> ToggleOneCommand { get; }
    public RelayCommand FilterCommand { get; }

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

    public ContextMenuCategoryVm? SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (Set(ref _selectedCategory, value))
            {
                ApplyFilter();
            }
        }
    }

    public ContextMenuEntryVm? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => _selected is not null;
    public bool IsEmpty => VisibleEntries.Count == 0;

    public string EmptyText
    {
        get
        {
            if (IsBusy)
            {
                return "正在扫描右键菜单…";
            }

            if (StatusText.Contains("扫描失败", StringComparison.Ordinal))
            {
                return "扫描失败，点“重新扫描”再试。";
            }

            return "当前分类下没有菜单项。换个分类或点“重新扫描”。";
        }
    }

    public int AllCount => _all.Count;
    public int EnabledCount => _all.Count(x => x.Item.IsEnabled);
    public int DisabledCount => _all.Count(x => !x.Item.IsEnabled && !x.Item.IsOrphan);
    public int OrphanCount => _all.Count(x => x.Item.IsOrphan);

    public string AllTabText => $"全部 {AllCount}";
    public string EnabledTabText => $"已启用 {EnabledCount}";
    public string DisabledTabText => $"已禁用 {DisabledCount}";
    public string OrphanTabText => $"残留 {OrphanCount}";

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
        StatusText = "正在扫描右键菜单…";
        try
        {
            var result = await Task.Run(() => _scanner.Scan());
            _all.Clear();
            Selected = null;
            foreach (var item in result.Items
                         .OrderBy(x => x.Place)
                         .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                _all.Add(new ContextMenuEntryVm(item, RefreshCommands));
            }

            _loaded = true;
            UpdateCategoryCounts();
            ApplyFilter();
            StatusText = $"共 {result.Items.Count} 项，启用 {EnabledCount} 项，禁用 {DisabledCount} 项"
                + (result.Warnings.Count > 0 ? $"，{result.Warnings.Count} 条读取警告" : "");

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

    private void UpdateCategoryCounts()
    {
        foreach (var category in Categories)
        {
            category.Count = category.OrphanOnly
                ? _all.Count(x => x.Item.IsOrphan)
                : category.Place is { } place ? _all.Count(x => x.Item.Place == place) : _all.Count;
        }
    }

    private void ApplyFilter()
    {
        VisibleEntries.Clear();
        var keyword = _searchText.Trim();
        foreach (var vm in _all)
        {
            if (_selectedCategory is { OrphanOnly: true } && !vm.Item.IsOrphan)
            {
                continue;
            }

            if (_selectedCategory is { OrphanOnly: false, Place: { } place } && vm.Item.Place != place)
            {
                continue;
            }

            if (keyword.Length > 0 && !vm.Matches(keyword))
            {
                continue;
            }

            var match = FilterIndex switch
            {
                1 => vm.Item.IsEnabled,
                2 => !vm.Item.IsEnabled && !vm.Item.IsOrphan,
                3 => vm.Item.IsOrphan,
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
        if (_groupByApp)
        {
            EntriesView.GroupDescriptions.Add(
                new PropertyGroupDescription(nameof(ContextMenuEntryVm.AppGroupName)));
        }
    }

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(EnabledCount));
        OnPropertyChanged(nameof(DisabledCount));
        OnPropertyChanged(nameof(OrphanCount));
        OnPropertyChanged(nameof(AllTabText));
        OnPropertyChanged(nameof(EnabledTabText));
        OnPropertyChanged(nameof(DisabledTabText));
        OnPropertyChanged(nameof(OrphanTabText));
    }

    private void SetAll(bool selected)
    {
        foreach (var vm in VisibleEntries.Where(x => x.CanToggle))
        {
            vm.IsSelected = selected;
        }
    }

    private bool CanDisable() => !IsBusy && VisibleEntries.Any(x => x.IsSelected && x.CanToggle && x.Item.IsEnabled);
    private bool CanEnable() => !IsBusy && VisibleEntries.Any(x => x.IsSelected && x.CanToggle && !x.Item.IsEnabled);

    private async Task ToggleSelectedAsync(bool enable)
    {
        var chosen = VisibleEntries
            .Where(x => x.IsSelected && x.CanToggle && x.Item.IsEnabled != enable)
            .ToList();
        if (chosen.Count == 0)
        {
            MessageBox.Show("没有可处理的选中项。", "右键菜单", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await ApplyToggleAsync(chosen, enable);
    }

    private Task ToggleOneAsync(ContextMenuEntryVm? vm)
    {
        if (vm is null || !vm.CanToggle)
        {
            return Task.CompletedTask;
        }

        return ApplyToggleAsync(new List<ContextMenuEntryVm> { vm }, !vm.Item.IsEnabled);
    }

    private async Task ApplyToggleAsync(List<ContextMenuEntryVm> chosen, bool enable)
    {
        var adminCount = chosen.Count(x => x.Item.Scope == ChangeScope.AllUsers);
        var action = enable ? "启用" : "禁用";
        var message = chosen.Count == 1
            ? $"将{action}「{chosen[0].Name}」"
              + (adminCount > 0 ? "（需要管理员权限，会弹出一次 UAC）" : "")
              + "。\n\nShell 扩展以阻止表方式禁用，不改原注册表位置；完成后可撤销。\n\n继续？"
            : $"将{action} {chosen.Count} 个菜单项"
              + (adminCount > 0 ? $"（其中 {adminCount} 项需要管理员权限，会弹出一次 UAC）" : "")
              + "。\n\n完成后可撤销。\n\n继续？";
        if (MessageBox.Show(message, "确认变更", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
            != MessageBoxResult.OK)
        {
            foreach (var vm in chosen)
            {
                vm.IsEnabledNow = vm.Item.IsEnabled;
            }

            return;
        }

        IsBusy = true;
        StatusText = "正在执行变更…";
        try
        {
            var set = ContextMenuChangeSetBuilder.Build(chosen.Select(x => x.Item), enable);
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
                vm.IsEnabledNow = vm.Item.IsEnabled;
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

    private ChangeSet? FindUndoable() => _store.List()
        .FirstOrDefault(x => x.Items.Any(i => i.Applied));

    private void ShowResult(ChangeSet set)
    {
        _lastChangeSet = set;
        ResultText = set.Status switch
        {
            ChangeSetStatus.Succeeded => $"已完成 {set.Items.Count} 项变更，可撤销。",
            ChangeSetStatus.PartiallySucceeded =>
                $"部分完成：{set.Items.Count(x => x.State == ChangeItemState.Succeeded)} 项成功，其余失败。",
            ChangeSetStatus.Undone => "已撤销。",
            _ => $"变更未完成：{set.Items.Count(x => x.State == ChangeItemState.Failed)} 项失败。",
        };
        OnPropertyChanged(nameof(ResultText));
        RefreshCommands();
    }

    public string ResultText
    {
        get => _resultText;
        private set => Set(ref _resultText, value);
    }

    private void RefreshCommands()
    {
        DisableSelectedCommand.RaiseCanExecuteChanged();
        EnableSelectedCommand.RaiseCanExecuteChanged();
        UndoCommand.RaiseCanExecuteChanged();
        ScanCommand.RaiseCanExecuteChanged();
    }
}

public sealed class ContextMenuCategoryVm : ObservableObject
{
    private int _count;

    public ContextMenuCategoryVm(string label, ContextMenuPlace? place, bool orphanOnly = false)
    {
        Label = label;
        Place = place;
        OrphanOnly = orphanOnly;
    }

    public string Label { get; }
    public ContextMenuPlace? Place { get; }
    public bool OrphanOnly { get; }

    public int Count
    {
        get => _count;
        set
        {
            if (Set(ref _count, value))
            {
                OnPropertyChanged(nameof(Display));
            }
        }
    }

    public string Display => Count > 0 ? $"{Label} {Count}" : Label;
}
