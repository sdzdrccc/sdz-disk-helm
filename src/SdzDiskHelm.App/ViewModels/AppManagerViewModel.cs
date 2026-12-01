using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using SdzDiskHelm.App.Services;
using SdzDiskHelm.Core.Apps;
using SdzDiskHelm.Windows.Apps;

namespace SdzDiskHelm.App.ViewModels;

/// <summary>
/// 应用管理：列出已安装程序与占用大小，按大小排序，便于回答“空间都装了什么”。
/// 只读展示，不提供卸载动作。
/// </summary>
public sealed class AppManagerViewModel : ObservableObject
{
    private readonly InstalledAppListReader _reader = new();
    private readonly List<AppEntryVm> _all = new();

    private bool _loaded;
    private bool _isBusy;
    private string _searchText = "";
    private string _statusText = "尚未读取";
    private AppEntryVm? _selected;
    private FilterChipVm? _selectedDrive;
    private FilterChipVm? _selectedOrigin;

    public AppManagerViewModel()
    {
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy);
        OpenLocationCommand = new RelayCommand(p => OpenLocation(p as AppEntryVm));
        SelectDriveCommand = new RelayCommand(p =>
        {
            if (p is FilterChipVm drive)
            {
                SelectedDrive = drive;
            }
        });
        SelectOriginCommand = new RelayCommand(p =>
        {
            if (p is FilterChipVm origin)
            {
                SelectedOrigin = origin;
            }
        });
    }

    public ObservableCollection<AppEntryVm> VisibleEntries { get; } = new();

    /// <summary>盘符筛选：全部 / C: / D: / 未记录。</summary>
    public ObservableCollection<FilterChipVm> Drives { get; } = new();

    /// <summary>来源筛选：全部 / 预装 / 用户安装。</summary>
    public ObservableCollection<FilterChipVm> Origins { get; } = new();

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand OpenLocationCommand { get; }
    public RelayCommand SelectDriveCommand { get; }
    public RelayCommand SelectOriginCommand { get; }

    public FilterChipVm? SelectedOrigin
    {
        get => _selectedOrigin;
        set
        {
            if (Set(ref _selectedOrigin, value))
            {
                foreach (var origin in Origins)
                {
                    origin.IsSelected = ReferenceEquals(origin, value);
                }

                ApplyFilter();
            }
        }
    }

    public FilterChipVm? SelectedDrive
    {
        get => _selectedDrive;
        set
        {
            if (Set(ref _selectedDrive, value))
            {
                foreach (var drive in Drives)
                {
                    drive.IsSelected = ReferenceEquals(drive, value);
                }

                ApplyFilter();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(EmptyText));
                ScanCommand.RaiseCanExecuteChanged();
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

    public AppEntryVm? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public bool IsEmpty => VisibleEntries.Count == 0;

    public string EmptyText => IsBusy
        ? "正在读取已安装程序…"
        : StatusText.Contains("失败", StringComparison.Ordinal)
            ? "读取失败，点“重新读取”再试。"
            : "没有匹配的应用。";

    public int AllCount => _all.Count;

    public string CountText => $"{AllCount} 个应用";

    public string TotalSizeText
    {
        get
        {
            var bytes = _all.Sum(x => x.App.SizeBytes);
            return bytes >= 1L << 30
                ? $"{bytes / 1024d / 1024 / 1024:F1} GB"
                : $"{bytes / 1024d / 1024:F0} MB";
        }
    }

    public void EnsureLoaded()
    {
        if (!_loaded && !IsBusy)
        {
            _ = ScanAsync();
        }
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        StatusText = "正在读取已安装程序…";
        try
        {
            var warnings = new List<string>();
            var list = await Task.Run(() =>
            {
                var merged = new List<InstalledApp>();
                merged.AddRange(_reader.Read(warnings));
                merged.AddRange(new StoreAppReader().Read(warnings));
                return merged;
            });
            _all.Clear();
            Selected = null;
            foreach (var app in list.OrderByDescending(x => x.SizeBytes).ThenBy(x => x.Name))
            {
                _all.Add(new AppEntryVm(app));
            }

            _loaded = true;
            RebuildFilters();
            ApplyFilter();
            StatusText = warnings.Count > 0 ? $"读取警告 {warnings.Count} 条" : "";
        }
        catch (Exception ex)
        {
            StatusText = $"读取失败：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RebuildFilters()
    {
        Origins.Clear();
        Origins.Add(new FilterChipVm("全部", "", _all.Count));
        Origins.Add(new FilterChipVm("预装", "pre", _all.Count(x => x.IsPreinstalled)));
        Origins.Add(new FilterChipVm("可精简", "trim", _all.Count(x => x.App.IsTrimCandidate)));
        Origins.Add(new FilterChipVm("用户安装", "user", _all.Count(x => !x.IsPreinstalled)));
        SelectedOrigin = Origins[0];

        Drives.Clear();
        Drives.Add(new FilterChipVm("全部", "", _all.Count));
        foreach (var group in _all.GroupBy(x => x.DriveKey).Where(g => g.Key != "?").OrderBy(g => g.Key))
        {
            Drives.Add(new FilterChipVm(group.Key, group.Key, group.Count()));
        }

        var unknown = _all.Count(x => x.DriveKey == "?");
        if (unknown > 0)
        {
            Drives.Add(new FilterChipVm("其他", "?", unknown));
        }

        SelectedDrive = Drives[0];
    }

    private void ApplyFilter()
    {
        VisibleEntries.Clear();
        var keyword = _searchText.Trim();
        var drive = _selectedDrive?.Key ?? "";
        var origin = _selectedOrigin?.Key ?? "";
        foreach (var vm in _all)
        {
            if (drive.Length > 0 && vm.DriveKey != drive)
            {
                continue;
            }

            if (origin == "pre" && !vm.IsPreinstalled)
            {
                continue;
            }

            if (origin == "trim" && !vm.App.IsTrimCandidate)
            {
                continue;
            }

            if (origin == "user" && vm.IsPreinstalled)
            {
                continue;
            }

            if (keyword.Length > 0 && !vm.Matches(keyword))
            {
                continue;
            }

            VisibleEntries.Add(vm);
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(AllCount));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(TotalSizeText));
    }

    private void OpenLocation(AppEntryVm? vm)
    {
        var path = vm?.App.InstallLocation;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            MessageBox.Show("该应用没有记录安装目录。", "打开位置", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"无法打开目录：{ex.Message}", "打开位置", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}

public sealed class AppEntryVm : ObservableObject
{
    private bool _isExpanded;

    public AppEntryVm(InstalledApp app)
    {
        App = app;
        var iconCandidate = app.IconPath.Length > 0 ? app.IconPath : app.InstallLocation;
        Icon = AppIconLoader.Load(iconCandidate);
        DetailRows = BuildRows();
    }

    public InstalledApp App { get; }
    public ImageSource? Icon { get; }
    public bool HasIcon => Icon is not null;
    public string Name => App.Name;

    public string Subtitle
    {
        get
        {
            var parts = new List<string>();
            if (App.Version.Length > 0)
            {
                parts.Add("v" + App.Version);
            }

            if (App.Publisher.Length > 0)
            {
                parts.Add(App.Publisher);
            }

            return string.Join(" · ", parts);
        }
    }

    public bool HasSubtitle => Subtitle.Length > 0;

    public string SizeText => App.SizeText;

    /// <summary>
    /// 预装 = Microsoft Store 应用。桌面程序（包括华硕、Realtek 这类随机器带的工具）
    /// 一律算用户安装——按大人要求，厂商软件不计入预装。
    /// </summary>
    public bool IsPreinstalled => App.Source == AppSource.Store;

    public string DriveKey
    {
        get
        {
            var location = App.InstallLocation;
            return location.Length >= 2 && location[1] == ':' && char.IsLetter(location[0])
                ? char.ToUpperInvariant(location[0]) + ":"
                : "?";
        }
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    public IReadOnlyList<DetailRow> DetailRows { get; }

    public bool Matches(string keyword) =>
        Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || App.Publisher.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || App.InstallLocation.Contains(keyword, StringComparison.OrdinalIgnoreCase)
        || App.Version.Contains(keyword, StringComparison.OrdinalIgnoreCase);

    private IReadOnlyList<DetailRow> BuildRows()
    {
        var rows = new List<DetailRow>
        {
            new("来源", App.SourceText),
            new("版本", App.Version.Length > 0 ? App.Version : "未记录"),
            new("发布者", App.Publisher.Length > 0 ? App.Publisher : "未记录"),
            new("占用空间", App.SizeText),
            new("安装位置", App.InstallLocation.Length > 0 ? App.InstallLocation : "未记录"),
            new("安装时间", App.InstalledAtText),
            new("安装范围", App.ScopeText),
        };

        if (App.UninstallString.Length > 0)
        {
            rows.Add(new("卸载命令", App.UninstallString));
        }

        if (App.IsTrimCandidate)
        {
            rows.Add(new("精简建议", "企业版 LTSC 没有这个应用，可按需卸载；卸载在系统设置里完成。"));
        }

        return rows;
    }
}

/// <summary>应用管理页的筛选片（盘符或来源共用）。</summary>
public sealed class FilterChipVm : ObservableObject
{
    private bool _isSelected;

    public FilterChipVm(string label, string key, int count)
    {
        Label = label;
        Key = key;
        Count = count;
    }

    public string Label { get; }
    public string Key { get; }
    public int Count { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public string Display => Count > 0 ? $"{Label} {Count}" : Label;
}
