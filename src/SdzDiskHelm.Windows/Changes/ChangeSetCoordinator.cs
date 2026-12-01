using SdzDiskHelm.Core.Changes;

namespace SdzDiskHelm.Windows.Changes;

public sealed class ChangeSetCoordinator
{
    private readonly ChangeSetStore _store;
    private readonly ChangeItemApplier _applier = new();
    private readonly HelperLauncher _helper = new();

    public ChangeSetCoordinator(ChangeSetStore store) => _store = store;

    public ChangeSet Execute(ChangeSet set, string helperPath)
    {
        var isNew = _store.Load(set.Id) is null;
        if (isNew)
        {
            _store.Create(set);
        }

        var backup = _store.BackupDirectory(set.Id);
        set.Status = ChangeSetStatus.Running;
        _store.Save(set);

        var admin = set.Items.Where(x => x.RequiresAdmin).ToList();
        if (admin.Count > 0)
        {
            var result = _helper.Run(set, admin, undo: false, helperPath, backup);
            Merge(set, result, undo: false);
            _store.Save(set);

            // UAC 取消或助手根本没跑起来时，用户范围项也不执行，保证“没确认就零改动”。
            var anyAdminSucceeded = result.Items.Any(x => x.State == ChangeItemState.Succeeded);
            if (!result.Success && !anyAdminSucceeded)
            {
                foreach (var item in set.Items.Where(x => !x.RequiresAdmin && x.State == ChangeItemState.Pending))
                {
                    item.State = ChangeItemState.Skipped;
                    item.Error = "管理员确认未通过，本次未执行。";
                }

                set.Status = ChangeSetStatus.Failed;
                _store.Save(set);
                return set;
            }
        }

        foreach (var item in set.Items.Where(x => !x.RequiresAdmin))
        {
            ApplyOne(item, backup, undo: false);
            _store.Save(set);
        }

        set.Status = Aggregate(set, undo: false);
        _store.Save(set);
        _store.Prune();
        return set;
    }

    public ChangeSet Undo(ChangeSet set, string helperPath)
    {
        var backup = _store.BackupDirectory(set.Id);
        set.Status = ChangeSetStatus.Running;
        _store.Save(set);

        // 撤销候选只看 Applied：已真正生效的项才可撤销。上次撤销失败的项 Applied 仍为 true，
        // 因此第二次点撤销仍能选到它；从未生效的项（Failed/Skipped）Applied=false，不会被撤销。
        var admin = set.Items
            .Where(x => x.RequiresAdmin && x.Applied)
            .ToList();
        if (admin.Count > 0)
        {
            var result = _helper.Run(set, admin, undo: true, helperPath, backup);
            Merge(set, result, undo: true);
            _store.Save(set);

            var anyAdminUndone = result.Items.Any(x => x.State == ChangeItemState.Succeeded);
            if (!result.Success && !anyAdminUndone)
            {
                // 只对已生效的用户项记错误，不改状态也不改 Applied：下次撤销还能连同失败的 admin 项一起重试。
                foreach (var item in set.Items.Where(x => !x.RequiresAdmin && x.Applied))
                {
                    item.Error = "管理员确认未通过，撤销未继续。";
                }

                set.Status = ChangeSetStatus.Failed;
                _store.Save(set);
                return set;
            }
        }

        foreach (var item in set.Items.Where(x => !x.RequiresAdmin && x.Applied))
        {
            ApplyOne(item, backup, undo: true);
            _store.Save(set);
        }

        set.Status = Aggregate(set, undo: true);
        _store.Save(set);
        return set;
    }

    /// <summary>启动时收尾上次中断的变更集：有助手结果就合并，其余未决项标记失败。</summary>
    public int RecoverInterrupted()
    {
        var count = 0;
        foreach (var set in _store.List().Where(x => x.Status == ChangeSetStatus.Running))
        {
            var resultPath = Path.Combine(_store.BackupDirectory(set.Id), "job.json.result.json");
            HelperResult? result = null;
            if (File.Exists(resultPath))
            {
                try
                {
                    result = ChangeJson.Deserialize<HelperResult>(File.ReadAllText(resultPath));
                    if (result is not null)
                    {
                        // 中断的可能是 apply，也可能是 undo：按结果自带的方向合并，否则撤销中断会被误当成 apply。
                        Merge(set, result, undo: result.Undo);
                    }
                }
                catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
                {
                    // 结果损坏时按未决项失败处理。
                    result = null;
                }
            }

            foreach (var item in set.Items.Where(x => x.State == ChangeItemState.Pending))
            {
                item.State = ChangeItemState.Failed;
                item.Error = "上次执行中断，结果未知。";
            }

            set.Status = Aggregate(set, undo: result?.Undo ?? false);
            _store.Save(set);
            count++;
        }

        return count;
    }

    private void ApplyOne(ChangeItem item, string backup, bool undo)
    {
        item.State = ChangeItemState.Pending;
        item.Error = "";
        try
        {
            if (undo)
            {
                _applier.Undo(item, backup);
                item.Applied = false;
            }
            else
            {
                _applier.Apply(item, backup);
                item.Applied = true;
            }

            item.State = ChangeItemState.Succeeded;
        }
        catch (Exception ex)
        {
            // 失败时不动 Applied：上次已生效的项仍是撤销候选，上次未生效的项也不会被撤销。
            item.State = ChangeItemState.Failed;
            item.Error = ex.Message;
        }
    }

    private static void Merge(ChangeSet set, HelperResult result, bool undo)
    {
        foreach (var item in set.Items)
        {
            var match = result.Items.FirstOrDefault(x => x.Id == item.Id);
            if (match is null)
            {
                if (!result.Success && item.RequiresAdmin)
                {
                    item.State = ChangeItemState.Failed;
                    item.Error = result.Message;
                }

                continue;
            }

            item.State = match.State;
            item.Error = match.Error;

            // 只有确实成功才改 Applied；失败的项保持原值，重试时仍能选到。
            if (match.State == ChangeItemState.Succeeded)
            {
                item.Applied = !undo;
            }
        }
    }

    private static ChangeSetStatus Aggregate(ChangeSet set, bool undo)
    {
        if (set.Items.Count == 0)
        {
            return ChangeSetStatus.Pending;
        }

        if (set.Items.All(x => x.State == ChangeItemState.Succeeded))
        {
            return undo ? ChangeSetStatus.Undone : ChangeSetStatus.Succeeded;
        }

        return set.Items.Any(x => x.State == ChangeItemState.Succeeded)
            ? ChangeSetStatus.PartiallySucceeded
            : ChangeSetStatus.Failed;
    }
}
