using Microsoft.Win32;
using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.Windows.Startup;

public sealed class StartupScanner
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";

    private readonly FileTrustReader _trust;
    private readonly Dictionary<string, (SignatureState State, string Publisher)> _cache = new(StringComparer.OrdinalIgnoreCase);

    public StartupScanner(FileTrustReader trust) => _trust = trust;

    public StartupScanResult Scan(CancellationToken cancellationToken = default)
    {
        var result = new StartupScanResult();

        ReadRunKey(RegistryHive.CurrentUser, RegistryView.Default, ChangeScope.CurrentUser,
            ChangePolicy.StartupApprovedRun, RunKey, runOnce: false, result, cancellationToken);
        ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry64, ChangeScope.AllUsers,
            ChangePolicy.StartupApprovedRun, RunKey, runOnce: false, result, cancellationToken);
        ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry32, ChangeScope.AllUsers,
            ChangePolicy.StartupApprovedRun32, RunKey, runOnce: false, result, cancellationToken);

        ReadRunKey(RegistryHive.CurrentUser, RegistryView.Default, ChangeScope.CurrentUser,
            ChangePolicy.StartupApprovedRun, RunOnceKey, runOnce: true, result, cancellationToken);
        ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry64, ChangeScope.AllUsers,
            ChangePolicy.StartupApprovedRun, RunOnceKey, runOnce: true, result, cancellationToken);
        ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry32, ChangeScope.AllUsers,
            ChangePolicy.StartupApprovedRun32, RunOnceKey, runOnce: true, result, cancellationToken);

        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            ChangeScope.CurrentUser, result, cancellationToken);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
            ChangeScope.AllUsers, result, cancellationToken);

        result.Entries.AddRange(new TaskStartupReader(_trust).Read(result.Warnings));
        result.Entries.AddRange(new ServiceStartupReader().Read());
        DeduplicateRunEntries(result);
        return result;
    }

    /// <summary>
    /// 同一 Run 键里常出现 “ctfmon” 与 “ctfmon.exe” 指向同一条命令的重复注册（安装器重复写入）。
    /// 只合并「同范围 + 同来源 + 同命令」的注册表项；计划任务与服务不合并，避免把不同任务并成一条。
    /// </summary>
    private static void DeduplicateRunEntries(StartupScanResult result)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<StartupEntry>(result.Entries.Count);
        foreach (var entry in result.Entries)
        {
            if (entry.Source is StartupSource.RegistryRun or StartupSource.RegistryRunOnce)
            {
                var key = entry.Scope + "|" + entry.Source + "|" + entry.Command.Trim();
                if (!seen.Add(key))
                {
                    continue;
                }
            }

            unique.Add(entry);
        }

        result.Entries.Clear();
        result.Entries.AddRange(unique);
    }

    private void ReadRunKey(
        RegistryHive hive,
        RegistryView view,
        ChangeScope scope,
        string approvedKeyPath,
        string runKeyPath,
        bool runOnce,
        StartupScanResult result,
        CancellationToken cancellationToken)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var run = baseKey.OpenSubKey(runKeyPath);
            if (run is null)
            {
                return;
            }

            var approvedView = hive == RegistryHive.CurrentUser ? RegistryView.Default : RegistryView.Registry64;
            using var approvedBase = RegistryKey.OpenBaseKey(hive, approvedView);
            using var approved = approvedBase.OpenSubKey(approvedKeyPath);

            foreach (var name in run.GetValueNames())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var command = run.GetValue(name) as string ?? "";
                if (string.IsNullOrWhiteSpace(command))
                {
                    continue;
                }

                var raw = approved?.GetValue(name) as byte[];
                var stateKnown = true;
                var enabled = true;
                if (raw is not null)
                {
                    stateKnown = StartupApprovalCodec.TryDecode(raw, out enabled);
                    if (!stateKnown)
                    {
                        enabled = true;
                    }
                }

                var executable = StartupCommandParser.ExtractExecutable(command);
                var (signature, publisher) = Inspect(executable);
                var evidence = new List<string>
                {
                    $"来源：{hive}\\{view}\\{runKeyPath}\\{name}",
                    $"命令：{command}",
                    $"签名：{SignatureText(signature)}",
                    $"发布者：{(publisher.Length == 0 ? "未知" : publisher)}",
                };

                var risk = StartupRiskRules.Evaluate(new StartupRiskInput
                {
                    Scope = scope,
                    Source = runOnce ? StartupSource.RegistryRunOnce : StartupSource.RegistryRun,
                    Signature = signature,
                    ExecutablePath = executable,
                    ExecutableExists = executable is not null && File.Exists(executable),
                    Command = command,
                    Name = name,
                });

                ChangeTarget? target = null;
                if (!runOnce && stateKnown)
                {
                    target = new ChangeTarget
                    {
                        Kind = ChangeKind.StartupApproval,
                        Registry = new RegistryValueTarget
                        {
                            Hive = hive == RegistryHive.CurrentUser ? HiveKind.CurrentUser : HiveKind.LocalMachine,
                            View = approvedKeyPath == ChangePolicy.StartupApprovedRun32
                                ? RegistryViewKind.Registry64
                                : (hive == RegistryHive.CurrentUser ? RegistryViewKind.Default : RegistryViewKind.Registry64),
                            KeyPath = approvedKeyPath,
                            ValueName = name,
                        },
                    };
                }

                result.Entries.Add(new StartupEntry
                {
                    Id = $"reg:{hive}:{view}:{name}",
                    Name = name.Trim(),
                    Command = command,
                    Source = runOnce ? StartupSource.RegistryRunOnce : StartupSource.RegistryRun,
                    Scope = scope,
                    ExecutablePath = executable,
                    Publisher = publisher,
                    Signature = signature,
                    IsEnabled = enabled,
                    StateKnown = stateKnown,
                    CanToggle = target is not null,
                    Risk = risk,
                    Evidence = evidence,
                    Target = target,
                    Before = raw is null
                        ? new ChangeValue { Exists = false }
                        : new ChangeValue { Exists = true, Binary = raw },
                    ReadOnlyReason = runOnce
                        ? "一次性启动项，系统运行后自动移除。"
                        : stateKnown ? "" : "启动状态无法识别，暂不提供修改。",
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            result.Warnings.Add($"读取 {hive}\\{runKeyPath} 失败：{ex.Message}");
        }
    }

    private void ReadStartupFolder(
        string folder,
        ChangeScope scope,
        StartupScanResult result,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
        {
            return;
        }

        var hive = scope == ChangeScope.CurrentUser ? HiveKind.CurrentUser : HiveKind.LocalMachine;
        var registryHive = scope == ChangeScope.CurrentUser ? RegistryHive.CurrentUser : RegistryHive.LocalMachine;

        try
        {
            var approvedView = registryHive == RegistryHive.CurrentUser
                ? RegistryView.Default
                : RegistryView.Registry64;
            using var approvedBase = RegistryKey.OpenBaseKey(registryHive, approvedView);
            using var approved = approvedBase.OpenSubKey(ChangePolicy.StartupApprovedFolder);

            foreach (var file in Directory.EnumerateFiles(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var extension = Path.GetExtension(file);
                if (!extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                    && !extension.Equals(".url", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var fileName = Path.GetFileName(file);
                var targetPath = ShortcutResolver.Resolve(file) ?? file;
                var raw = approved?.GetValue(fileName) as byte[];
                var stateKnown = true;
                var enabled = true;
                if (raw is not null)
                {
                    stateKnown = StartupApprovalCodec.TryDecode(raw, out enabled);
                    if (!stateKnown)
                    {
                        enabled = true;
                    }
                }

                var (signature, publisher) = Inspect(targetPath);
                var command = targetPath;
                var risk = StartupRiskRules.Evaluate(new StartupRiskInput
                {
                    Scope = scope,
                    Source = StartupSource.StartupFolder,
                    Signature = signature,
                    ExecutablePath = targetPath,
                    ExecutableExists = File.Exists(targetPath),
                    Command = command,
                    Name = Path.GetFileNameWithoutExtension(file),
                });

                ChangeTarget? target = null;
                if (stateKnown)
                {
                    target = new ChangeTarget
                    {
                        Kind = ChangeKind.StartupApproval,
                        Registry = new RegistryValueTarget
                        {
                            Hive = hive,
                            View = hive == HiveKind.CurrentUser ? RegistryViewKind.Default : RegistryViewKind.Registry64,
                            KeyPath = ChangePolicy.StartupApprovedFolder,
                            ValueName = fileName,
                        },
                    };
                }

                result.Entries.Add(new StartupEntry
                {
                    Id = $"folder:{scope}:{fileName}",
                    Name = Path.GetFileNameWithoutExtension(file),
                    Command = command,
                    Source = StartupSource.StartupFolder,
                    Scope = scope,
                    ExecutablePath = targetPath == file ? null : targetPath,
                    Publisher = publisher,
                    Signature = signature,
                    IsEnabled = enabled,
                    StateKnown = stateKnown,
                    CanToggle = target is not null,
                    Risk = risk,
                    Evidence = new List<string>
                    {
                        $"来源：{file}",
                        $"目标：{targetPath}",
                        $"签名：{SignatureText(signature)}",
                        $"发布者：{(publisher.Length == 0 ? "未知" : publisher)}",
                    },
                    Target = target,
                    Before = raw is null
                        ? new ChangeValue { Exists = false }
                        : new ChangeValue { Exists = true, Binary = raw },
                    ReadOnlyReason = stateKnown ? "" : "启动状态无法识别，暂不提供修改。",
                });
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            result.Warnings.Add($"读取启动文件夹失败：{ex.Message}");
        }
    }

    private (SignatureState State, string Publisher) Inspect(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return (SignatureState.Unknown, "");
        }

        if (_cache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        var value = (_trust.Read(path), _trust.ReadPublisher(path));
        _cache[path] = value;
        return value;
    }

    /// <summary>证据是给普通用户看的，签名状态不能直接暴露 SignatureState 的英文枚举名。</summary>
    private static string SignatureText(SignatureState signature) => signature switch
    {
        SignatureState.SignedTrusted => "已签名（内嵌）",
        SignatureState.SignedUntrusted => "已签名（内嵌）",
        SignatureState.Unsigned => "无内嵌签名",
        _ => "签名未知",
    };
}
