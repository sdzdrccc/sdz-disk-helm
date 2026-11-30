using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using SdzDiskHelm.Core.Export;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Core.Planning;
using SdzDiskHelm.Core.Rules;
using SdzDiskHelm.Windows.Apps;
using SdzDiskHelm.Windows.Identification;
using SdzDiskHelm.Windows.Init;
using SdzDiskHelm.Windows.Scanning;
using SdzDiskHelm.Windows.Storage;
using SdzDiskHelm.Windows.Volumes;

namespace SdzDiskHelm.App.ViewModels;

public sealed class MainViewModel : ObservableObject, IDisposable
{
    private readonly VolumeEnumerator _volumeEnumerator = new();
    private readonly SpecStore _specStore = new(SpecStore.DefaultDirectory);
    private readonly DirectoryScanner _scanner = new();
    private readonly PlanGenerator _planGenerator = new();
    private readonly DirectoryInitializer _initializer = new();
    private readonly InstalledAppReader _installedReader = new();
    private readonly List<RulePack> _packs = new();

    private List<VolumeRecord> _volumes = new();
    private DiskSpecification _spec = new();
    private List<DirectoryObservation> _observations = new();
    private List<PlanItem> _items = new();
    private ScanMeta? _meta;
    private IReadOnlyList<ApplicationInfo> _installed = Array.Empty<ApplicationInfo>();
    private CancellationTokenSource? _cts;

    private bool _isScanning;
    private bool _hasScanned;
    private string _statusText = "正在初始化…";
    private double _scanPercent;
    private string _completenessText = "";
    private bool _isIncomplete;
    private PlanItem? _selectedItem;
    private string _ruleWarning = "";
    private int _activePage;
    private int _filterIndex;
    private string _scanSummary = "尚未扫描";
    private VolumeFilterVm? _volumeFilter;
    private bool _showAllItems;
    private int _hiddenCount;
    private long _hiddenBytes;
    private double _coveragePercent;
    private int _viewMode;
    private DirNodeVm? _selectedNode;
    private bool _showHiddenFolders = true;
    private string _coverageDetail = "尚未扫描";
    private string _lastScanText = "—";

