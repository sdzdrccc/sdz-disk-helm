using System.Text;
using System.Text.Json;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Export;
using SdzDiskHelm.Core.Layout;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Core.Planning;
using SdzDiskHelm.Core.Rules;
using SdzDiskHelm.Windows.Apps;
using SdzDiskHelm.Windows.Changes;
using SdzDiskHelm.Windows.Identification;
using SdzDiskHelm.Windows.Defaults;
using SdzDiskHelm.Windows.Init;
using SdzDiskHelm.Windows.Installers;
using SdzDiskHelm.Windows.Scanning;
using SdzDiskHelm.Windows.Startup;
using SdzDiskHelm.Windows.Storage;
using SdzDiskHelm.Windows.Volumes;

var tests = new List<(string Name, Action Body)>
{
    ("卷资格：仅固定 NTFS 卷纳入", VolumeEligibility),
    ("内置规则包通过校验", BuiltinPackValid),
    ("规则包校验：危险内容整包拒绝", ValidatorRejectsDanger),
    ("规则匹配：路径与优先级", MatcherPriorities),
    ("置信度：多强证据与单证据", ConfidenceRules),
    ("规范对照：系统盘与允许类型", SpecEvaluation),
    ("规划器：缓存与用户数据迁移建议", PlannerMigrate),
    ("规划器：未知与不稳定状态不迁移", PlannerManual),
    ("导出：Markdown 七问与 JSON 结构", Exports),
    ("扫描器：大小统计与 Junction 跳过", ScannerBasics),
    ("扫描不写入：不新建文件或文件夹", ScanWritesNothing),
    ("初始化：只创建空目录", InitializerSafety),
    ("规范存储：默认值与往返保存", SpecStoreRoundTrip),
    ("规范存储：未保存前不建目录", SpecStoreLazyDirectory),
    ("方案精简：大项阈值、Top N 与折叠统计", PlanCompaction),
    ("覆盖率：按体积统计已识别与未知", PlanCoverage),
    ("目录识别：位置、签名、exe 元数据与已装应用", DirectoryDescriptions),
    ("默认位置探测：系统文件夹可读", DefaultLocationsProbe),
    ("扫描快照：保存与载入往返", ScanSnapshotRoundTrip),
    ("安装包检查：类型识别与改盘判断", InstallerInspection),
    ("安装包检查：MSI 目录页属性与序列对话框", MsiDirectoryPage),
    ("安装包匹配：本机已安装记录", InstalledAppMatching),
    ("Inno 头指纹：CRC 校验通过才算", InnoHeaderDetection),
    ("NSIS 页面表：标准目录页/自定义页/无目录页", NsisPageTable),
    ("NSIS 自定义界面：路径控件识别", NsisXmlPathPicker),
    ("变更白名单：放行启动项、拒绝未知键与系统任务", ChangePolicyWhitelist),
    ("启动项：StartupApproved 编解码", StartupApprovalCodecTests),
    ("启动项：命令行提取可执行文件", StartupCommandParserTests),
    ("启动项：风险规则三档与可疑判据", StartupRiskRuleTests),
    ("启动项：变更集构建只收可变更项", StartupChangeSetBuilderTests),
    ("变更存储：创建、保存、载入与保留策略", ChangeSetStoreTests),
    ("注册表应用器：写入与撤销逐字节还原", RegistryApplierRoundTrip),
    ("注册表应用器：撤销精确还原原有字节", RegistryApplierRestoresExactBytes),
    ("变更存储：清理不跟随清单里的 Id", PruneDoesNotFollowManifestId),
    ("文件信任：未签名文件与系统签名文件", FileTrustReaderTests),
    ("启动项扫描：临时 Run 项可读出且状态正确", StartupScannerReadsTemporaryRunEntry),
    ("启动项扫描：计划任务与服务只读列表", TaskAndServiceScanTests),
    ("启动项扫描：注册表 Run 同命令去重", StartupDedupTests),
    ("应用管理：已安装程序读取与过滤", InstalledAppListTests),
    ("空间地图：矩形树图布局", TreemapLayoutTests),
    ("助手协议：作业与结果往返", HelperProtocolTests),
    ("执行编排：用户范围应用与撤销", CoordinatorUserScopeTests),
    ("执行编排：UAC 取消零改动", CoordinatorUacCancelLeavesNoChanges),
    ("执行中断：结果文件可合并", CoordinatorRecoveryTests),
    ("执行中断：撤销结果按撤销合并", CoordinatorRecoveryUndoTests),
    ("变更导出：Markdown 含依据与撤销", ChangeSetExportTests),
    ("右键菜单：阻止表与动词白名单", ContextMenuPolicyTests),
    ("右键菜单：禁用写空值、恢复删值", ContextMenuChangeTests),
};

var failed = 0;
foreach (var (name, body) in tests)
{
    try
    {
        body();
        Console.WriteLine($"[PASS] {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"[FAIL] {name}");
        Console.WriteLine("       " + ex.GetType().Name + ": " + ex.Message.Replace("\n", "\n       "));
    }
}

Console.WriteLine();
Console.WriteLine($"{tests.Count - failed}/{tests.Count} 通过");
return failed == 0 ? 0 : 1;

// ---------------------------------------------------------------- tests

static void VolumeEligibility()
{
    Check.True(VolumeRules.IsEligible(DriveType.Fixed, "NTFS", true));
    Check.True(VolumeRules.IsEligible(DriveType.Fixed, "ntfs", true));
    Check.False(VolumeRules.IsEligible(DriveType.Network, "NTFS", true));
    Check.False(VolumeRules.IsEligible(DriveType.Removable, "NTFS", true));
    Check.False(VolumeRules.IsEligible(DriveType.Fixed, "exFAT", true));
    Check.False(VolumeRules.IsEligible(DriveType.Fixed, "NTFS", false));
}

static void BuiltinPackValid()
{
    var pack = BuiltInRulePack.Load();
    var result = RulePackValidator.Validate(pack);
    Check.True(result.IsValid, result.ErrorText);
    Check.True(pack.Rules.Count >= 10);
}

static void ValidatorRejectsDanger()
{
    var pack = new RulePack
    {
        Id = "test.bad",
        Name = "bad",
        Version = "1.0.0",
        License = "WTFPL",
        Rules =
        {
            new PathRule
            {
                Id = "x",
                ApplicationId = "x",
                ApplicationName = "x",
                Match = new MatchSpec { PathPatterns = { @"C:\Windows\tool.exe" } },
            },
            new PathRule
            {
                Id = "x",
                ApplicationId = "x",
                ApplicationName = "x",
                Match = new MatchSpec { PathPatterns = { @"%USERPROFILE%\..\evil" } },
            },
        },
    };

    var result = RulePackValidator.Validate(pack);
    Check.False(result.IsValid);
    Check.True(result.Errors.Any(e => e.Contains("许可证")));
    Check.True(result.Errors.Any(e => e.Contains("盘符")));
    Check.True(result.Errors.Any(e => e.Contains("exe", StringComparison.OrdinalIgnoreCase)));
    Check.True(result.Errors.Any(e => e.Contains("重复")));
    Check.True(result.Errors.Any(e => e.Contains("..")));
}

static void MatcherPriorities()
{
    var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["USERPROFILE"] = @"C:\Users\T",
        ["LOCALAPPDATA"] = @"C:\Users\T\AppData\Local",
        ["APPDATA"] = @"C:\Users\T\AppData\Roaming",
    };

    var builtin = new RulePack
    {
        Id = "b",
        Name = "b",
        Version = "1.0.0",
        License = "MIT",
        Source = RuleSource.Builtin,
        Rules =
        {
            new PathRule
            {
                Id = "parent",
                ApplicationId = "tencent",
                ApplicationName = "Tencent 全家桶",
                Match = new MatchSpec { PathPatterns = { @"%LOCALAPPDATA%\Tencent" } },
                Classification = new Classification { ContentType = ContentType.UserData },
            },
            new PathRule
            {
                Id = "child",
                ApplicationId = "qqbrowser",
                ApplicationName = "QQ 浏览器",
                Match = new MatchSpec { PathPatterns = { @"%LOCALAPPDATA%\Tencent\QQBrowser" } },
                Classification = new Classification { ContentType = ContentType.Cache },
            },
            new PathRule
            {
                Id = "wechat",
                ApplicationId = "wechat",
                ApplicationName = "微信",
                Match = new MatchSpec
                {
                    PathPatterns = { @"%USERPROFILE%\xwechat_files" },
                    DirectorySignatures = { "all_users" },
                },
                Classification = new Classification { ContentType = ContentType.UserData },
            },
        },
    };

    var community = new RulePack
    {
        Id = "c",
        Name = "c",
        Version = "1.0.0",
        License = "MIT",
        Source = RuleSource.Community,
        Rules =
        {
            new PathRule
            {
                Id = "comm",
                ApplicationId = "qqbrowser.comm",
                ApplicationName = "QQ 浏览器（社区）",
                Match = new MatchSpec { PathPatterns = { @"%LOCALAPPDATA%\Tencent\QQBrowser" } },
                Classification = new Classification { ContentType = ContentType.Application },
            },
        },
    };

    var matcher = new RuleMatcher(
        new[] { builtin, community },
        variables,
        Array.Empty<ApplicationInfo>(),
        Array.Empty<PathOverride>());

    var parentObs = Obs(@"C:\Users\T\AppData\Local\Tencent");
    Check.Equal("parent", matcher.Match(parentObs)?.Rule?.Id);

    var childObs = Obs(@"C:\Users\T\AppData\Local\Tencent\QQBrowser");
    var childMatch = matcher.Match(childObs);
    Check.Equal("comm", childMatch?.Rule?.Id);
    Check.Equal(RuleSource.Community, childMatch!.Source);

    var wechatObs = Obs(@"C:\Users\T\xwechat_files", "all_users");
    var wechatMatch = matcher.Match(wechatObs);
    Check.Equal("wechat", wechatMatch?.Rule?.Id);
    Check.Equal(ContentType.UserData, wechatMatch!.ContentType);

    var overrideObs = Obs(@"C:\Users\T\Projects\demo");
    var overrideMatcher = new RuleMatcher(
        new[] { builtin },
        variables,
        Array.Empty<ApplicationInfo>(),
        new[]
        {
            new PathOverride
            {
                Path = @"C:\Users\T\Projects\demo",
                ApplicationId = "demo",
                ApplicationName = "自定项目",
                ContentType = ContentType.Project,
            },
        });
    var overrideMatch = overrideMatcher.Match(overrideObs);
    Check.Equal(RuleSource.User, overrideMatch!.Source);
    Check.Equal(Confidence.Confirmed, overrideMatch.Confidence);
}

static void ConfidenceRules()
{
    var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["USERPROFILE"] = @"C:\Users\T",
        ["LOCALAPPDATA"] = @"C:\Users\T\AppData\Local",
    };

    var pack = new RulePack
    {
        Id = "p",
        Name = "p",
        Version = "1.0.0",
        License = "MIT",
        Source = RuleSource.Builtin,
        Rules =
        {
            new PathRule
            {
                Id = "strong.sig",
                ApplicationId = "a",
                ApplicationName = "A",
                Match = new MatchSpec
                {
                    PathPatterns = { @"%USERPROFILE%\Documents\WeChat Files" },
                    DirectorySignatures = { "All Users" },
                },
                Classification = new Classification { ContentType = ContentType.UserData },
            },
            new PathRule
            {
                Id = "weak",
                ApplicationId = "b",
                ApplicationName = "B",
                Match = new MatchSpec { PathPatterns = { @"%USERPROFILE%\Desktop" } },
                Classification = new Classification { ContentType = ContentType.UserData },
            },
            new PathRule
            {
                Id = "strong",
                ApplicationId = "c",
                ApplicationName = "C",
                Match = new MatchSpec { PathPatterns = { @"%LOCALAPPDATA%\UnrealEngine" } },
                Classification = new Classification { ContentType = ContentType.Cache },
            },
        },
    };

    var matcher = new RuleMatcher(
        new[] { pack },
        variables,
        Array.Empty<ApplicationInfo>(),
        Array.Empty<PathOverride>());

    var strongWithSig = matcher.Match(Obs(@"C:\Users\T\Documents\WeChat Files", "All Users"));
    Check.Equal(Confidence.Confirmed, strongWithSig!.Confidence);

    var weakOnly = matcher.Match(Obs(@"C:\Users\T\Desktop"));
    Check.Equal(Confidence.Probable, weakOnly!.Confidence);

    var singleStrong = matcher.Match(Obs(@"C:\Users\T\AppData\Local\UnrealEngine"));
    Check.Equal(Confidence.Probable, singleStrong!.Confidence);
}

