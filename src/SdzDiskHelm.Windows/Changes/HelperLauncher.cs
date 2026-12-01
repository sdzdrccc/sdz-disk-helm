using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.Windows.Changes;

public sealed class HelperLauncher
{
    public HelperResult Run(
        ChangeSet set,
        IReadOnlyList<ChangeItem> items,
        bool undo,
        string helperPath,
        string backupDirectory)
    {
        if (items.Count == 0)
        {
            return new HelperResult { Success = true };
        }

        if (string.IsNullOrWhiteSpace(helperPath) || !File.Exists(helperPath))
        {
            return Failure(items, "未找到主程序可执行文件，无法执行需要管理员权限的变更。");
        }

        var job = new HelperJob
        {
            ChangeSetId = set.Id,
            BackupDirectory = backupDirectory,
            Items = items.ToList(),
            Undo = undo,
        };

        var jobPath = Path.Combine(job.BackupDirectory, "job.json");
        var resultPath = jobPath + ".result.json";
        Directory.CreateDirectory(job.BackupDirectory);
        File.WriteAllText(jobPath, ChangeJson.Serialize(job), new UTF8Encoding(false));

        // 上一条结果必须先删掉：否则助手被取消/被杀时会读到上一次的结果，造成假成功或假 Undone。
        try
        {
            File.Delete(resultPath);
        }
        catch (Exception ex)
        {
            return Failure(items, $"无法清理上次的助手结果，已停止执行：{ex.Message}");
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = helperPath,
                Arguments = $"--helper {(undo ? "undo" : "apply")} --job \"{jobPath}\"",
                UseShellExecute = true,
                Verb = "runas",
            };
            using var process = Process.Start(info)
                ?? throw new InvalidOperationException("无法启动高权限助手。");
            process.WaitForExit();
        }
        catch (Win32Exception ex)
        {
            return Failure(items, ex.NativeErrorCode == 1223
                ? "已取消管理员确认，变更未执行。"
                : $"启动高权限助手失败：{ex.Message}");
        }
        catch (Exception ex)
        {
            return Failure(items, $"启动高权限助手失败：{ex.Message}");
        }

        try
        {
            var result = File.Exists(resultPath)
                ? ChangeJson.Deserialize<HelperResult>(File.ReadAllText(resultPath, Encoding.UTF8))
                : null;
            return result ?? Failure(items, "高权限助手没有返回结果。");
        }
        catch (Exception ex)
        {
            return Failure(items, $"读取助手结果失败：{ex.Message}");
        }
    }

    private static HelperResult Failure(IReadOnlyList<ChangeItem> items, string message) => new()
    {
        Success = false,
        Message = message,
        Items = items.Select(x => new HelperItemResult
        {
            Id = x.Id,
            State = ChangeItemState.Failed,
            Error = message,
        }).ToList(),
    };
}