    public MainViewModel()
    {
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsScanning && HasScanVolumeSelection);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsScanning);
        ExportMarkdownCommand = new RelayCommand(_ => ExportPlan(json: false), _ => HasScanned && _items.Count > 0);
        ExportJsonCommand = new RelayCommand(_ => ExportPlan(json: true), _ => HasScanned && _items.Count > 0);
        InitCommand = new RelayCommand(_ => InitializeDirectories(), _ => !IsScanning && _volumes.Count > 0);
        NavigateCommand = new RelayCommand(p =>
        {
            if (p is not null && int.TryParse(p.ToString(), out var page))
            {
                ActivePage = page;
            }
        });
        FilterCommand = new RelayCommand(p =>
        {
            if (p is not null && int.TryParse(p.ToString(), out var filter))
            {
                FilterIndex = filter;
            }
        });
        OpenDataFolderCommand = new RelayCommand(_ => OpenDataFolder());
        OpenSelectedFolderCommand = new RelayCommand(_ => OpenSelectedFolder(), _ => HasSelection);
        OpenRepoCommand = new RelayCommand(_ => OpenRepository());
        ToggleShowAllCommand = new RelayCommand(_ => ShowAllItems = !ShowAllItems);
        SelectAllVolumesCommand = new RelayCommand(_ => SetAllScanVolumes(true));
        ConfirmItemCommand = new RelayCommand(_ => ConfirmSelectedItem(), _ => CanConfirmSelected);
        ViewCommand = new RelayCommand(p =>
        {
            if (p is not null && int.TryParse(p.ToString(), out var mode))
            {
                ViewMode = mode;
            }
        });
        ClearVolumesCommand = new RelayCommand(_ => SetAllScanVolumes(false));

        LoadRules();
        LoadVolumes();
    }

    public ObservableCollection<VolumeCardVm> VolumeCards { get; } = new();
    public ObservableCollection<PlanItem> Findings { get; } = new();
    public ObservableCollection<MatrixRowVm> Matrix { get; } = new();
    public ObservableCollection<VolumeHeaderVm> MatrixHeaders { get; } = new();
    public ObservableCollection<VolumeFilterVm> VolumeFilters { get; } = new();
    public ObservableCollection<VolumeOptionVm> ScanVolumes { get; } = new();
    public ObservableCollection<DirNodeVm> TreeRoots { get; } = new();

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportMarkdownCommand { get; }
    public RelayCommand ExportJsonCommand { get; }
    public RelayCommand InitCommand { get; }
    public RelayCommand NavigateCommand { get; }
    public RelayCommand FilterCommand { get; }
    public RelayCommand OpenDataFolderCommand { get; }
    public RelayCommand OpenSelectedFolderCommand { get; }
    public RelayCommand OpenRepoCommand { get; }
    public RelayCommand ToggleShowAllCommand { get; }
    public RelayCommand SelectAllVolumesCommand { get; }
    public RelayCommand ConfirmItemCommand { get; }
    public RelayCommand ViewCommand { get; }
    public RelayCommand ClearVolumesCommand { get; }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                RaiseCommands();
                OnPropertyChanged(nameof(ScanButtonText));
            }
        }
    }

    public string ScanButtonText => IsScanning ? "扫描中…" : "开始扫描";

    public bool HasScanVolumeSelection => ScanVolumes.Any(v => v.IsSelected);

    public string ScanScopeText
    {
        get
        {
            var selected = ScanVolumes.Where(v => v.IsSelected).Select(v => v.Letter).ToList();
            return selected.Count == ScanVolumes.Count && ScanVolumes.Count > 0
                ? $"全部 {ScanVolumes.Count} 块"
                : selected.Count == 0
                    ? "未选择"
                    : string.Join("、", selected);
        }
    }

    private void SetAllScanVolumes(bool value)
    {
        foreach (var option in ScanVolumes)
        {
            option.SetSilently(value);
        }

        OnScanSelectionChanged();
    }

    private void OnScanSelectionChanged()
    {
        OnPropertyChanged(nameof(HasScanVolumeSelection));
        OnPropertyChanged(nameof(ScanScopeText));
        ScanCommand.RaiseCanExecuteChanged();
    }

    public bool HasScanned
    {
        get => _hasScanned;
        private set
        {
            if (Set(ref _hasScanned, value))
            {
                RaiseCommands();
                OnPropertyChanged(nameof(MigratableSizeText));
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public double ScanPercent
    {
        get => _scanPercent;
        private set => Set(ref _scanPercent, value);
    }

    public string CompletenessText
    {
        get => _completenessText;
        private set => Set(ref _completenessText, value);
    }

    public bool IsIncomplete
    {
        get => _isIncomplete;
        private set => Set(ref _isIncomplete, value);
    }

    public PlanItem? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (Set(ref _selectedItem, value))
            {
                if (value is not null && !ReferenceEquals(SelectedNode?.Item, value))
                {
                    _selectedNode = null;
                    OnPropertyChanged(nameof(SelectedNode));
                    OnPropertyChanged(nameof(DetailHintText));
                }

                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(CanConfirmSelected));
                OpenSelectedFolderCommand.RaiseCanExecuteChanged();
                ConfirmItemCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public bool HasSelection => _selectedItem is not null;

    public string SpecPath => _specStore.FilePath;

    public string DataDirectory => SpecStore.DefaultDirectory;

    public string RulesDirectory => Path.Combine(SpecStore.DefaultDirectory, "rules");

    public string VersionText
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "0.1.0" : version.ToString(3);
        }
    }

    public string RuleStatusText =>
        _ruleWarning.Length > 0 ? _ruleWarning : $"规则已加载：内置 1 套 · 外部 {Math.Max(0, _packs.Count - 1)} 套";

    public int ActivePage
    {
        get => _activePage;
        set
        {
            if (Set(ref _activePage, value))
            {
                OnPropertyChanged(nameof(PageTitle));
                OnPropertyChanged(nameof(PageSubtitle));
            }
        }
    }

    public string PageTitle => ActivePage switch
    {
        1 => "目录清单",
        2 => "规范矩阵",
        3 => "导出报告",
        4 => "设置与关于",
        _ => "概览",
    };

    public string PageSubtitle => ActivePage switch
    {
        1 => "按建议类型筛选，选中一行查看七问说明。",
        2 => "定义每块盘允许存放的内容类型；系统盘锁定为只放系统内容。",
        3 => "把当前方案导出为 Markdown 或 JSON，交给人工评审或留档。",
        4 => "数据位置、规则包状态与版本信息。",
        _ => "本机固定磁盘的容量概况与扫描入口。",
    };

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

    public VolumeFilterVm? SelectedVolumeFilter
    {
        get => _volumeFilter;
        set
        {
            if (Set(ref _volumeFilter, value))
            {
                ApplyFilter();
            }
        }
    }

    public int MigrateCount => _items.Count(i => i.Action == PlanAction.Migrate);

    public int ReviewCount => _items.Count(i => i.Action == PlanAction.ManualReview);

    public int KeepCount => _items.Count(i => i.Action == PlanAction.Keep);

    public int TotalCount => _items.Count;

    public bool HasFindings => _items.Count > 0;

    public bool IsFilterEmpty => _items.Count > 0 && Findings.Count == 0;

    public bool ShowAllItems
    {
        get => _showAllItems;
        set
        {
            if (Set(ref _showAllItems, value))
            {
                ApplyFilter();
                OnPropertyChanged(nameof(ToggleShowAllText));
            }
        }
    }

    public string ToggleShowAllText => ShowAllItems ? "只看大项" : "显示全部";

    public int HiddenCount => _hiddenCount;

    public long HiddenBytes => _hiddenBytes;

    public bool HasHiddenItems => _hiddenCount > 0;

    public string HiddenSummaryText => _hiddenCount == 0
        ? ""
        : $"已折叠 {_hiddenCount} 个小目录，共 {PlanItem.FormatSize(_hiddenBytes)}";

    public double CoveragePercent => _coveragePercent;

    public string CoverageText => _items.Count == 0 ? "—" : $"{_coveragePercent:0}%";

    public string CoverageDetail => _coverageDetail;

    public string MigratableSizeText =>
        _items.Count == 0 ? "—" : PlanItem.FormatSize(_items.Where(i => i.Action == PlanAction.Migrate).Sum(i => i.Observation.SizeBytes));

    public string ScanSummaryText
    {
        get => _scanSummary;
        private set => Set(ref _scanSummary, value);
    }

    public string LastScanText
    {
        get => _lastScanText;
        private set => Set(ref _lastScanText, value);
    }

    public string VolumeCountText => $"{_volumes.Count} 块";

    public string TotalCapacityText => PlanItem.FormatSize(_volumes.Sum(v => v.TotalBytes));

    public string FreeCapacityText => PlanItem.FormatSize(_volumes.Sum(v => v.FreeBytes));

    private void LoadVolumes()
    {
        try
        {
            _volumes = _volumeEnumerator.Enumerate().ToList();
            _spec = _specStore.LoadOrCreate(_volumes);
            BuildCards();
            BuildMatrix();

            StatusText = _volumes.Count == 0
                ? "未发现可管理的固定 NTFS 卷。"
                : $"已发现 {_volumes.Count} 块固定 NTFS 卷。点击“开始扫描”生成治理方案；扫描只读，不新建或修改任何文件夹。";

            if (_ruleWarning.Length > 0)
            {
                StatusText += " " + _ruleWarning;
            }

            OnPropertyChanged(nameof(VolumeCountText));
            OnPropertyChanged(nameof(TotalCapacityText));
            OnPropertyChanged(nameof(FreeCapacityText));
            OnPropertyChanged(nameof(RuleStatusText));
        }
        catch (Exception ex)
        {
            StatusText = "初始化失败：" + ex.Message;
        }
    }

    private void LoadRules()
    {
        try
        {
            var builtin = BuiltInRulePack.Load();
            var validation = RulePackValidator.Validate(builtin);
            if (validation.IsValid)
            {
                _packs.Add(builtin);
            }
            else
            {
                _ruleWarning = "内置规则包校验失败，已停用。";
            }
        }
        catch (Exception ex)
        {
            _ruleWarning = "内置规则包加载失败：" + ex.Message;
        }

        try
        {
            var loader = new RulePackLoader().Load(Path.Combine(SpecStore.DefaultDirectory, "rules"));
            _packs.AddRange(loader.Packs);
            if (loader.Errors.Count > 0)
            {
                _ruleWarning = $"{loader.Errors.Count} 个外部规则包未通过校验，已拒绝加载。";
            }
        }
        catch (Exception ex)
        {
            _ruleWarning = "外部规则包加载失败：" + ex.Message;
        }
    }

    private void BuildCards()
    {
        VolumeCards.Clear();
        foreach (var volume in _volumes)
        {
            VolumeCards.Add(new VolumeCardVm(volume));
        }

        ScanVolumes.Clear();
        foreach (var volume in _volumes.OrderBy(v => v.DriveLetter))
        {
            ScanVolumes.Add(new VolumeOptionVm(volume, OnScanSelectionChanged));
        }

        var previous = SelectedVolumeFilter?.Id;
        VolumeFilters.Clear();
        VolumeFilters.Add(new VolumeFilterVm("all", "全部磁盘"));
        foreach (var volume in _volumes.OrderBy(v => v.DriveLetter))
        {
            VolumeFilters.Add(new VolumeFilterVm(volume.Id, $"{volume.DriveLetter}:"));
        }

        SelectedVolumeFilter = VolumeFilters.FirstOrDefault(f => f.Id == previous) ?? VolumeFilters[0];
    }

    private void BuildMatrix()
    {
        MatrixHeaders.Clear();
        foreach (var volume in _volumes)
        {
            MatrixHeaders.Add(new VolumeHeaderVm(volume));
        }

        Matrix.Clear();
        var types = new[]
        {
            ContentType.System,
            ContentType.Application,
            ContentType.Game,
            ContentType.Project,
            ContentType.Cache,
            ContentType.UserData,
            ContentType.Media,
            ContentType.Archive,
        };

        foreach (var type in types)
        {
            var cells = _volumes.Select(v => new MatrixCellVm(v, type, OnMatrixChanged)).ToList();
            Matrix.Add(new MatrixRowVm(type, cells));
        }
    }

    private void OnMatrixChanged(VolumeRecord volume, ContentType type, bool allowed)
    {
        if (volume.IsSystem || type == ContentType.System)
        {
            return;
        }

        var policy = _spec.EnsurePolicy(volume.Id);
        policy.DriveLetter = volume.DriveLetter.ToString();

        if (allowed)
        {
            if (!policy.AllowedTypes.Contains(type))
            {
                policy.AllowedTypes.Add(type);
            }
        }
        else
        {
            policy.AllowedTypes.Remove(type);
        }

        volume.SetAllowedTypes(policy.AllowedTypes);
        _specStore.Save(_spec);

        VolumeCards.FirstOrDefault(c => ReferenceEquals(c.Volume, volume))?.RefreshAllowed();

        if (HasScanned)
        {
            RecomputePlan();
        }
    }

    private async Task ScanAsync()
    {
        var selectedVolumes = _volumes
            .Where(v => ScanVolumes.Any(o => o.Id == v.Id && o.IsSelected))
            .ToList();
        if (IsScanning || selectedVolumes.Count == 0)
        {
            if (selectedVolumes.Count == 0)
            {
                StatusText = "请至少勾选一块磁盘。";
            }

            return;
        }

        IsScanning = true;
        HasScanned = false;
        Findings.Clear();
        TreeRoots.Clear();
        SelectedNode = null;
        SelectedItem = null;
        _items.Clear();
        _meta = null;
        _observations = new List<DirectoryObservation>();
        ScanPercent = 0;
        CompletenessText = "";
        IsIncomplete = false;
        _cts = new CancellationTokenSource();

        try
        {
            var candidates = ScanCandidateBuilder.Build(
                selectedVolumes,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            if (candidates.Count == 0)
            {
                StatusText = "没有可扫描的候选目录。";
                return;
            }

            ScanSummaryText = "准备扫描…";
            StatusText =
                $"准备扫描 {candidates.Count} 个目录（{string.Join("、", selectedVolumes.Select(v => $"{v.DriveLetter}:"))}）…";

            try
            {
                _installed = await Task.Run(() => _installedReader.Read(), _cts.Token);
            }
            catch (Exception) when (!_cts.IsCancellationRequested)
            {
                _installed = Array.Empty<ApplicationInfo>();
            }

            var progress = new Progress<ScanProgress>(p =>
            {
                ScanPercent = p.CandidatesTotal == 0
                    ? 0
                    : (double)p.CandidatesDone / p.CandidatesTotal * 100;
                ScanSummaryText = $"{p.CandidatesDone}/{p.CandidatesTotal} 个候选目录";
                StatusText =
                    $"扫描中 {p.CandidatesDone}/{p.CandidatesTotal} · {p.DirectoriesScanned:N0} 个子目录 · " +
                    $"{PlanItem.FormatSize(p.BytesMeasured)} · {Shorten(p.CurrentPath)}";
            });

            var result = await Task.Run(
                () => _scanner.Scan(candidates, progress, _cts.Token),
                _cts.Token);

            _meta = result.Meta;
            _observations = result.Observations;
            if (_observations.Count == 0)
            {
                StatusText = "扫描未产生结果。";
                return;
            }

            ApplyMatches();
            RecomputePlan(updateStatus: false);

            var migrate = _items.Count(i => i.Action == PlanAction.Migrate);
            var manual = _items.Count(i => i.Action == PlanAction.ManualReview);
            ScanPercent = _meta.Cancelled ? ScanPercent : 100;
            IsIncomplete = !_meta.IsComplete;
            CompletenessText = _meta.IsComplete
                ? "扫描完整性：完整"
                : $"扫描完整性：不完整（{_meta.IncompleteReason}）";
            HasScanned = true;

            var seconds = (_meta.FinishedAt - _meta.StartedAt).TotalSeconds;
            ScanSummaryText = $"{_items.Count} 个目录 · {migrate} 条迁移建议 · {manual} 条待人工确认";
            LastScanText = _meta.FinishedAt.ToString("MM-dd HH:mm");
            StatusText = _meta.Cancelled
                ? $"扫描已取消：以下方案基于已完成部分（{_observations.Count} 个目录），结果不完整。"
                : $"扫描完成：{_items.Count} 个目录 · {migrate} 条迁移建议 · {manual} 条待人工确认 · 用时 {seconds:0.0}s";

            ActivePage = 1;
        }
        catch (OperationCanceledException)
        {
            StatusText = "扫描已取消，未生成方案。";
            ScanPercent = 0;
            CompletenessText = "";
            IsIncomplete = false;
        }
        catch (Exception ex)
        {
            StatusText = "扫描失败：" + ex.Message;
        }
        finally
        {
            IsScanning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void ApplyMatches()
    {
        var variables = BuildVariables();
        var matcher = new RuleMatcher(_packs, variables, _installed, _spec.Overrides);
        var describer = new DirectoryDescriber(variables);

        foreach (var observation in _observations)
        {
            observation.MatchedRuleId = null;
            observation.AppId = null;
            observation.AppName = null;
            observation.ContentType = ContentType.Unknown;
            observation.Confidence = Confidence.Unknown;
            observation.Purpose = "";
            observation.MatchEvidence = "";
            observation.Regenerable = false;
            observation.Sensitivity = Sensitivity.Medium;
            observation.Migratable = true;

            var match = matcher.Match(observation);
            if (match is null)
            {
                var described = describer.Describe(observation, _installed);
                if (described is null)
                {
                    continue;
                }

                observation.AppId = described.ApplicationId;
                observation.AppName = described.ApplicationName;
                observation.ContentType = described.ContentType;
                observation.Confidence = described.Confidence;
                observation.Purpose = described.Purpose;
                observation.MatchEvidence = described.Evidence;
                observation.Regenerable = described.Regenerable;
                observation.Sensitivity = described.Sensitivity;
                observation.Migratable = described.Migratable;
                continue;
            }

            observation.MatchedRuleId = match.Rule?.Id;
            observation.AppId = match.ApplicationId;
            observation.AppName = string.IsNullOrWhiteSpace(match.ApplicationName)
                ? observation.DisplayName
                : match.ApplicationName;
            observation.ContentType = match.ContentType;
            observation.Confidence = match.Confidence;
            observation.Purpose = match.Purpose;
            observation.MatchEvidence = match.Evidence;
            observation.Regenerable = match.Regenerable;
            observation.Sensitivity = match.Sensitivity;
            observation.Migratable = match.Migratable;
        }
    }

    private void RecomputePlan(bool updateStatus = true)
    {
        if (_observations.Count == 0)
        {
            return;
        }

        var plan = _planGenerator.Generate(_observations, _volumes, _spec, _packs);
        _items = plan.Items
            .OrderBy(i => i.Action switch
            {
                PlanAction.Migrate => 0,
                PlanAction.ManualReview => 1,
                _ => 2,
            })
            .ThenByDescending(i => i.Observation.SizeBytes)
            .ToList();

        ApplyFilter();

        var coverage = PlanStats.Compute(_items);
        _coveragePercent = coverage.Percent;
        _coverageDetail = coverage.TotalBytes == 0
            ? "尚未扫描"
            : $"已识别 {PlanItem.FormatSize(coverage.KnownBytes)} · 未知 {PlanItem.FormatSize(coverage.UnknownBytes)}";
        OnPropertyChanged(nameof(CoveragePercent));
        OnPropertyChanged(nameof(CoverageText));
        OnPropertyChanged(nameof(CoverageDetail));

        if (SelectedItem is not null && !Findings.Contains(SelectedItem))
        {
            SelectedItem = null;
        }

        OnPropertyChanged(nameof(MigrateCount));
        OnPropertyChanged(nameof(ReviewCount));
        OnPropertyChanged(nameof(KeepCount));
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(HasFindings));
        OnPropertyChanged(nameof(MigratableSizeText));
        OnPropertyChanged(nameof(ScanSummaryText));
        OnPropertyChanged(nameof(RuleStatusText));

        if (updateStatus)
        {
            StatusText = $"规范已更新，方案重新计算：{_items.Count} 个目录。";
        }

        RaiseCommands();
    }

    private void BuildTree(IReadOnlyList<PlanItem> matched)
    {
        TreeRoots.Clear();
        var nodes = new Dictionary<string, DirNodeVm>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in matched)
        {
            var volume = _volumes.FirstOrDefault(v =>
                string.Equals(v.Id, item.Observation.VolumeId, StringComparison.OrdinalIgnoreCase));
            if (volume is null)
            {
                continue;
            }

            var rootKey = volume.RootPath.TrimEnd('\\');
            if (!nodes.TryGetValue(rootKey, out var root))
            {
                root = new DirNodeVm(rootKey, rootKey, isRoot: true);
                nodes[rootKey] = root;
                TreeRoots.Add(root);
            }

            var relative = item.Observation.Path.Length > rootKey.Length
                ? item.Observation.Path[rootKey.Length..].TrimStart('\\')
                : "";
            var parent = root;
            var current = rootKey;

            foreach (var part in relative.Split('\\', StringSplitOptions.RemoveEmptyEntries))
            {
                current += "\\" + part;
                if (!nodes.TryGetValue(current, out var node))
                {
                    node = new DirNodeVm(part, current);
                    nodes[current] = node;
                    parent.Children.Add(node);
                }

                parent = node;
            }

            parent.Item = item;
        }

        foreach (var root in TreeRoots)
        {
            Aggregate(root, 0);
        }
    }

    private static (long Bytes, int Count) Aggregate(DirNodeVm node, int depth)
    {
        long bytes = node.Item?.Observation.SizeBytes ?? 0;
        var count = node.Item is null ? 0 : 1;

        foreach (var child in node.Children)
        {
            var (childBytes, childCount) = Aggregate(child, depth + 1);
            bytes += childBytes;
            count += childCount;
        }

        node.SetTotals(bytes, count);
        node.IsExpanded = depth <= 1 || node.Children.Count == 1;

        if (node.Children.Count > 1)
        {
            var ordered = node.Children
                .OrderByDescending(c => c.Item?.IsDotFolder == true)
                .ThenByDescending(c => c.SizeBytes)
                .ToList();
            node.Children.Clear();
            foreach (var child in ordered)
            {
                node.Children.Add(child);
            }
        }

        return (bytes, count);
    }

    private void ApplyFilter()
    {
        var matched = _items
            .Where(MatchesFilter)
            .Where(i => ShowHiddenFolders || !i.IsDotFolder)
            .OrderBy(i => i.IsDotFolder ? 0 : 1)
            .ToList();

        List<PlanItem> shown;
        if (ShowAllItems)
        {
            shown = matched;
            _hiddenCount = 0;
            _hiddenBytes = 0;
        }
        else
        {
            var compacted = PlanCompactor.Compact(matched);
            shown = compacted.Visible;
            _hiddenCount = compacted.HiddenCount;
            _hiddenBytes = compacted.HiddenBytes;
        }

        Findings.Clear();
        foreach (var item in shown)
        {
            Findings.Add(item);
        }

        BuildTree(matched);

        OnPropertyChanged(nameof(IsFilterEmpty));
        OnPropertyChanged(nameof(HiddenCount));
        OnPropertyChanged(nameof(HiddenBytes));
        OnPropertyChanged(nameof(HasHiddenItems));
        OnPropertyChanged(nameof(HiddenSummaryText));
    }

    private bool MatchesFilter(PlanItem item) =>
        MatchesVolume(item) && FilterIndex switch
        {
            1 => item.Action == PlanAction.Migrate,
            2 => item.Action == PlanAction.ManualReview,
            3 => item.Action == PlanAction.Keep,
            _ => true,
        };

    private bool MatchesVolume(PlanItem item) =>
        SelectedVolumeFilter is null
        || SelectedVolumeFilter.Id == "all"
        || string.Equals(item.Observation.VolumeId, SelectedVolumeFilter.Id, StringComparison.OrdinalIgnoreCase);

    private void ExportPlan(bool json)
    {
        if (!HasScanned || _meta is null || _items.Count == 0)
        {
            MessageBox.Show("请先完成一次扫描。", "导出方案", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "导出治理方案",
            Filter = json ? "JSON 文件 (*.json)|*.json" : "Markdown 文件 (*.md)|*.md",
            FileName = $"disk-plan-{DateTime.Now:yyyyMMdd-HHmm}.{(json ? "json" : "md")}",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var report = new PlanReport
        {
            Specification = _spec,
            Volumes = _volumes,
            Items = _items,
            Scan = _meta,
        };

        var text = json ? JsonExporter.Export(report) : MarkdownExporter.Export(report);
        File.WriteAllText(dialog.FileName, text, new UTF8Encoding(false));
        StatusText = "已导出：" + dialog.FileName;
        MessageBox.Show("方案已导出：\n" + dialog.FileName, "导出完成",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void InitializeDirectories()
    {
        var targets = _volumes
            .Where(v => !v.IsSystem)
            .Select(v => (Volume: v, Roots: _spec.PolicyFor(v.Id)?.RootDirectories ?? new List<string>()))
            .Where(t => t.Roots.Count > 0)
            .ToList();

        if (targets.Count == 0)
        {
            MessageBox.Show("当前规范没有为数据卷配置根目录。", "创建规范空目录",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var lines = targets.Select(t =>
            $"{t.Volume.DriveLetter}:\\  →  {string.Join("、", t.Roots)}");
        var confirm = MessageBox.Show(
            "将在以下位置创建规范空目录：\n\n" + string.Join("\n", lines) +
            "\n\n已存在的空目录会跳过；非空目录会拒绝；任何情况下不覆盖、不移动文件。\n是否继续？",
            "创建规范空目录", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var builder = new StringBuilder();
        foreach (var (volume, roots) in targets)
        {
            var report = _initializer.CreateUnder(volume.RootPath, roots);
            builder.AppendLine(
                $"{volume.DriveLetter}: 新建 {report.CreatedCount} · 跳过 {report.SkippedCount} · " +
                $"拒绝 {report.RefusedCount} · 失败 {report.FailedCount}");
            foreach (var entry in report.Entries.Where(e =>
                         e.Status is InitStatus.RefusedNonEmpty or InitStatus.RefusedInvalid or InitStatus.Failed))
            {
                builder.AppendLine($"  - {entry.Path}：{entry.Message}");
            }
        }

        StatusText = "规范空目录初始化完成。";
        MessageBox.Show(builder.ToString(), "初始化结果", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public int ViewMode
    {
        get => _viewMode;
        set
        {
            if (Set(ref _viewMode, value))
            {
                OnPropertyChanged(nameof(IsListView));
            }
        }
    }

    public bool IsListView => ViewMode == 1;

    public bool ShowHiddenFolders
    {
        get => _showHiddenFolders;
        set
        {
            if (Set(ref _showHiddenFolders, value))
            {
                ApplyFilter();
            }
        }
    }

    public DirNodeVm? SelectedNode
    {
        get => _selectedNode;
        private set
        {
            if (Set(ref _selectedNode, value))
            {
                OnPropertyChanged(nameof(DetailHintText));
            }
        }
    }

    public string DetailHintText => SelectedNode is { Item: null } node
        ? $"{node.FullPath} · 包含 {node.ItemCount} 个已扫描目录，合计 {node.SizeText}。展开或选择其下的子目录查看七问方案。"
        : "选中一条目录，查看七问方案：这是什么、在哪、为什么不符合规范、建议移到哪、置信度与风险、执行前准备、失败后恢复。";

    public void SelectNode(DirNodeVm? node)
    {
        SelectedNode = node;
        SelectedItem = node?.Item;
        OnPropertyChanged(nameof(DetailHintText));
    }

    public bool CanConfirmSelected =>
        SelectedItem is not null && SelectedItem.Confidence != Confidence.Confirmed;

    private void ConfirmSelectedItem()
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        var observation = item.Observation;
        var existing = _spec.Overrides.FirstOrDefault(o =>
            string.Equals(PathVariables.Normalize(o.Path), PathVariables.Normalize(observation.Path),
                StringComparison.OrdinalIgnoreCase));

        if (existing is null)
        {
            existing = new PathOverride { Path = observation.Path };
            _spec.Overrides.Add(existing);
        }

        existing.ApplicationId = observation.AppId ?? "";
        existing.ApplicationName = observation.AppName ?? observation.DisplayName;
        existing.ContentType = observation.ContentType == ContentType.Unknown
            ? ContentType.UserData
            : observation.ContentType;
        existing.Note = "用户确认";

        _specStore.Save(_spec);
        ApplyMatches();
        RecomputePlan(updateStatus: false);
        StatusText = $"已确认归属：{existing.ApplicationName}（下次扫描直接使用）";
    }

    private void OpenSelectedFolder()
    {
        var path = SelectedItem?.Observation.Path;
        if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
        {
            MessageBox.Show("该目录当前不可访问，可能已被移动或删除。", "打开目录",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true,
        });
    }

    private void OpenRepository()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://github.com/sdzdrccc/sdz-disk-helm",
            UseShellExecute = true,
        });
    }

    private void OpenDataFolder()
    {
        try
        {
            if (Directory.Exists(SpecStore.DefaultDirectory))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{SpecStore.DefaultDirectory}\"",
                    UseShellExecute = true,
                });
                return;
            }

            MessageBox.Show(
                "还没有生成过数据目录。\n\n规范文件只在你调整矩阵或导出方案后才会创建：\n" + SpecStore.DefaultDirectory,
                "数据目录尚未创建", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法打开数据目录：" + ex.Message, "打开目录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static Dictionary<string, string> BuildVariables()
    {
        var names = new[]
        {
            "LOCALAPPDATA", "APPDATA", "PROGRAMDATA", "USERPROFILE", "PUBLIC",
            "PROGRAMFILES", "PROGRAMFILES(X86)", "WINDIR", "SYSTEMROOT", "TEMP", "TMP",
        };

        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                variables[name] = value;
            }
        }

        return variables;
    }

    private static string Shorten(string path) =>
        path.Length <= 76 ? path : "…" + path[^72..];

    private void RaiseCommands()
    {
        ScanCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        ExportMarkdownCommand.RaiseCanExecuteChanged();
        ExportJsonCommand.RaiseCanExecuteChanged();
        InitCommand.RaiseCanExecuteChanged();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }
}