static void SpecEvaluation()
{
    var volumes = SampleVolumes();
    var spec = TestSpec(volumes);
    var system = volumes.First(v => v.DriveLetter == 'C');
    var data = volumes.First(v => v.DriveLetter == 'D');

    var cache = Obs(@"C:\Users\T\AppData\Local\Temp");
    cache.VolumeId = system.Id;
    cache.ContentType = ContentType.Cache;
    cache.Confidence = Confidence.Probable;

    Check.False(SpecEvaluator.IsCompliant(cache, system, out var reason));
    Check.True(reason.Contains("系统盘"));

    cache.VolumeId = data.Id;
    Check.True(SpecEvaluator.IsCompliant(cache, data, out _));

    var unknown = Obs(@"C:\Users\T\Unknown");
    Check.False(SpecEvaluator.IsCompliant(unknown, system, out _));
}

static void PlannerMigrate()
{
    var volumes = SampleVolumes();
    var spec = TestSpec(volumes);
    var generator = new PlanGenerator();

    var cache = ObsSized(@"C:\Users\T\AppData\Local\UnrealEngine", 2L * 1024 * 1024 * 1024);
    cache.VolumeId = "vol-c";
    cache.ContentType = ContentType.Cache;
    cache.Confidence = Confidence.Probable;
    cache.Regenerable = true;

    var userData = ObsSized(@"C:\Users\T\xwechat_files", 3L * 1024 * 1024 * 1024, "all_users");
    userData.VolumeId = "vol-c";
    userData.ContentType = ContentType.UserData;
    userData.Confidence = Confidence.Confirmed;
    userData.Sensitivity = Sensitivity.High;
    userData.AppId = "tencent.wechat";
    userData.AppName = "微信（新版）";

    var dotCache = ObsSized(@"C:\Users\T\.gradle", 512L * 1024 * 1024);
    dotCache.VolumeId = "vol-c";
    dotCache.ContentType = ContentType.Cache;
    dotCache.Confidence = Confidence.Probable;
    dotCache.Regenerable = true;

    var chineseOnly = ObsSized(@"C:\Users\T\某应用数据", 100L * 1024 * 1024);
    chineseOnly.VolumeId = "vol-c";
    chineseOnly.ContentType = ContentType.UserData;
    chineseOnly.Confidence = Confidence.Probable;
    chineseOnly.AppName = "某应用";

    var result = generator.Generate(new[] { cache, userData, chineseOnly, dotCache }, volumes, spec, Array.Empty<RulePack>());
    var dotItem = result.Items.First(i => i.Observation == dotCache);
    var cacheItem = result.Items.First(i => i.Observation == cache);
    var dataItem = result.Items.First(i => i.Observation == userData);
    var hashItem = result.Items.First(i => i.Observation == chineseOnly);

    Check.Equal(PlanAction.Migrate, cacheItem.Action);
    Check.Equal('D', cacheItem.TargetDriveLetter);
    Check.Equal(RiskLevel.Low, cacheItem.Risk);
    Check.True(cacheItem.TargetPath!.StartsWith(@"D:\", StringComparison.Ordinal));

    Check.Equal(PlanAction.Migrate, dataItem.Action);
    Check.Equal('E', dataItem.TargetDriveLetter);
    Check.Equal(RiskLevel.High, dataItem.Risk);
    Check.True(dataItem.PreconditionsText.Contains("备份"));

    // 目标路径只用 ASCII：应用标识优先，无标识时退化为稳定短哈希。
    Check.True(IsAscii(cacheItem.TargetPath!));
    Check.True(dataItem.TargetPath!.EndsWith(@"\tencent-wechat", StringComparison.Ordinal), dataItem.TargetPath!);
    Check.True(IsAscii(hashItem.TargetPath!), hashItem.TargetPath!);
    Check.True(hashItem.TargetPath!.Contains(@"\app-"), hashItem.TargetPath!);

    // 点开头的目录要被标记出来，普通目录不标。
    Check.True(dotItem.IsDotFolder, "点开头目录应标记为隐藏");
    Check.False(cacheItem.IsDotFolder, "普通目录不应标记为隐藏");
}

static void PlannerManual()
{
    var volumes = SampleVolumes();
    var spec = TestSpec(volumes);
    var generator = new PlanGenerator();

    var unknown = ObsSized(@"C:\Users\T\Mystery", 100);
    unknown.VolumeId = "vol-c";
    var busy = ObsSized(@"C:\Users\T\Busy", 100);
    busy.VolumeId = "vol-c";
    busy.ContentType = ContentType.Cache;
    busy.Confidence = Confidence.Probable;
    busy.ScanState = ScanState.Busy;

    var result = generator.Generate(new[] { unknown, busy }, volumes, spec, Array.Empty<RulePack>());
    Check.Equal(PlanAction.ManualReview, result.Items[0].Action);
    Check.True(result.Items[0].WhyNotCompliant.Contains("未识别"));
    Check.Equal(PlanAction.ManualReview, result.Items[1].Action);
    Check.True(result.Items[1].WhyNotCompliant.Contains("占用"));
}

static void Exports()
{
    var volumes = SampleVolumes();
    var spec = TestSpec(volumes);
    var generator = new PlanGenerator();

    var cache = ObsSized(@"C:\Users\T\AppData\Local\Temp", 1024);
    cache.VolumeId = "vol-c";
    cache.ContentType = ContentType.Cache;
    cache.Confidence = Confidence.Probable;
    cache.Regenerable = true;

    var result = generator.Generate(new[] { cache }, volumes, spec, Array.Empty<RulePack>());
    var report = new PlanReport
    {
        Specification = spec,
        Volumes = volumes,
        Items = result.Items,
        Scan = new ScanMeta
        {
            StartedAt = DateTimeOffset.Now,
            FinishedAt = DateTimeOffset.Now,
            CandidatesTotal = 1,
            CandidatesCompleted = 1,
        },
    };

    var markdown = MarkdownExporter.Export(report);
    Check.True(markdown.Contains("这是什么"));
    Check.True(markdown.Contains("为什么不符合规范"));
    Check.True(markdown.Contains("失败后恢复"));
    Check.True(markdown.Contains("扫描完整性：完整"));

    var json = JsonExporter.Export(report);
    using var doc = JsonDocument.Parse(json);
    Check.Equal(1, doc.RootElement.GetProperty("items").GetArrayLength());
    Check.Equal("Migrate", doc.RootElement.GetProperty("items")[0].GetProperty("action").GetString());
}

static void ScannerBasics()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-scan-" + Guid.NewGuid().ToString("N"));
    var outside = Path.Combine(Path.GetTempPath(), "sdz-scan-out-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    Directory.CreateDirectory(Path.Combine(root, "sub"));
    Directory.CreateDirectory(Path.Combine(root, "sub", "deep"));
    Directory.CreateDirectory(outside);

    File.WriteAllBytes(Path.Combine(root, "a.txt"), new byte[100]);
    File.WriteAllBytes(Path.Combine(root, "sub", "b.bin"), new byte[200]);
    File.WriteAllBytes(Path.Combine(root, "sub", "deep", "c.bin"), new byte[300]);
    File.WriteAllBytes(Path.Combine(outside, "big.bin"), new byte[5000]);

    var junction = Path.Combine(root, "link");
    var created = TryCreateJunction(junction, outside);

    try
    {
        var before = CountFiles(root);
        var scanner = new DirectoryScanner();
        var result = scanner.Scan(
            new[] { new ScanCandidate { Path = root, VolumeId = "test" } },
            null,
            CancellationToken.None);

        var obs = result.Observations.Single();
        Check.Equal(600L, obs.SizeBytes);
        Check.Equal(3, obs.FileCount);
        Check.Equal(2, obs.DirectoryCount);
        if (created)
        {
            Check.Equal(1, obs.SkippedLinks);
            Check.False(result.Meta.IsComplete);
        }

        Check.Equal(before, CountFiles(root));
    }
    finally
    {
        if (created && Directory.Exists(junction))
        {
            Directory.Delete(junction);
        }

        Directory.Delete(root, recursive: true);
        Directory.Delete(outside, recursive: true);
    }
}

static void InitializerSafety()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-init-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);

    try
    {
        Directory.CreateDirectory(Path.Combine(root, "EmptyExisting"));
        Directory.CreateDirectory(Path.Combine(root, "NonEmpty"));
        File.WriteAllText(Path.Combine(root, "NonEmpty", "x.txt"), "x");

        var initializer = new DirectoryInitializer();
        var report = initializer.CreateUnder(root, new[] { "NewRoot", "EmptyExisting", "NonEmpty", "..", "bad/name" });

        Check.Equal(1, report.CreatedCount);
        Check.Equal(1, report.SkippedCount);
        Check.True(report.Entries.Any(e => e.Status == InitStatus.RefusedNonEmpty));
        Check.Equal(2, report.Entries.Count(e => e.Status == InitStatus.RefusedInvalid));
        Check.True(Directory.Exists(Path.Combine(root, "NewRoot")));
        Check.True(File.Exists(Path.Combine(root, "NonEmpty", "x.txt")));
    }
    finally
    {
        Directory.Delete(root, recursive: true);
    }
}

