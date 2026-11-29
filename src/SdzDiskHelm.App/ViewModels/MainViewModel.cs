using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using SdzDiskHelm.Core.Export;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Core.Planning;
using SdzDiskHelm.Core.Rules;
using SdzDiskHelm.Windows.Apps;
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

    public MainViewModel()
    {
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsScanning);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsScanning);
        ExportMarkdownCommand = new RelayCommand(_ => ExportPlan(json: false), _ => HasScanned && _items.Count > 0);
        ExportJsonCommand = new RelayCommand(_ => ExportPlan(json: true), _ => HasScanned && _items.Count > 0);
        InitCommand = new RelayCommand(_ => InitializeDirectories(), _ => !IsScanning && _volumes.Count > 0);

        LoadRules();
        LoadVolumes();
    }

    public ObservableCollection<VolumeCardVm> VolumeCards { get; } = new();
    public ObservableCollection<PlanItem> Findings { get; } = new();
    public ObservableCollection<MatrixRowVm> Matrix { get; } = new();
    public ObservableCollection<VolumeHeaderVm> MatrixHeaders { get; } = new();

    public AsyncRelayCommand ScanCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportMarkdownCommand { get; }
    public RelayCommand ExportJsonCommand { get; }
    public RelayCommand InitCommand { get; }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                RaiseCommands();
            }
        }
    }

    public bool HasScanned
    {
        get => _hasScanned;
        private set
        {
            if (Set(ref _hasScanned, value))
            {
                RaiseCommands();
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
                OnPropertyChanged(nameof(HasSelection));
            }
        }
    }

    public bool HasSelection => _selectedItem is not null;

    public string SpecPath => _specStore.FilePath;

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
                : $"已发现 {_volumes.Count} 块固定 NTFS 卷。点击“开始扫描”生成治理方案；扫描只读，不修改文件。";

            if (_ruleWarning.Length > 0)
            {
                StatusText += " " + _ruleWarning;
            }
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
        if (IsScanning || _volumes.Count == 0)
        {
            return;
        }

        IsScanning = true;
        HasScanned = false;
        Findings.Clear();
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
                _volumes,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

            if (candidates.Count == 0)
            {
                StatusText = "没有可扫描的候选目录。";
                return;
            }

            StatusText = $"准备扫描 {candidates.Count} 个目录…";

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
            StatusText = _meta.Cancelled
                ? $"扫描已取消：以下方案基于已完成部分（{_observations.Count} 个目录），结果不完整。"
                : $"扫描完成：{_items.Count} 个目录 · {migrate} 条迁移建议 · {manual} 条待人工确认 · 用时 {seconds:0.0}s";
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
        var matcher = new RuleMatcher(_packs, BuildVariables(), _installed, _spec.Overrides);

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

        Findings.Clear();
        foreach (var item in _items)
        {
            Findings.Add(item);
        }

        if (SelectedItem is not null && !_items.Contains(SelectedItem))
        {
            SelectedItem = null;
        }

        if (updateStatus)
        {
            StatusText = $"规范已更新，方案重新计算：{_items.Count} 个目录。";
        }

        RaiseCommands();
    }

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
