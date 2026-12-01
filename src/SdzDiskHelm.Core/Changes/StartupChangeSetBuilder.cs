namespace SdzDiskHelm.Core.Changes;

public static class StartupChangeSetBuilder
{
    public static ChangeSet Build(IEnumerable<StartupEntry> entries, bool enable)
    {
        var set = new ChangeSet { Feature = "startup" };
        foreach (var entry in entries)
        {
            if (entry.CanToggle && entry.Target is not null)
            {
                set.Items.Add(entry.ToChangeItem(enable));
            }
        }

        return set;
    }
}