static void SpecStoreRoundTrip()
{
    var dir = Path.Combine(Path.GetTempPath(), "sdz-spec-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var volumes = SampleVolumes();

    try
    {
        var store = new SpecStore(dir);
        var spec = store.LoadOrCreate(volumes);
        Check.Equal(3, spec.Volumes.Count);
        Check.True(volumes.First(v => v.DriveLetter == 'C').AllowedTypes.SetEquals(new[] { ContentType.System }));

        var dPolicy = spec.PolicyFor(volumes.First(v => v.DriveLetter == 'D').Id)!;
        dPolicy.AllowedTypes = new List<ContentType> { ContentType.Cache };
        store.Save(spec);

        var reloaded = store.LoadOrCreate(SampleVolumes());
        var d = reloaded.Volumes.First(v => v.DriveLetter == "D");
        Check.Equal(1, d.AllowedTypes.Count);
        Check.Equal(ContentType.Cache, d.AllowedTypes[0]);
    }
    finally
    {
        Directory.Delete(dir, recursive: true);
    }
}

static void PlanCompaction()
{
    var items = new List<PlanItem>();

    for (var i = 0; i < 3; i++)
    {
        var obs = ObsSized($@"C:\Data\migrate-{i}", 1024L * 1024);
        obs.ContentType = ContentType.UserData;
        items.Add(new PlanItem { Observation = obs, Action = PlanAction.Migrate });
    }

    for (var i = 0; i < 2; i++)
    {
        var obs = ObsSized($@"C:\Data\big-{i}", 300L * 1024 * 1024);
        obs.ContentType = ContentType.Cache;
        items.Add(new PlanItem { Observation = obs, Action = PlanAction.ManualReview });
    }

    for (var i = 0; i < 35; i++)
    {
        var obs = ObsSized($@"C:\Data\small-{i}", 10L * 1024 * 1024);
        items.Add(new PlanItem { Observation = obs, Action = PlanAction.ManualReview });
    }

    var compacted = PlanCompactor.Compact(items, topCount: 10, bigItemThreshold: 200L * 1024 * 1024);

    Check.Equal(13, compacted.Visible.Count);
    Check.Equal(27, compacted.HiddenCount);
    Check.Equal(27L * 10 * 1024 * 1024, compacted.HiddenBytes);
    Check.True(compacted.Visible.Any(i => i.Action == PlanAction.Migrate), "迁移建议不应被折叠");
}

static void PlanCoverage()
{
    var items = new List<PlanItem>();
    for (var i = 0; i < 3; i++)
    {
        var obs = ObsSized($@"C:\Data\known-{i}", 1024L * 1024);
        obs.ContentType = ContentType.UserData;
        items.Add(new PlanItem { Observation = obs, Action = PlanAction.Keep });
    }

    for (var i = 0; i < 2; i++)
    {
        var obs = ObsSized($@"C:\Data\knownbig-{i}", 300L * 1024 * 1024);
        obs.ContentType = ContentType.Cache;
        items.Add(new PlanItem { Observation = obs, Action = PlanAction.ManualReview });
    }

    for (var i = 0; i < 35; i++)
    {
        var obs = ObsSized($@"C:\Data\unknown-{i}", 10L * 1024 * 1024);
        items.Add(new PlanItem { Observation = obs, Action = PlanAction.ManualReview });
    }

    var coverage = PlanStats.Compute(items);
    Check.Equal(603L * 1024 * 1024, coverage.KnownBytes);
    Check.Equal(350L * 1024 * 1024, coverage.UnknownBytes);
    Check.True(Math.Abs(coverage.Percent - 63.27) < 0.05, $"覆盖率应约 63.27%，实际 {coverage.Percent:0.00}");
}

static void DirectoryDescriptions()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-desc-" + Guid.NewGuid().ToString("N"));
    var local = Path.Combine(root, "Local");
    var roaming = Path.Combine(root, "Roaming");
    var profile = Path.Combine(root, "Profile");
    var docs = Path.Combine(profile, "Documents");
    Directory.CreateDirectory(local);
    Directory.CreateDirectory(roaming);
    Directory.CreateDirectory(docs);

    try
    {
        var browser = Path.Combine(roaming, "SomeBrowser");
        Directory.CreateDirectory(browser);
        File.WriteAllText(Path.Combine(browser, "History"), "x");
        File.WriteAllText(Path.Combine(browser, "Cookies"), "x");

        var project = Path.Combine(docs, "MyProject");
        Directory.CreateDirectory(Path.Combine(project, ".git"));

        var cache = Path.Combine(local, "Cachy");
        Directory.CreateDirectory(Path.Combine(cache, "Cache"));
        Directory.CreateDirectory(Path.Combine(cache, "GPUCache"));

        var locationOnly = Path.Combine(local, "HuyaLive");
        Directory.CreateDirectory(locationOnly);

        var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["LOCALAPPDATA"] = local,
            ["APPDATA"] = roaming,
            ["USERPROFILE"] = profile,
        };
        var describer = new DirectoryDescriber(variables);

        DirectoryObservation ObsAt(string path) => new() { Path = path };

        var browserResult = describer.Describe(ObsAt(browser), Array.Empty<ApplicationInfo>());
        Check.True(browserResult is not null, "浏览器目录应有推断结果");
        Check.Equal(ContentType.UserData, browserResult!.ContentType);
        Check.Equal(Confidence.Probable, browserResult.Confidence);

        var projectResult = describer.Describe(ObsAt(project), Array.Empty<ApplicationInfo>());
        Check.True(projectResult is not null, "项目目录应有推断结果");
        Check.Equal(ContentType.Project, projectResult!.ContentType);

        var cacheResult = describer.Describe(ObsAt(cache), Array.Empty<ApplicationInfo>());
        Check.True(cacheResult is not null, "缓存目录应有推断结果");
        Check.Equal(ContentType.Cache, cacheResult!.ContentType);
        Check.True(cacheResult.Regenerable, "缓存目录应标记可重建");

        var locationResult = describer.Describe(ObsAt(locationOnly), Array.Empty<ApplicationInfo>());
        Check.True(locationResult is not null, "位置推断应有结果");
        Check.Equal("HuyaLive", locationResult!.ApplicationName);
        Check.Equal(ContentType.UserData, locationResult.ContentType);
        Check.Equal(Confidence.Possible, locationResult.Confidence);

        var installed = new List<ApplicationInfo>
        {
            new() { Id = "acme", DisplayName = "Acme Player", InstallLocation = "" },
        };
        var acmeDir = Path.Combine(root, "Elsewhere", "AcmePlayer");
        Directory.CreateDirectory(acmeDir);
        var installedResult = describer.Describe(ObsAt(acmeDir), installed);
        Check.True(installedResult is not null, "已装应用名称应能匹配");
        Check.Equal("Acme Player", installedResult!.ApplicationName);
        Check.Equal(Confidence.Probable, installedResult.Confidence);

        var notepad = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "notepad.exe");
        if (File.Exists(notepad))
        {
            var exeDir = Path.Combine(local, "Programs", "NoteApp");
            Directory.CreateDirectory(exeDir);
            File.Copy(notepad, Path.Combine(exeDir, "notepad.exe"));
            var exeResult = describer.Describe(ObsAt(exeDir), Array.Empty<ApplicationInfo>());
            Check.True(exeResult is not null, "含 exe 的目录应有结果");
            Check.Equal(ContentType.Application, exeResult!.ContentType);
            Check.Equal(Confidence.Probable, exeResult.Confidence);
            Check.True(exeResult.ApplicationName.Length > 0, "应从 exe 元数据取得产品名");
        }
    }
    finally
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

static void DefaultLocationsProbe()
{
    var items = new DefaultLocationProbe().Probe();
    Check.True(items.Count >= 4, $"至少应探测到 4 处默认位置，实际 {items.Count}");
    Check.True(items.All(i => i.Name.Length > 0 && i.Category.Length > 0), "每项都应有名称与分类");
    Check.True(items.Any(i => i.Name == "下载"), "应包含下载文件夹");

    var onSystem = items.Count(i => i.Exists && i.IsOnSystemDrive);
    var offSystem = items.Count(i => i.Exists && !i.IsOnSystemDrive);
    Check.Equal(items.Count(i => i.Exists), onSystem + offSystem);
}

static void ScanSnapshotRoundTrip()
{
    var file = Path.Combine(Path.GetTempPath(), "sdz-snap-" + Guid.NewGuid().ToString("N") + ".json");
    var store = new ScanSnapshotStore(file);
    Check.True(store.Load() is null, "初始不应有快照");

    try
    {
        var obs = ObsSized(@"C:\Data\App", 123L * 1024 * 1024, "aaa", "bbb");
        obs.VolumeId = "vol-c";
        obs.ContentType = ContentType.UserData;
        obs.Confidence = Confidence.Probable;
        obs.AppName = "示例应用";

        store.Save(new ScanSnapshot
        {
            Meta = new ScanMeta
            {
                StartedAt = DateTimeOffset.Now.AddSeconds(-10),
                FinishedAt = DateTimeOffset.Now,
                CandidatesTotal = 5,
                CandidatesCompleted = 5,
            },
            Observations = new List<DirectoryObservation> { obs },
            ScannedVolumeIds = new List<string> { "vol-c" },
        });

        var loaded = store.Load();
        Check.True(loaded is not null, "应能载入快照");
        Check.Equal(1, loaded!.Observations.Count);
        Check.Equal(@"C:\Data\App", loaded.Observations[0].Path);
        Check.Equal(2, loaded.Observations[0].ChildNames.Count);
        Check.Equal("示例应用", loaded.Observations[0].AppName);
        Check.Equal(ContentType.UserData, loaded.Observations[0].ContentType);
        Check.Equal(5, loaded.Meta.CandidatesTotal);
        Check.Equal(1, loaded.ScannedVolumeIds.Count);
        Check.True(loaded.SavedAt != default, "保存时应记录保存时间");
    }
    finally
    {
        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }
}

