using System.Text;
using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.Windows.Changes;

/// <summary>
/// 高权限助手逻辑。主程序以 --helper 模式启动时直接调用，独立 Helper 可执行文件也复用它。
/// </summary>
public static class HelperRunner
{
    public static int Run(string[] args)
    {
        if (args.Length < 3 || args[1] != "--job" || args[0] is not ("apply" or "undo"))
        {
            Console.Error.WriteLine("用法：SdzDiskHelm --helper apply|undo --job <path>");
            return 3;
        }

        var undo = args[0] == "undo";
        var jobPath = args[2];
        var storeRoot = Path.GetFullPath(ChangeSetStore.DefaultDirectory) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(jobPath).StartsWith(storeRoot, StringComparison.OrdinalIgnoreCase))
        {
            Console.Error.WriteLine("作业文件必须位于应用的变更目录下。");
            return 3;
        }

        HelperResult result;
        try
        {
            var job = ChangeJson.Deserialize<HelperJob>(File.ReadAllText(jobPath, Encoding.UTF8))
                ?? throw new InvalidOperationException("作业文件为空。");

            if (!Path.GetFullPath(job.BackupDirectory).StartsWith(storeRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("备份目录不在应用的变更目录下。");
            }

            var rejected = job.Items
                .Where(item => !ChangePolicy.IsAllowed(item, out _))
                .ToList();
            if (rejected.Count > 0)
            {
                result = new HelperResult
                {
                    Undo = undo,
                    Success = false,
                    Message = "作业包含白名单外的目标，已整包拒绝。",
                    Items = rejected.Select(x => new HelperItemResult
                    {
                        Id = x.Id,
                        State = ChangeItemState.Failed,
                        Error = "白名单拒绝",
                    }).ToList(),
                };
                Write(jobPath, result, undo);
                return 3;
            }

            var applier = new ChangeItemApplier();
            var results = new List<HelperItemResult>();
            foreach (var item in job.Items)
            {
                try
                {
                    if (undo) applier.Undo(item, job.BackupDirectory);
                    else applier.Apply(item, job.BackupDirectory);
                    results.Add(new HelperItemResult { Id = item.Id, State = ChangeItemState.Succeeded });
                }
                catch (Exception ex)
                {
                    results.Add(new HelperItemResult { Id = item.Id, State = ChangeItemState.Failed, Error = ex.Message });
                }

                // 每处理一条就落盘，进程被杀后主程序仍能知道哪些已经生效。
                Write(jobPath, new HelperResult
                {
                    Undo = undo,
                    Success = false,
                    Message = "执行中",
                    Items = results.ToList(),
                }, undo);
            }

            result = new HelperResult
            {
                Undo = undo,
                Success = results.All(x => x.State == ChangeItemState.Succeeded),
                Message = "",
                Items = results,
            };
            Write(jobPath, result, undo);
            return result.Success ? 0 : 2;
        }
        catch (Exception ex)
        {
            result = new HelperResult { Undo = undo, Success = false, Message = ex.Message };
            try { Write(jobPath, result, undo); } catch (Exception) { }
            return 4;
        }
    }

    // 原子写：先写临时文件再整体替换，进程中途被杀时最多留下上一条完整结果，不会出现半截 JSON。
    // 方向再统一盖一次：中断恢复靠它判断该按 apply 还是 undo 合并，不能因调用点漏填而错向。
    private static void Write(string jobPath, HelperResult result, bool undo)
    {
        if (result.Undo != undo)
        {
            result = new HelperResult
            {
                Undo = undo,
                Success = result.Success,
                Message = result.Message,
                Items = result.Items,
            };
        }

        var path = jobPath + ".result.json";
        var temp = path + ".tmp";
        File.WriteAllText(temp, ChangeJson.Serialize(result), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }
}
