using SdzDiskHelm.Core.Changes;
using SdzDiskHelm.Core.Model;
using SdzDiskHelm.Windows.Changes;

namespace SdzDiskHelm.Windows.Startup;

public sealed class TaskStartupReader
{
    private readonly FileTrustReader _trust;

    public TaskStartupReader(FileTrustReader trust) => _trust = trust;

    public List<StartupEntry> Read(List<string> warnings)
    {
        var entries = new List<StartupEntry>();
        try
        {
            dynamic service = TaskService.Connect();
            dynamic root = service.GetFolder("\\");
            Walk(root, entries, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add($"读取计划任务失败：{ex.Message}");
        }

        return entries;
    }

    private void Walk(dynamic folder, List<StartupEntry> entries, List<string> warnings)
    {
        try
        {
            foreach (dynamic task in folder.GetTasks(0))
            {
                TryAdd(task, entries, warnings);
            }

            foreach (dynamic child in folder.GetFolders(0))
            {
                Walk(child, entries, warnings);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"读取任务文件夹失败：{ex.Message}");
        }
    }

    private void TryAdd(dynamic task, List<StartupEntry> entries, List<string> warnings)
    {
        try
        {
            string path = task.Path;
            if (path.StartsWith(@"\Microsoft\Windows", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var logon = false;
            foreach (dynamic trigger in task.Definition.Triggers)
            {
                int type = (int)trigger.Type;
                if (type is 8 or 9)
                {
                    logon = true;
                    break;
                }
            }

            if (!logon)
            {
                return;
            }

            string actionPath = "";
            string arguments = "";
            foreach (dynamic action in task.Definition.Actions)
            {
                if ((int)action.Type == 0)
                {
                    actionPath = (string?)action.Path ?? "";
                    arguments = (string?)action.Arguments ?? "";
                    break;
                }
            }

            if (string.IsNullOrWhiteSpace(actionPath))
            {
                // 空动作的任务无法展示也无法切换，不产出条目。
                return;
            }

            var command = $"\"{actionPath}\" {arguments}";
            var executable = StartupCommandParser.ExtractExecutable(command);
            var signature = _trust.Read(actionPath);
            var publisher = _trust.ReadPublisher(actionPath);

            var userId = "";
            try
            {
                userId = (string?)task.Definition.Principal.UserId ?? "";
            }
            catch (Exception)
            {
                // 主体不可读时按全机任务处理。
            }

            var scope = userId.Contains("SYSTEM", StringComparison.OrdinalIgnoreCase)
                || userId.Contains("Users", StringComparison.OrdinalIgnoreCase)
                || userId.Length == 0
                ? ChangeScope.AllUsers
                : ChangeScope.CurrentUser;

            var enabled = (bool)task.Enabled;
            var risk = StartupRiskRules.Evaluate(new StartupRiskInput
            {
                Scope = scope,
                Source = StartupSource.ScheduledTask,
                Signature = signature,
                ExecutablePath = executable,
                ExecutableExists = executable is not null && File.Exists(executable),
                Command = command,
                Name = (string)task.Name,
            });

            entries.Add(new StartupEntry
            {
                Id = "task:" + path,
                Name = (string?)task.Name ?? path,
                Command = command,
                Source = StartupSource.ScheduledTask,
                Scope = scope,
                ExecutablePath = executable,
                Publisher = publisher,
                Signature = signature,
                IsEnabled = enabled,
                CanToggle = true,
                Risk = risk,
                Evidence = new List<string>
                {
                    $"来源：计划任务 {path}",
                    $"触发：登录/开机",
                    $"动作：{command}",
                    $"运行身份：{(userId.Length == 0 ? "未知" : userId)}",
                },
                Target = new ChangeTarget
                {
                    Kind = ChangeKind.ScheduledTaskState,
                    ScheduledTask = new ScheduledTaskTarget { TaskPath = path },
                },
                Before = new ChangeValue { Exists = true, Integer = enabled ? 1 : 0 },
            });
        }
        catch (Exception ex)
        {
            warnings.Add($"读取单个任务失败：{ex.Message}");
        }
    }
}