static void InstallerInspection()
{
    var dir = Path.Combine(Path.GetTempPath(), "sdz-inst-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var inspector = new InstallerInspector();

    try
    {
        var inno = Path.Combine(dir, "setup-inno.exe");
        File.WriteAllText(inno, "prefix Inno Setup Setup Data SelectDirLabel suffix");
        var r1 = inspector.Inspect(inno);
        Check.True(r1.Success, "应能读取 exe");
        Check.True(r1.Kind.Contains("Inno"), r1.Kind);
        Check.Equal(DriveChoice.GuiSelectable, r1.Choice);
        Check.True(r1.ChangeMethod.Contains("选择目标位置"), r1.ChangeMethod);
        Check.True(r1.Evidence.Count > 0, "应给出逐条依据");
        Check.True(r1.Evidence.Any(e => e.Contains("Inno", StringComparison.OrdinalIgnoreCase)),
            string.Join(" | ", r1.Evidence));

        var userInno = Path.Combine(dir, "setup-inno-user.exe");
        File.WriteAllText(userInno,
            "Inno Setup Setup Data (6.1.0) (u) <requestedExecutionLevel level=\"asInvoker\" uiAccess=\"false\" />");
        var rInnoUser = inspector.Inspect(userInno);
        Check.Equal(DriveChoice.GuiSelectable, rInnoUser.Choice);
        Check.True(rInnoUser.Kind.Contains("用户级"), rInnoUser.Kind);

        var nsis = Path.Combine(dir, "setup-nsis.exe");
        File.WriteAllText(nsis, "Nullsoft Install System v3");
        var r2 = inspector.Inspect(nsis);
        Check.True(r2.Kind.Contains("NSIS"), r2.Kind);
        Check.Equal(DriveChoice.Unknown, r2.Choice);
        Check.True(r2.ChangeMethod.Contains("以安装向导为准"), r2.ChangeMethod);

        var squirrel = Path.Combine(dir, "setup-squirrel.exe");
        File.WriteAllText(squirrel, "Squirrel.Windows Update.exe");
        var r3 = inspector.Inspect(squirrel);
        Check.Equal(DriveChoice.NotChangeable, r3.Choice);
        Check.True(r3.ChangeMethod.Contains("无法更改"), r3.ChangeMethod);

        var msix = Path.Combine(dir, "app.msix");
        File.WriteAllText(msix, "PK");
        var r4 = inspector.Inspect(msix);
        Check.True(r4.Kind.Contains("MSIX"), r4.Kind);
        Check.Equal(DriveChoice.NotChangeable, r4.Choice);

        var adminNsis = Path.Combine(dir, "setup-admin.exe");
        File.WriteAllText(adminNsis,
            "Nullsoft Install System v3 <requestedExecutionLevel level=\"requireAdministrator\" uiAccess=\"false\" />");
        var rAdmin = inspector.Inspect(adminNsis);
        Check.Equal(DriveChoice.Unknown, rAdmin.Choice);
        Check.True(rAdmin.Kind.Contains("机器级"), rAdmin.Kind);

        var userNsis = Path.Combine(dir, "setup-user.exe");
        File.WriteAllText(userNsis,
            "Nullsoft Install System v3 <requestedExecutionLevel level=\"asInvoker\" uiAccess=\"false\" />");
        var rNsisUser = inspector.Inspect(userNsis);
        Check.Equal(DriveChoice.Unknown, rNsisUser.Choice);
        Check.True(rNsisUser.Kind.Contains("用户级"), rNsisUser.Kind);

        var userSetup = Path.Combine(dir, "CursorUserSetup-x64-3.24.9.exe");
        File.WriteAllText(userSetup, "per-user install only");
        var rUser = inspector.Inspect(userSetup);
        Check.Equal(DriveChoice.Unknown, rUser.Choice);
        Check.True(rUser.Kind.Contains("UserSetup"), rUser.Kind);

        var userSetupNsis = Path.Combine(dir, "AppUserSetup-x64.exe");
        File.WriteAllBytes(userSetupNsis, BuildNsisHeader(new[] { 6, 2, 3 }));
        var rUserNsis = inspector.Inspect(userSetupNsis);
        Check.Equal(DriveChoice.GuiSelectable, rUserNsis.Choice);

        var unknown = Path.Combine(dir, "mystery.exe");
        File.WriteAllText(unknown, "nothing recognizable here");
        var r5 = inspector.Inspect(unknown);
        Check.True(r5.Kind.Contains("未识别"), r5.Kind);
        Check.Equal(DriveChoice.Unknown, r5.Choice);

        // InstallShield 的目录页在安装脚本里，静态读不到：保持“不确定”，但要给出明确提示。
        var installShield = Path.Combine(dir, "is-setup.exe");
        File.WriteAllText(installShield, "InstallShield Wizard Setup Launcher setup.inx");
        var rIs = inspector.Inspect(installShield);
        Check.True(rIs.Kind.Contains("InstallShield"), rIs.Kind);
        Check.Equal(DriveChoice.Unknown, rIs.Choice);
        Check.True(rIs.ChangeMethod.Contains("静默"), rIs.ChangeMethod);
        Check.True(rIs.Evidence.Any(e => e.Contains("InstallShield")), string.Join(" | ", rIs.Evidence));

        // 英文单词里的 "nsis"（如 consisted）不应误判成 NSIS。
        var word = Path.Combine(dir, "english.exe");
        File.WriteAllText(word, "the language consisted of many words");
        var rWord = inspector.Inspect(word);
        Check.True(rWord.Kind.Contains("未识别"), rWord.Kind);

        var tauri = Path.Combine(dir, "tauri-installer.exe");
        File.WriteAllText(tauri,
            "get_default_install_path targetDir installDir /D= /SILENT installer");
        var rTauri = inspector.Inspect(tauri);
        Check.Equal(DriveChoice.GuiSelectable, rTauri.Choice);
        Check.True(rTauri.Kind.Contains("自定义"), rTauri.Kind);

        var missing = inspector.Inspect(Path.Combine(dir, "nope.exe"));
        Check.False(missing.Success, "不存在的文件应失败");

        Check.True(InstallerInspector.IsInstallerFile("setup.exe"));
        Check.True(InstallerInspector.IsInstallerFile("a.msi"));
        Check.True(InstallerInspector.IsInstallerFile("b.MSIX"));
        Check.False(InstallerInspector.IsInstallerFile("notes.txt"));
        Check.False(InstallerInspector.IsInstallerFile("folder.zip"));
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static void InstalledAppMatching()
{
    var apps = new List<ApplicationInfo>
    {
        new() { Id = "a", DisplayName = "aDrive", InstallLocation = "D:\\zxc\\aDrive" },
        new() { Id = "b", DisplayName = "Quickwork", InstallLocation = "C:\\Users\\x\\AppData\\Local\\Programs\\quickwork" },
        new() { Id = "c", DisplayName = "Cursor", InstallLocation = "C:\\Users\\x\\AppData\\Local\\Programs\\cursor" },
        new() { Id = "d", DisplayName = "BitComet 2.12", InstallLocation = "C:\\Program Files\\BitComet" },
    };

    var adrive = InstalledAppMatcher.Find("C:\\dl\\ADrive_Setup.exe", "", apps);
    Check.True(adrive is not null && adrive.App.DisplayName == "aDrive", "应匹配 aDrive");

    var quick = InstalledAppMatcher.Find("C:\\dl\\quickwork-1.2.3-setup.exe", "", apps);
    Check.True(quick is not null && quick.App.DisplayName == "Quickwork", "应匹配 Quickwork");

    var cursor = InstalledAppMatcher.Find("C:\\dl\\CursorUserSetup-x64-3.24.9.exe", "", apps);
    Check.True(cursor is not null && cursor.App.DisplayName == "Cursor", "应匹配 Cursor");

    var bitcomet = InstalledAppMatcher.Find("C:\\dl\\setup.exe", "BitComet", apps);
    Check.True(bitcomet is not null && bitcomet.App.DisplayName.StartsWith("BitComet"), "应按产名匹配");

    var none = InstalledAppMatcher.Find("C:\\dl\\random-tool.exe", "", apps);
    Check.True(none is null, "无关文件不应匹配");

    var noise = InstalledAppMatcher.Find("C:\\dl\\setup.exe", "Nullsoft Install System", apps);
    Check.True(noise is null, "setup/NSIS 这类通用名不应匹配");
}

static void InnoHeaderDetection()
{
    var dir = Path.Combine(Path.GetTempPath(), "sdz-inno-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    try
    {
        var signature = Encoding.ASCII.GetBytes("Inno Setup Setup Data (6.1.0) (u)");
        var header = new byte[64];
        signature.CopyTo(header, 0);

        var size = 128u;
        var body = new byte[size];
        var payload = new byte[73 + size];
        header.CopyTo(payload, 0);
        payload[64] = 0; // expected CRC 占位
        BitConverter.GetBytes(size).CopyTo(payload, 68);
        payload[72] = 1;
        var crc = Crc32(payload, 68, 5);
        BitConverter.GetBytes(crc).CopyTo(payload, 64);
        body.CopyTo(payload, 73);

        var good = Path.Combine(dir, "good.exe");
        File.WriteAllBytes(good, payload);
        Check.True(InnoHeaderProbe.HasSetupData(good), "CRC 正确时应识别为 Inno");

        var bad = Path.Combine(dir, "bad.exe");
        var broken = (byte[])payload.Clone();
        broken[64] ^= 0xFF;
        File.WriteAllBytes(bad, broken);
        Check.False(InnoHeaderProbe.HasSetupData(bad), "CRC 错误时不应识别");

        var nsis = Path.Combine(dir, "nsis.exe");
        File.WriteAllText(nsis, "Nullsoft Install System v3");
        Check.False(InnoHeaderProbe.HasSetupData(nsis), "NSIS 文件不应识别为 Inno");
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    static uint Crc32(byte[] buffer, int offset, int count)
    {
        var crc = 0xFFFFFFFFu;
        for (var i = 0; i < count; i++)
        {
            crc ^= buffer[offset + i];
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}

static void MsiDirectoryPage()
{
    var dir = Path.Combine(Path.GetTempPath(), "sdz-msi-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var inspector = new InstallerInspector();
    try
    {
        // WiX 常见写法：目录页绑定的属性名放在 WIXUI_INSTALLDIR，
        // INSTALLDIR / INSTALLFOLDER 本身在建包时为空，安装时才由界面写入。
        var wix = Path.Combine(dir, "wix.msi");
        CreateMsi(wix,
            "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) NOT NULL PRIMARY KEY `Property`)",
            "INSERT INTO `Property` (`Property`,`Value`) VALUES ('WIXUI_INSTALLDIR','INSTALLFOLDER')",
            "CREATE TABLE `Control` (`Dialog_` CHAR(72) NOT NULL, `Control` CHAR(50) NOT NULL, `Type` CHAR(20) NOT NULL, `X` INTEGER NOT NULL, `Y` INTEGER NOT NULL, `Width` INTEGER NOT NULL, `Height` INTEGER NOT NULL, `Attributes` LONG NOT NULL, `Property` CHAR(72), `Text` CHAR(0) LOCALIZABLE, `Control_Next` CHAR(50), `Help` CHAR(50) LOCALIZABLE PRIMARY KEY `Dialog_`, `Control`)",
            "INSERT INTO `Control` (`Dialog_`,`Control`,`Type`,`X`,`Y`,`Width`,`Height`,`Attributes`,`Property`,`Text`,`Control_Next`,`Help`) VALUES ('InstallDirDlg','Folder','PathEdit',0,0,0,0,0,'INSTALLFOLDER','','','')");
        var r1 = inspector.Inspect(wix);
        Check.True(r1.Kind.Contains("MSI"), r1.Kind);
        Check.Equal(DriveChoice.GuiSelectable, r1.Choice);
        Check.True(r1.Evidence.Any(e => e.Contains("WIXUI_INSTALLDIR")), string.Join(" | ", r1.Evidence));
        Check.True(r1.Evidence.Any(e => e.Contains("PathEdit")), string.Join(" | ", r1.Evidence));

        // 老式写法：没有 WIXUI_INSTALLDIR，靠 InstallUISequence 里挂的 InstallDirDlg 判断（列名是 Dialog_）。
        var seq = Path.Combine(dir, "seq.msi");
        CreateMsi(seq,
            "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) NOT NULL PRIMARY KEY `Property`)",
            "INSERT INTO `Property` (`Property`,`Value`) VALUES ('INSTALLDIR','C:\\Program Files\\Demo')",
            "CREATE TABLE `InstallUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT, `Dialog_` CHAR(72), `Cost` INTEGER PRIMARY KEY `Action`)",
            "INSERT INTO `InstallUISequence` (`Action`,`Condition`,`Sequence`,`Dialog_`,`Cost`) VALUES ('InstallDirDlgSeq','',100,'InstallDirDlg',0)");
        var r2 = inspector.Inspect(seq);
        Check.Equal(DriveChoice.GuiSelectable, r2.Choice);

        // 控件表里有浏览页，但界面序列没挂它（例如只带不显示的对话框）：不算能在界面选盘。
        var hidden = Path.Combine(dir, "hidden.msi");
        CreateMsi(hidden,
            "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` CHAR(0) NOT NULL PRIMARY KEY `Property`)",
            "INSERT INTO `Property` (`Property`,`Value`) VALUES ('INSTALLDIR','C:\\Program Files\\Demo')",
            "CREATE TABLE `Control` (`Dialog_` CHAR(72) NOT NULL, `Control` CHAR(50) NOT NULL, `Type` CHAR(20) NOT NULL, `X` INTEGER NOT NULL, `Y` INTEGER NOT NULL, `Width` INTEGER NOT NULL, `Height` INTEGER NOT NULL, `Attributes` LONG NOT NULL, `Property` CHAR(72), `Text` CHAR(0) LOCALIZABLE, `Control_Next` CHAR(50), `Help` CHAR(50) LOCALIZABLE PRIMARY KEY `Dialog_`, `Control`)",
            "INSERT INTO `Control` (`Dialog_`,`Control`,`Type`,`X`,`Y`,`Width`,`Height`,`Attributes`,`Property`,`Text`,`Control_Next`,`Help`) VALUES ('BrowseDlg','PathEdit','PathEdit',0,0,0,0,0,'INSTALLDIR','','','')",
            "CREATE TABLE `InstallUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT, `Dialog_` CHAR(72), `Cost` INTEGER PRIMARY KEY `Action`)",
            "INSERT INTO `InstallUISequence` (`Action`,`Condition`,`Sequence`,`Dialog_`,`Cost`) VALUES ('ProgressDlgSeq','',100,'ProgressDlg',0)");
        var r3 = inspector.Inspect(hidden);
        Check.Equal(DriveChoice.CommandLineOnly, r3.Choice);
        Check.False(r3.Evidence.Any(e => e.Contains("PathEdit")), string.Join(" | ", r3.Evidence));
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static void CreateMsi(string path, params string[] sqls)
{
    var type = Type.GetTypeFromProgID("WindowsInstaller.Installer");
    if (type is null)
    {
        throw new InvalidOperationException("Windows Installer COM 不可用");
    }

    dynamic installer = Activator.CreateInstance(type)!;
    dynamic db = installer.OpenDatabase(path, 3);
    try
    {
        foreach (var sql in sqls)
        {
            dynamic view = db.OpenView(sql);
            try
            {
                view.Execute(null);
            }
            finally
            {
                view.Close();
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(view);
            }
        }

        db.Commit();
    }
    finally
    {
        // MSI 数据库打开期间独占文件，必须显式释放，后面才能被 Inspector 只读打开。
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(db);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(installer);
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }
}

static void NsisPageTable()
{
    var dir = Path.Combine(Path.GetTempPath(), "sdz-nsis-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var inspector = new InstallerInspector();
    try
    {
        var withDir = Path.Combine(dir, "dir.exe");
        File.WriteAllBytes(withDir, BuildNsisHeader(new[] { 6, 2, 3, 5 }));
        var r1 = inspector.Inspect(withDir);
        Check.Equal(DriveChoice.GuiSelectable, r1.Choice);
        Check.True(r1.Detail.Contains("标准目录页"), r1.Detail);
        Check.True(r1.Evidence.Any(e => e.Contains("标准目录页")), string.Join(" | ", r1.Evidence));

        var custom = Path.Combine(dir, "custom.exe");
        File.WriteAllBytes(custom, BuildNsisHeader(new[] { 6, 3, 5 }));
        var r2 = inspector.Inspect(custom);
        Check.Equal(DriveChoice.Unknown, r2.Choice);
        Check.True(r2.ChangeMethod.Contains("自定义界面"), r2.ChangeMethod);

        var none = Path.Combine(dir, "none.exe");
        File.WriteAllBytes(none, BuildNsisHeader(new[] { 3, 5 }));
        var r3 = inspector.Inspect(none);
        Check.Equal(DriveChoice.CommandLineOnly, r3.Choice);
        Check.True(r3.Detail.Contains("无目录页"), r3.Detail);

        var protectedExe = Path.Combine(dir, "protected.exe");
        File.WriteAllBytes(protectedExe, BuildNsisHeader(new[] { 6, 3 }, flags: 0x70));
        var r4 = inspector.Inspect(protectedExe);
        Check.Equal(DriveChoice.Unknown, r4.Choice);
        Check.True(r4.Detail.Contains("头标志异常"), r4.Detail);
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static void NsisXmlPathPicker()
{
    var withPath = """
        <Window>
          <Label text="安装路径：" />
          <RichEdit name="edit_path" readonly="true" />
          <Button name="custom_path" text="更改" />
        </Window>
        """;
    var (ok, evidence) = NsisFileExtractor.DetectPathPicker(withPath);
    Check.True(ok, "中文安装路径应识别");
    Check.True(evidence.Length > 0, evidence);

    var english = """<Window><Button name="InstallPathBrowse" text="Browse..." /></Window>""";
    Check.True(NsisFileExtractor.DetectPathPicker(english).HasPicker, "英文路径控件应识别");

    var plain = """<Window><Label text="欢迎使用" /><Button name="install" text="一键安装" /></Window>""";
    Check.False(NsisFileExtractor.DetectPathPicker(plain).HasPicker, "普通界面不应误报");

    Check.True(NsisFileExtractor.DetectPathLabels("安装路径：").Found, "头字符串里的安装路径应识别");
    Check.False(NsisFileExtractor.DetectPathLabels("正在安装，请稍候").Found, "普通安装文案不应误报");
}

static byte[] BuildNsisHeader(int[] wndprocIds, int flags = 0)
{
    const int pageOffset = 300;
    var header = new byte[pageOffset + wndprocIds.Length * 64];
    WriteInt(header, 0, 0);
    WriteInt(header, 4, pageOffset);
    WriteInt(header, 8, wndprocIds.Length);
    for (var i = 0; i < wndprocIds.Length; i++)
    {
        WriteInt(header, pageOffset + i * 64, 100 + i);
        WriteInt(header, pageOffset + i * 64 + 4, wndprocIds[i]);
    }

    var file = new byte[32 + header.Length];
    WriteInt(file, 0, flags);
    WriteInt(file, 4, unchecked((int)0xDEADBEEF));
    WriteInt(file, 8, 0x6C6C754E);
    WriteInt(file, 12, 0x74666F73);
    WriteInt(file, 16, 0x74736E49);
    WriteInt(file, 20, header.Length);
    WriteInt(file, 24, 4 + header.Length);
    WriteInt(file, 28, header.Length);
    header.CopyTo(file, 32);
    return file;

    static void WriteInt(byte[] target, int offset, int value)
    {
        target[offset] = (byte)value;
        target[offset + 1] = (byte)(value >> 8);
        target[offset + 2] = (byte)(value >> 16);
        target[offset + 3] = (byte)(value >> 24);
    }
}

// ---------------------------------------------------------------- helpers

static void ScanWritesNothing()
{
    var parent = Path.Combine(Path.GetTempPath(), "sdz-ro-" + Guid.NewGuid().ToString("N"));
    var root = Path.Combine(parent, "vol");
    Directory.CreateDirectory(Path.Combine(root, "sub"));
    File.WriteAllBytes(Path.Combine(root, "a.txt"), new byte[64]);
    File.WriteAllBytes(Path.Combine(root, "sub", "b.bin"), new byte[128]);

    try
    {
        var before = SnapshotTree(parent);
        new DirectoryScanner().Scan(
            new[] { new ScanCandidate { Path = root, VolumeId = "ro" } },
            null,
            CancellationToken.None);
        Check.Equal(before, SnapshotTree(parent));
    }
    finally
    {
        Directory.Delete(parent, recursive: true);
    }
}

static void SpecStoreLazyDirectory()
{
    var dir = Path.Combine(Path.GetTempPath(), "sdz-lazy-" + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new SpecStore(dir);
        Check.False(Directory.Exists(dir), "构造 SpecStore 不应创建目录");

        var spec = store.LoadOrCreate(SampleVolumes());
        Check.False(Directory.Exists(dir), "只读取规范不应创建目录");

        store.Save(spec);
        Check.True(Directory.Exists(dir), "保存规范时才按需创建目录");
        Check.True(File.Exists(store.FilePath));
    }
    finally
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}

static string SnapshotTree(string path) =>
    string.Join("\n", Directory
        .EnumerateFileSystemEntries(path, "*", SearchOption.AllDirectories)
        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));

static DirectoryObservation Obs(string path, params string[] childNames)
{
    var obs = new DirectoryObservation { Path = path };
    obs.ChildNames.AddRange(childNames);
    return obs;
}

static DirectoryObservation ObsSized(string path, long size, params string[] childNames)
{
    var obs = new DirectoryObservation { Path = path, SizeBytes = size };
    obs.ChildNames.AddRange(childNames);
    return obs;
}

static List<VolumeRecord> SampleVolumes() => new()
{
    new VolumeRecord { Id = "vol-c", DriveLetter = 'C', FileSystem = "NTFS", TotalBytes = 300L << 30, FreeBytes = 80L << 30, IsSystem = true },
    new VolumeRecord { Id = "vol-d", DriveLetter = 'D', FileSystem = "NTFS", TotalBytes = 650L << 30, FreeBytes = 300L << 30 },
    new VolumeRecord { Id = "vol-e", DriveLetter = 'E', FileSystem = "NTFS", TotalBytes = 900L << 30, FreeBytes = 400L << 30 },
};

static DiskSpecification TestSpec(IReadOnlyList<VolumeRecord> volumes)
{
    var spec = SpecStore.CreateDefault(volumes);
    SpecStore.Apply(spec, volumes);
    return spec;
}

static bool IsAscii(string text) => text.All(c => c < 128);

static int CountFiles(string root) =>
    Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Count();

static bool TryCreateJunction(string link, string target)
{
    try
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c mklink /J \"{link}\" \"{target}\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        process.WaitForExit(10000);
        return process.ExitCode == 0 && Directory.Exists(link);
    }
    catch
    {
        return false;
    }
}

static void ChangePolicyWhitelist()
{
    var allowed = new ChangeTarget
    {
        Kind = ChangeKind.StartupApproval,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.CurrentUser,
            View = RegistryViewKind.Default,
            KeyPath = ChangePolicy.StartupApprovedRun,
            ValueName = "SampleApp",
        },
    };
    Check.True(ChangePolicy.IsAllowed(allowed, out var reason), reason);

    var badKey = new ChangeTarget
    {
        Kind = ChangeKind.StartupApproval,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.CurrentUser,
            View = RegistryViewKind.Default,
            KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run",
            ValueName = "SampleApp",
        },
    };
    Check.False(ChangePolicy.IsAllowed(badKey, out _));

    var badKind = new ChangeTarget { Kind = ChangeKind.AppxRemove };
    Check.False(ChangePolicy.IsAllowed(badKind, out _));

    var systemTask = new ChangeTarget
    {
        Kind = ChangeKind.ScheduledTaskState,
        ScheduledTask = new ScheduledTaskTarget { TaskPath = @"\Microsoft\Windows\Defrag\ScheduledDefrag" },
    };
    Check.False(ChangePolicy.IsAllowed(systemTask, out _));

    var userTask = new ChangeTarget
    {
        Kind = ChangeKind.ScheduledTaskState,
        ScheduledTask = new ScheduledTaskTarget { TaskPath = @"\SdzTest\Updater" },
    };
    Check.True(ChangePolicy.IsAllowed(userTask, out reason), reason);

    var pathLikeValueName = new ChangeTarget
    {
        Kind = ChangeKind.StartupApproval,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.CurrentUser,
            View = RegistryViewKind.Default,
            KeyPath = ChangePolicy.StartupApprovedRun,
            ValueName = @"C:\Program Files\X\a.exe",
        },
    };
    Check.True(ChangePolicy.IsAllowed(pathLikeValueName, out reason), reason);

    var unknownKind = new ChangeTarget { Kind = ChangeKind.Unknown };
    Check.False(ChangePolicy.IsAllowed(unknownKind, out _));

    var doubledTask = new ChangeTarget
    {
        Kind = ChangeKind.ScheduledTaskState,
        ScheduledTask = new ScheduledTaskTarget { TaskPath = @"\\Foo\\Bar" },
    };
    Check.False(ChangePolicy.IsAllowed(doubledTask, out _));

    var scopeHiveMismatch = new ChangeItem
    {
        Title = "自启开关",
        Kind = ChangeKind.StartupApproval,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.LocalMachine,
                View = RegistryViewKind.Registry64,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = "SampleApp",
            },
        },
        After = new ChangeValue { Exists = true },
    };
    Check.False(ChangePolicy.IsAllowed(scopeHiveMismatch, out _));

    var scopeViewMismatch = new ChangeItem
    {
        Title = "自启开关",
        Kind = ChangeKind.StartupApproval,
        Scope = ChangeScope.AllUsers,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.LocalMachine,
                View = RegistryViewKind.Default,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = "SampleApp",
            },
        },
        After = new ChangeValue { Exists = true },
    };
    Check.False(ChangePolicy.IsAllowed(scopeViewMismatch, out _));

    var kindMismatch = new ChangeItem
    {
        Title = "类型不一致",
        Kind = ChangeKind.ScheduledTaskState,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.CurrentUser,
                View = RegistryViewKind.Default,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = "SampleApp",
            },
        },
        After = new ChangeValue { Exists = true },
    };
    Check.False(ChangePolicy.IsAllowed(kindMismatch, out _));

    var allUsersItem = new ChangeItem
    {
        Title = "自启开关",
        Kind = ChangeKind.StartupApproval,
        Scope = ChangeScope.AllUsers,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.LocalMachine,
                View = RegistryViewKind.Registry64,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = "SampleApp",
            },
        },
        After = new ChangeValue { Exists = true },
    };
    Check.True(ChangePolicy.IsAllowed(allUsersItem, out reason), reason);
    Check.True(allUsersItem.RequiresAdmin, "全用户注册表变更需提权");

    // 批准表键缺失时只允许在这三个白名单键上创建。
    Check.True(ChangePolicy.IsApprovedKeyPath(ChangePolicy.StartupApprovedRun), "Run 批准表应允许建键");
    Check.True(ChangePolicy.IsApprovedKeyPath(ChangePolicy.StartupApprovedRun32), "Run32 批准表应允许建键");
    Check.True(ChangePolicy.IsApprovedKeyPath(ChangePolicy.StartupApprovedFolder), "StartupFolder 批准表应允许建键");
    Check.False(
        ChangePolicy.IsApprovedKeyPath(@"Software\Microsoft\Windows\CurrentVersion\Run"),
        "Run 启动项键不应允许建键");
    Check.False(ChangePolicy.IsApprovedKeyPath(""), "空键路径不应允许建键");

    var currentUserTaskItem = new ChangeItem
    {
        Title = "禁用计划任务",
        Kind = ChangeKind.ScheduledTaskState,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.ScheduledTaskState,
            ScheduledTask = new ScheduledTaskTarget { TaskPath = @"\SdzTest\Updater" },
        },
        After = new ChangeValue { Exists = false, Integer = 1 },
    };
    Check.True(ChangePolicy.IsAllowed(currentUserTaskItem, out reason), reason);
    Check.True(currentUserTaskItem.RequiresAdmin, "计划任务变更需提权");

    Check.False(ChangePolicy.IsAllowed((ChangeItem)null!, out _));
}

static void StartupApprovalCodecTests()
{
    var disabled = StartupApprovalCodec.Create(false);
    Check.Equal(12, disabled.Length);
    Check.Equal((byte)0x03, disabled[0]);
    Check.True(StartupApprovalCodec.TryDecode(disabled, out var enabled));
    Check.False(enabled);

    var enabledBytes = StartupApprovalCodec.Create(true);
    Check.Equal((byte)0x02, enabledBytes[0]);
    Check.True(StartupApprovalCodec.TryDecode(enabledBytes, out enabled));
    Check.True(enabled);

    Check.True(StartupApprovalCodec.TryDecode(new byte[] { 0x06, 0, 0 }, out enabled));
    Check.True(enabled);
    Check.False(StartupApprovalCodec.TryDecode(new byte[] { 0x09 }, out _));
    Check.False(StartupApprovalCodec.TryDecode(null, out _));
}

static void StartupCommandParserTests()
{
    Check.Equal(@"C:\Program Files\App\app.exe",
        StartupCommandParser.ExtractExecutable(@"""C:\Program Files\App\app.exe"" --min"));
    Check.Equal(@"C:\Program Files\App\app.exe",
        StartupCommandParser.ExtractExecutable(@"C:\Program Files\App\app.exe --min"));
    Check.Equal(@"C:\Windows\System32\rundll32.exe",
        StartupCommandParser.ExtractExecutable(@"C:\Windows\System32\rundll32.exe shell32.dll,Control_RunDLL"));
    Check.True(StartupCommandParser.ExtractExecutable("") is null);
}

static void StartupRiskRuleTests()
{
    var low = StartupRiskRules.Evaluate(new StartupRiskInput
    {
        Scope = ChangeScope.CurrentUser,
        Source = StartupSource.RegistryRun,
        Signature = SignatureState.SignedTrusted,
        ExecutablePath = @"C:\Program Files\App\app.exe",
        ExecutableExists = true,
        Command = "\"C:\\Program Files\\App\\app.exe\" --min",
        Name = "App",
    });
    Check.Equal(SdkRiskLow(), low);

    var medium = StartupRiskRules.Evaluate(new StartupRiskInput
    {
        Scope = ChangeScope.AllUsers,
        Source = StartupSource.RegistryRun,
        Signature = SignatureState.SignedTrusted,
        ExecutablePath = @"C:\Program Files\App\app.exe",
        ExecutableExists = true,
        Command = "\"C:\\Program Files\\App\\app.exe\"",
        Name = "App",
    });
    Check.Equal(SdkRiskMedium(), medium);

    var high = StartupRiskRules.Evaluate(new StartupRiskInput
    {
        Scope = ChangeScope.CurrentUser,
        Source = StartupSource.RegistryRun,
        Signature = SignatureState.Unsigned,
        ExecutablePath = @"C:\Users\me\AppData\Local\Temp\svc.exe",
        ExecutableExists = true,
        Command = "\"C:\\Users\\me\\AppData\\Local\\Temp\\svc.exe\"",
        Name = "Windows Security Update",
    });
    Check.Equal(SdkRiskHigh(), high);

    var interpreter = StartupRiskRules.Evaluate(new StartupRiskInput
    {
        Scope = ChangeScope.CurrentUser,
        Source = StartupSource.RegistryRun,
        Signature = SignatureState.SignedTrusted,
        ExecutablePath = @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe",
        ExecutableExists = true,
        Command = @"powershell -File C:\Users\me\start.ps1",
        Name = "PowerShell",
    });
    Check.Equal(SdkRiskHigh(), interpreter);
}

static RiskLevel SdkRiskLow() => RiskLevel.Low;
static RiskLevel SdkRiskMedium() => RiskLevel.Medium;
static RiskLevel SdkRiskHigh() => RiskLevel.High;

static void StartupChangeSetBuilderTests()
{
    var entries = new List<StartupEntry>
    {
        EntryFor("A", enabled: true, canToggle: true),
        EntryFor("B", enabled: false, canToggle: true),
        EntryFor("C", enabled: true, canToggle: false),
    };

    var set = StartupChangeSetBuilder.Build(entries, enable: false);
    Check.Equal(2, set.Items.Count);
    Check.True(set.Items.All(i => i.State == ChangeItemState.Pending));
    Check.True(set.Items.All(i => i.After.Exists));
    Check.True(set.Items.All(i => i.After.Binary is { Length: 12 }));
    Check.True(set.Items.All(i => !i.RequiresAdmin), "当前用户启动项审批变更无需提权");

    // 当前用户计划任务：Scope 虽是 CurrentUser，但执行端要 UAC，前提条件文案必须与 RequiresAdmin 同口径。
    var taskSet = StartupChangeSetBuilder.Build(new[] { EntryForTask("Updater") }, enable: false);
    var taskItem = taskSet.Items.Single();
    Check.True(taskItem.RequiresAdmin, "当前用户计划任务变更需提权");
    Check.True(taskItem.Preconditions.Any(p => p.Contains("UAC")), "计划任务前提条件应提示 UAC");
    Check.False(taskItem.Preconditions.Any(p => p.Contains("无需管理员权限")), "计划任务前提条件不得声称无需管理员权限");

    static StartupEntry EntryFor(string name, bool enabled, bool canToggle) => new()
    {
        Id = name,
        Name = name,
        Command = @"C:\Windows\System32\cmd.exe",
        Source = StartupSource.RegistryRun,
        Scope = ChangeScope.CurrentUser,
        IsEnabled = enabled,
        CanToggle = canToggle,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.CurrentUser,
                View = RegistryViewKind.Default,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = name,
            },
        },
    };

    static StartupEntry EntryForTask(string name) => new()
    {
        Id = name,
        Name = name,
        Command = @"C:\Windows\System32\schtasks.exe /Change /TN \SdzTest\Updater",
        Source = StartupSource.ScheduledTask,
        Scope = ChangeScope.CurrentUser,
        IsEnabled = true,
        CanToggle = true,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.ScheduledTaskState,
            ScheduledTask = new ScheduledTaskTarget { TaskPath = @"\SdzTest\Updater" },
        },
    };
}

static void ChangeSetStoreTests()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-changes-" + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new ChangeSetStore(root);
        var first = store.Create(new ChangeSet
        {
            Feature = "test",
            CreatedAt = DateTimeOffset.Now.AddMinutes(-3),
        });
        Check.True(Directory.Exists(store.BackupDirectory(first.Id)));
        Check.True(File.Exists(Path.Combine(root, first.Id, "changeset.json")));

        first.Status = ChangeSetStatus.Succeeded;
        store.Save(first);
        Check.Equal(ChangeSetStatus.Succeeded, store.Load(first.Id)!.Status);

        var second = store.Create(new ChangeSet
        {
            Feature = "test",
            CreatedAt = DateTimeOffset.Now.AddMinutes(-2),
        });
        var third = store.Create(new ChangeSet
        {
            Feature = "test",
            CreatedAt = DateTimeOffset.Now.AddMinutes(-1),
        });
        second.Pinned = true;
        store.Save(second);
        store.Prune(keep: 1);
        Check.True(store.Load(second.Id) is not null, "锁定项不应被清理");
        Check.True(store.Load(first.Id) is null, "最旧项应被清理");
        Check.True(store.Load(third.Id) is not null, "最新项应保留");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static void RegistryApplierRoundTrip()
{
    var valueName = "SdzDiskHelmTest-" + Guid.NewGuid().ToString("N");
    var backup = Path.Combine(Path.GetTempPath(), "sdz-apply-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(backup);
    var item = new ChangeItem
    {
        Title = "test",
        Kind = ChangeKind.StartupApproval,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.CurrentUser,
                View = RegistryViewKind.Default,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = valueName,
            },
        },
        Before = new ChangeValue { Exists = false },
        After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(false) },
    };

    try
    {
        var applier = new ChangeItemApplier();
        applier.Apply(item, backup);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun))
        {
            var raw = key?.GetValue(valueName) as byte[];
            Check.True(raw is not null);
            Check.True(StartupApprovalCodec.TryDecode(raw, out var enabled));
            Check.False(enabled);
        }

        applier.Undo(item, backup);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun))
        {
            Check.True(key?.GetValue(valueName) is null, "撤销后应删除测试值");
        }
    }
    finally
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
        if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
    }
}

static void RegistryApplierRestoresExactBytes()
{
    var valueName = "SdzDiskHelmTest-" + Guid.NewGuid().ToString("N");
    var backup = Path.Combine(Path.GetTempPath(), "sdz-apply-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(backup);
    var original = new byte[] { 0x03, 0x00, 0x00, 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };
    var item = new ChangeItem
    {
        Title = "exact-bytes",
        Kind = ChangeKind.StartupApproval,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.CurrentUser,
                View = RegistryViewKind.Default,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = valueName,
            },
        },
        Before = new ChangeValue { Exists = true, Binary = original },
        After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(true) },
    };

    try
    {
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun, writable: true))
        {
            Check.True(key is not null, "缺少启动项审批注册表键");
            key!.SetValue(valueName, original, Microsoft.Win32.RegistryValueKind.Binary);
        }

        var applier = new ChangeItemApplier();
        applier.Apply(item, backup);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun))
        {
            var raw = key?.GetValue(valueName) as byte[];
            Check.True(raw is not null, "应用后应写入值");
            Check.True(raw!.AsSpan().SequenceEqual(item.After.Binary!), "应用后应为 After 的字节");
        }

        var backups = Directory.GetFiles(backup, "*.before.json");
        Check.Equal(1, backups.Length);
        var saved = ChangeJson.Deserialize<ChangeValue>(File.ReadAllText(backups[0], Encoding.UTF8));
        Check.True(saved is not null, "备份文件应可反序列化");
        Check.True(saved!.Binary is not null && saved.Binary.AsSpan().SequenceEqual(original),
            "备份应记录原始 12 字节");

        applier.Undo(item, backup);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun))
        {
            var raw = key?.GetValue(valueName) as byte[];
            Check.True(raw is not null, "撤销后应还原值");
            Check.True(raw!.AsSpan().SequenceEqual(original), "撤销后应逐字节还原原始字节");
        }
    }
    finally
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
        if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
    }
}

static void PruneDoesNotFollowManifestId()
{
    var parent = Path.Combine(Path.GetTempPath(), "sdz-prune-" + Guid.NewGuid().ToString("N"));
    var root = Path.Combine(parent, "root");
    var victim = Path.Combine(parent, "victim");
    var victimFile = Path.Combine(victim, "important.txt");
    Directory.CreateDirectory(root);
    Directory.CreateDirectory(victim);
    File.WriteAllText(victimFile, "keep me");

    try
    {
        // 伪造清单：目录名是 A，但 JSON 里的 Id 指向上级目录的兄弟 victim。
        var forged = Path.Combine(root, "A");
        Directory.CreateDirectory(forged);
        File.WriteAllText(
            Path.Combine(forged, "changeset.json"),
            ChangeJson.Serialize(new ChangeSet
            {
                Id = @"..\victim",
                CreatedAt = DateTimeOffset.Now.AddDays(-30),
            }),
            new UTF8Encoding(false));

        var store = new ChangeSetStore(root);
        var older = store.Create(new ChangeSet { Feature = "test", CreatedAt = DateTimeOffset.Now.AddMinutes(-2) });
        var newest = store.Create(new ChangeSet { Feature = "test", CreatedAt = DateTimeOffset.Now.AddMinutes(-1) });

        store.Prune(keep: 1);

        Check.True(Directory.Exists(victim), "清理不得跟随清单 Id 删到兄弟目录");
        Check.True(File.Exists(victimFile), "清理不得跟随清单 Id 删到兄弟目录里的文件");
        Check.False(Directory.Exists(forged), "最旧集合目录应按枚举路径清理");
        Check.True(store.Load(newest.Id) is not null, "最新集合应保留");
        Check.True(store.Load(older.Id) is null, "较早的非锁定集合应被清理");
    }
    finally
    {
        if (Directory.Exists(parent)) Directory.Delete(parent, recursive: true);
    }
}

static void FileTrustReaderTests()
{
    var temp = Path.Combine(Path.GetTempPath(), "sdz-trust-" + Guid.NewGuid().ToString("N") + ".txt");
    File.WriteAllText(temp, "not signed");
    var locked = Path.Combine(Path.GetTempPath(), "sdz-trust-lock-" + Guid.NewGuid().ToString("N") + ".bin");
    File.WriteAllText(locked, "locked");
    var missing = Path.Combine(Path.GetTempPath(), "sdz-trust-missing-" + Guid.NewGuid().ToString("N") + ".exe");
    try
    {
        var reader = new FileTrustReader();
        Check.Equal(SignatureState.Unsigned, reader.Read(temp));
        var systemFile = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        Check.True(reader.Read(systemFile) is SignatureState.SignedUntrusted or SignatureState.SignedTrusted);
        Check.True(reader.ReadPublisher(systemFile).Contains("Microsoft", StringComparison.OrdinalIgnoreCase));

        // 非法入参、不存在路径、目录路径 ⇒ Unknown，不能误报 Unsigned
        Check.Equal(SignatureState.Unknown, reader.Read(null));
        Check.Equal(SignatureState.Unknown, reader.Read(""));
        Check.Equal(SignatureState.Unknown, reader.Read("   "));
        Check.Equal(SignatureState.Unknown, reader.Read(missing));
        Check.Equal(SignatureState.Unknown, reader.Read(Path.GetTempPath()));

        // 独占锁（IO 失败）⇒ Unknown，不能误报 Unsigned
        using (var hold = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Check.Equal(SignatureState.Unknown, reader.Read(locked));
        }

        Check.Equal("", reader.ReadPublisher(null));
        Check.Equal("", reader.ReadPublisher(missing));
    }
    finally
    {
        File.Delete(temp);
        File.Delete(locked);
    }
}

static void StartupScannerReadsTemporaryRunEntry()
{
    var valueName = "SdzDiskHelmScanTest-" + Guid.NewGuid().ToString("N");
    var command = @"""C:\Windows\System32\cmd.exe"" /c exit";
    var runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    try
    {
        using (var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKey))
        {
            run!.SetValue(valueName, command, Microsoft.Win32.RegistryValueKind.String);
        }

        using (var approved = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ChangePolicy.StartupApprovedRun))
        {
            approved!.SetValue(valueName, StartupApprovalCodec.Create(false), Microsoft.Win32.RegistryValueKind.Binary);
        }

        var scanner = new StartupScanner(new FileTrustReader());
        var result = scanner.Scan();
        var hit = result.Entries.FirstOrDefault(x => x.Name == valueName);
        Check.True(hit is not null, "应扫描到临时启动项");
        Check.False(hit!.IsEnabled);
        Check.True(hit.CanToggle);
        Check.Equal(@"C:\Windows\System32\cmd.exe", hit.ExecutablePath);
    }
    finally
    {
        using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey, writable: true);
        run?.DeleteValue(valueName, throwOnMissingValue: false);
        using var approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun, writable: true);
        approved?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

static void TaskAndServiceScanTests()
{
    var warnings = new List<string>();
    var tasks = new TaskStartupReader(new FileTrustReader()).Read(warnings);
    Check.False(warnings.Any(x => x.Contains("读取计划任务失败")), "计划任务读取不应整体失败");
    if (tasks.Count == 0)
    {
        // 干净机器上可能没有第三方登录/开机任务，此时逐项断言无条件可跑，只告警不判失败。
        Console.WriteLine("  [WARN] 本机没有第三方登录/开机任务，跳过逐项断言");
    }
    else
    {
        foreach (var task in tasks)
        {
            Check.True(task.Target?.ScheduledTask is not null);
            Check.True(task.CanToggle);
            Check.False(string.IsNullOrWhiteSpace(task.Name));
            Check.False(string.IsNullOrWhiteSpace(task.Command), "计划任务条目不应是空动作");
        }
    }

    var services = new ServiceStartupReader().Read();
    // 系统服务已被剔除，干净机器上可能一个第三方自动服务都没有，所以不硬断言数量。
    Check.True(services.All(x => !x.CanToggle));
    Check.True(services.All(x => x.Source == StartupSource.Service));
    var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows)
        .TrimEnd('\\') + Path.DirectorySeparatorChar;
    foreach (var service in services)
    {
        var path = service.ExecutablePath ?? "";
        Check.False(path.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase),
            $"系统服务不应列出：{service.Name}");
        Check.False(service.Name.StartsWith('@'), $"显示名不应是资源引用：{service.Name}");
    }

    if (services.Count == 0)
    {
        Console.WriteLine("  [WARN] 本机没有第三方自动启动服务");
    }
}

static void StartupDedupTests()
{
    var result = new StartupScanner(new FileTrustReader()).Scan();
    var duplicates = result.Entries
        .Where(x => x.Source is StartupSource.RegistryRun or StartupSource.RegistryRunOnce)
        .GroupBy(x => x.Scope + "|" + x.Source + "|" + x.Command.Trim())
        .Where(g => g.Count() > 1)
        .Select(g => g.Key)
        .ToList();

    Check.True(duplicates.Count == 0, "注册表 Run 不应出现同命令重复：" + string.Join("; ", duplicates));
    Check.True(result.Entries.All(x => x.Name == x.Name.Trim()), "名称不应带首尾空格");
}

static void TreemapLayoutTests()
{
    var weights = new List<double> { 512, 256, 128, 64, 32, 16, 8, 4, 2, 1 };
    var bounds = new TreemapRect(0, 0, 1000, 600);
    var rects = TreemapLayout.Squarify(weights, bounds);

    Check.True(rects.Count == weights.Count, "每个权重都应有对应矩形");
    Check.True(rects.All(r => r.Width > 0 && r.Height > 0), "矩形尺寸应为正");

    var area = rects.Sum(r => r.Width * r.Height);
    Check.True(Math.Abs(area - 1000 * 600) < 1, "矩形面积总和应等于画布面积");

    Check.True(rects.All(r => r.X >= -0.01 && r.Y >= -0.01
                              && r.X + r.Width <= 1000.01 && r.Y + r.Height <= 600.01),
        "矩形不应超出画布");

    var single = TreemapLayout.Squarify(new[] { 10d }, bounds);
    Check.True(single.Count == 1 && single[0].Width == 1000 && single[0].Height == 600,
        "单个权重应铺满画布");

    var zeros = TreemapLayout.Squarify(new[] { 0d, 0d }, bounds);
    Check.True(zeros.All(r => r.Width == 0 && r.Height == 0), "零权重不产生有效矩形");
}

static void InstalledAppListTests()
{
    var warnings = new List<string>();
    var apps = new InstalledAppListReader().Read(warnings);

    Check.True(apps.Count > 0, "至少应读到几个已安装程序");
    foreach (var app in apps)
    {
        Check.False(string.IsNullOrWhiteSpace(app.Name), "应用名称不应为空");
        Check.True(app.Id.Length > 0, "应用应有唯一标识");
        Check.True(app.SizeBytes >= 0, "占用大小不应为负");
        Check.False(
            app.Name.StartsWith("KB", StringComparison.OrdinalIgnoreCase)
            && app.Name.Length > 2
            && char.IsDigit(app.Name[2]),
            $"KB 补丁不应出现：{app.Name}");
    }

    Check.True(apps.All(x => x.ScopeText is "全机" or "当前用户"));
}

static void HelperProtocolTests()
{
    var job = new HelperJob
    {
        ChangeSetId = "set-1",
        BackupDirectory = @"C:\Temp\changes\set-1\backup",
        Items = new List<ChangeItem>
        {
            new()
            {
                Title = "A",
                Kind = ChangeKind.StartupApproval,
                Scope = ChangeScope.AllUsers,
                Target = new ChangeTarget
                {
                    Kind = ChangeKind.StartupApproval,
                    Registry = new RegistryValueTarget
                    {
                        Hive = HiveKind.LocalMachine,
                        View = RegistryViewKind.Registry64,
                        KeyPath = ChangePolicy.StartupApprovedRun,
                        ValueName = "A",
                    },
                },
                After = new ChangeValue { Exists = true, Binary = new byte[] { 2, 0, 0 } },
            },
        },
    };

    var json = ChangeJson.Serialize(job);
    var back = ChangeJson.Deserialize<HelperJob>(json)!;
    Check.Equal("set-1", back.ChangeSetId);
    Check.Equal(1, back.Items.Count);
    Check.Equal(3, back.Items[0].After.Binary!.Length);

    var result = new HelperResult
    {
        Success = false,
        Message = "拒绝",
        Items = new List<HelperItemResult>
        {
            new() { Id = "1", State = ChangeItemState.Failed, Error = "白名单" },
        },
    };
    var resultBack = ChangeJson.Deserialize<HelperResult>(ChangeJson.Serialize(result))!;
    Check.Equal(ChangeItemState.Failed, resultBack.Items[0].State);
}

static void CoordinatorUserScopeTests()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-coord-" + Guid.NewGuid().ToString("N"));
    var valueName = "SdzDiskHelmCoord-" + Guid.NewGuid().ToString("N");
    try
    {
        var store = new ChangeSetStore(root);
        var coordinator = new ChangeSetCoordinator(store);
        var set = new ChangeSet { Feature = "test" };
        set.Items.Add(new ChangeItem
        {
            Title = "test",
            Kind = ChangeKind.StartupApproval,
            Scope = ChangeScope.CurrentUser,
            Target = new ChangeTarget
            {
                Kind = ChangeKind.StartupApproval,
                Registry = new RegistryValueTarget
                {
                    Hive = HiveKind.CurrentUser,
                    View = RegistryViewKind.Default,
                    KeyPath = ChangePolicy.StartupApprovedRun,
                    ValueName = valueName,
                },
            },
            Before = new ChangeValue { Exists = false },
            After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(false) },
        });

        var done = coordinator.Execute(set, helperPath: "");
        Check.Equal(ChangeSetStatus.Succeeded, done.Status);
        Check.Equal(ChangeItemState.Succeeded, done.Items[0].State);
        Check.True(done.Items[0].Applied, "应用成功后应标记为已生效");

        var undone = coordinator.Undo(store.Load(set.Id)!, helperPath: "");
        Check.Equal(ChangeSetStatus.Undone, undone.Status);
        Check.False(undone.Items[0].Applied, "撤销成功后应清除已生效标记");
    }
    finally
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static void CoordinatorUacCancelLeavesNoChanges()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-uac-" + Guid.NewGuid().ToString("N"));
    var adminValue = "SdzDiskHelmAdmin-" + Guid.NewGuid().ToString("N");
    var userValue = "SdzDiskHelmUser-" + Guid.NewGuid().ToString("N");
    try
    {
        var store = new ChangeSetStore(root);
        var coordinator = new ChangeSetCoordinator(store);
        var set = new ChangeSet { Feature = "test" };
        set.Items.Add(new ChangeItem
        {
            Title = "admin",
            Kind = ChangeKind.StartupApproval,
            Scope = ChangeScope.AllUsers,
            Target = new ChangeTarget
            {
                Kind = ChangeKind.StartupApproval,
                Registry = new RegistryValueTarget
                {
                    Hive = HiveKind.LocalMachine,
                    View = RegistryViewKind.Registry64,
                    KeyPath = ChangePolicy.StartupApprovedRun,
                    ValueName = adminValue,
                },
            },
            Before = new ChangeValue { Exists = false },
            After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(false) },
        });
        set.Items.Add(new ChangeItem
        {
            Title = "user",
            Kind = ChangeKind.StartupApproval,
            Scope = ChangeScope.CurrentUser,
            Target = new ChangeTarget
            {
                Kind = ChangeKind.StartupApproval,
                Registry = new RegistryValueTarget
                {
                    Hive = HiveKind.CurrentUser,
                    View = RegistryViewKind.Default,
                    KeyPath = ChangePolicy.StartupApprovedRun,
                    ValueName = userValue,
                },
            },
            Before = new ChangeValue { Exists = false },
            After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(false) },
        });

        // helperPath 为空等价于 UAC 取消/助手未启动：admin 项失败，用户项不得执行。
        var done = coordinator.Execute(set, helperPath: "");
        Check.Equal(ChangeItemState.Failed, done.Items[0].State);
        Check.Equal(ChangeItemState.Skipped, done.Items[1].State);
        Check.Equal(ChangeSetStatus.Failed, done.Status);
        Check.False(done.Items[0].Applied, "UAC 取消后管理员项不应标记为已生效");
        Check.False(done.Items[1].Applied, "UAC 取消后用户项不应标记为已生效");

        using var hkcu = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun);
        var names = hkcu?.GetValueNames() ?? Array.Empty<string>();
        Check.False(
            names.Any(x => string.Equals(x, userValue, StringComparison.OrdinalIgnoreCase)),
            "UAC 取消后用户范围项不应写入注册表");
    }
    finally
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ChangePolicy.StartupApprovedRun, writable: true);
        key?.DeleteValue(userValue, throwOnMissingValue: false);
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static void CoordinatorRecoveryTests()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-recover-" + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new ChangeSetStore(root);
        var set = store.Create(new ChangeSet { Feature = "test" });
        set.Items.Add(new ChangeItem
        {
            Title = "test",
            Kind = ChangeKind.StartupApproval,
            Scope = ChangeScope.CurrentUser,
            Target = new ChangeTarget
            {
                Kind = ChangeKind.StartupApproval,
                Registry = new RegistryValueTarget
                {
                    Hive = HiveKind.CurrentUser,
                    View = RegistryViewKind.Default,
                    KeyPath = ChangePolicy.StartupApprovedRun,
                    ValueName = "RecoverTest",
                },
            },
            After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(false) },
        });
        set.Status = ChangeSetStatus.Running;
        store.Save(set);

        var result = new HelperResult
        {
            Success = true,
            Items = new List<HelperItemResult>
            {
                new() { Id = set.Items[0].Id, State = ChangeItemState.Succeeded },
            },
        };
        File.WriteAllText(
            Path.Combine(store.BackupDirectory(set.Id), "job.json.result.json"),
            ChangeJson.Serialize(result));

        var coordinator = new ChangeSetCoordinator(store);
        Check.Equal(1, coordinator.RecoverInterrupted());
        var loaded = store.Load(set.Id)!;
        Check.Equal(ChangeItemState.Succeeded, loaded.Items[0].State);
        Check.Equal(ChangeSetStatus.Succeeded, loaded.Status);
        Check.True(loaded.Items[0].Applied, "合并已成功的助手结果后应标记为已生效");
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static void CoordinatorRecoveryUndoTests()
{
    var root = Path.Combine(Path.GetTempPath(), "sdz-recover-undo-" + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new ChangeSetStore(root);
        var set = store.Create(new ChangeSet { Feature = "test" });
        set.Items.Add(new ChangeItem
        {
            Title = "test",
            Kind = ChangeKind.StartupApproval,
            Scope = ChangeScope.CurrentUser,
            Target = new ChangeTarget
            {
                Kind = ChangeKind.StartupApproval,
                Registry = new RegistryValueTarget
                {
                    Hive = HiveKind.CurrentUser,
                    View = RegistryViewKind.Default,
                    KeyPath = ChangePolicy.StartupApprovedRun,
                    ValueName = "RecoverUndoTest",
                },
            },
            After = new ChangeValue { Exists = true, Binary = StartupApprovalCodec.Create(false) },
            // 模拟撤销前：该项已生效，撤销被中断。
            State = ChangeItemState.Succeeded,
            Applied = true,
        });
        set.Status = ChangeSetStatus.Running;
        store.Save(set);

        var result = new HelperResult
        {
            Undo = true,
            Success = true,
            Items = new List<HelperItemResult>
            {
                new() { Id = set.Items[0].Id, State = ChangeItemState.Succeeded },
            },
        };
        File.WriteAllText(
            Path.Combine(store.BackupDirectory(set.Id), "job.json.result.json"),
            ChangeJson.Serialize(result));

        var coordinator = new ChangeSetCoordinator(store);
        Check.Equal(1, coordinator.RecoverInterrupted());
        var loaded = store.Load(set.Id)!;
        Check.False(loaded.Items[0].Applied, "撤销中断恢复后应清除已生效标记，不能再提供撤销");
        Check.Equal(ChangeSetStatus.Undone, loaded.Status);
    }
    finally
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}

static void ChangeSetExportTests()
{
    var set = new ChangeSet { Feature = "test" };
    set.Items.Add(new ChangeItem
    {
        Title = "Sample",
        Summary = "cmd.exe /c exit",
        Kind = ChangeKind.StartupApproval,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.StartupApproval,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.CurrentUser,
                View = RegistryViewKind.Default,
                KeyPath = ChangePolicy.StartupApprovedRun,
                ValueName = "Sample",
            },
        },
        After = new ChangeValue { Exists = true, Binary = new byte[] { 3, 0, 0 } },
        Risk = RiskLevel.Medium,
        Evidence = new List<string> { "来源：注册表" },
        UndoNote = "写回原值",
    });
    set.Items.Add(new ChangeItem
    {
        Title = "Task",
        Summary = "schtasks /change /enable",
        Kind = ChangeKind.ScheduledTaskState,
        Scope = ChangeScope.AllUsers,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.ScheduledTaskState,
            ScheduledTask = new ScheduledTaskTarget { TaskPath = @"\Test" },
        },
        Before = new ChangeValue { Exists = true, Integer = 0 },
        After = new ChangeValue { Exists = true, Integer = 1 },
        Risk = RiskLevel.High,
        State = ChangeItemState.Succeeded,
        Applied = true,
    });

    var md = ChangeSetExporter.ToMarkdown(set);
    Check.True(md.Contains("Sample"));
    Check.True(md.Contains("来源：注册表"));
    Check.True(md.Contains("写回原值"));

    // 集合状态面向普通用户，必须转中文，不能暴露枚举名。
    set.Status = ChangeSetStatus.Succeeded;
    md = ChangeSetExporter.ToMarkdown(set);
    Check.True(md.Contains("状态：成功"), "Markdown 集合状态应为“成功”");
    Check.False(md.Contains("Succeeded"), "Markdown 不应出现英文枚举 Succeeded");

    // 报告面向普通用户，枚举必须转中文（0x03 首字节 = 禁用）。
    Check.True(md.Contains("禁用启动项"), "Markdown 应含“禁用启动项”");
    Check.True(md.Contains("当前用户"), "Markdown 应含“当前用户”");
    Check.True(md.Contains("风险：中"), "Markdown 应含“风险：中”");
    Check.True(md.Contains("执行结果：未执行"), "Markdown 应含“执行结果：未执行”");
    Check.True(md.Contains("启用计划任务"), "Markdown 应含“启用计划任务”");
    Check.True(md.Contains("全机"), "Markdown 应含“全机”");
    Check.True(md.Contains("风险：需留意"), "Markdown 应含“风险：需留意”");
    Check.True(md.Contains("执行结果：成功"), "Markdown 应含“执行结果：成功”");
    Check.False(md.Contains("StartupApproval"), "Markdown 不应出现英文枚举 StartupApproval");
    Check.False(md.Contains("ScheduledTaskState"), "Markdown 不应出现英文枚举 ScheduledTaskState");
    Check.False(md.Contains("AllUsers"), "Markdown 不应出现英文枚举 AllUsers");
}

static void ContextMenuPolicyTests()
{
    const string clsid = "{11111111-2222-3333-4444-555555555555}";

    Check.True(ChangePolicy.IsAllowed(new ChangeTarget
    {
        Kind = ChangeKind.ShellExtensionBlock,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.LocalMachine,
            View = RegistryViewKind.Registry64,
            KeyPath = ChangePolicy.ShellExtBlocked,
            ValueName = clsid,
        },
    }, out _), "阻止表 + CLSID 应放行");

    Check.False(ChangePolicy.IsAllowed(new ChangeTarget
    {
        Kind = ChangeKind.ShellExtensionBlock,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.LocalMachine,
            View = RegistryViewKind.Registry64,
            KeyPath = ChangePolicy.ShellExtBlocked,
            ValueName = @"..\Run",
        },
    }, out _), "阻止表的值名必须是 CLSID");

    Check.True(ChangePolicy.IsAllowed(new ChangeTarget
    {
        Kind = ChangeKind.ClassicContextMenu,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.CurrentUser,
            View = RegistryViewKind.Default,
            KeyPath = @"Software\Classes\Directory\shell\MyTool",
            ValueName = "LegacyDisable",
        },
    }, out _), "已知根下的静态动词应放行");

    Check.False(ChangePolicy.IsAllowed(new ChangeTarget
    {
        Kind = ChangeKind.ClassicContextMenu,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.LocalMachine,
            View = RegistryViewKind.Registry64,
            KeyPath = @"Software\Classes\CLSID\{11111111-2222-3333-4444-555555555555}\InprocServer32",
            ValueName = "LegacyDisable",
        },
    }, out _), "任意 Classes 路径应拒绝");

    Check.False(ChangePolicy.IsAllowed(new ChangeTarget
    {
        Kind = ChangeKind.ClassicContextMenu,
        Registry = new RegistryValueTarget
        {
            Hive = HiveKind.CurrentUser,
            View = RegistryViewKind.Default,
            KeyPath = @"Software\Classes\*\shell\MyTool",
            ValueName = "command",
        },
    }, out _), "动词键只允许写 LegacyDisable");
}

static void ContextMenuChangeTests()
{
    const string clsid = "{11111111-2222-3333-4444-555555555555}";
    var item = new ContextMenuItem
    {
        Id = "shellex:test",
        Name = "测试扩展",
        Kind = ContextMenuKind.ShellExtension,
        Place = ContextMenuPlace.AllFiles,
        Scope = ChangeScope.AllUsers,
        Clsid = clsid,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.ShellExtensionBlock,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.LocalMachine,
                View = RegistryViewKind.Registry64,
                KeyPath = ChangePolicy.ShellExtBlocked,
                ValueName = clsid,
            },
        },
        Before = new ChangeValue { Exists = false },
    };

    var disable = item.ToChangeItem(enable: false);
    Check.Equal(ChangeKind.ShellExtensionBlock, disable.Kind);
    Check.True(disable.After.Exists, "禁用应写入阻止条目");
    Check.Equal("", disable.After.Text ?? "");
    Check.False(disable.Before.Exists);
    Check.True(ChangePolicy.IsAllowed(disable, out _));

    var enable = item.ToChangeItem(enable: true);
    Check.False(enable.After.Exists, "启用应删除阻止条目");

    var verb = new ContextMenuItem
    {
        Id = "verb:test",
        Name = "测试动词",
        Kind = ContextMenuKind.StaticVerb,
        Place = ContextMenuPlace.Directory,
        Scope = ChangeScope.CurrentUser,
        Target = new ChangeTarget
        {
            Kind = ChangeKind.ClassicContextMenu,
            Registry = new RegistryValueTarget
            {
                Hive = HiveKind.CurrentUser,
                View = RegistryViewKind.Default,
                KeyPath = @"Software\Classes\Directory\shell\TestVerb",
                ValueName = "LegacyDisable",
            },
        },
    };

    var verbDisable = verb.ToChangeItem(enable: false);
    Check.Equal("LegacyDisable", verbDisable.Target!.Registry!.ValueName);
    Check.True(ChangePolicy.IsAllowed(verbDisable, out _));
}

internal static class Check
{
    public static void True(bool value, string message = "期望为 true")
    {
        if (!value)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void False(bool value, string message = "期望为 false")
    {
        if (value)
        {
            throw new InvalidOperationException(message);
        }
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"期望 {expected}，实际 {actual}");
        }
    }
}
