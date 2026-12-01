namespace SdzDiskHelm.Core.Changes;

public sealed class ChangeTarget
{
    public ChangeKind Kind { get; init; }
    public RegistryValueTarget? Registry { get; init; }
    public ScheduledTaskTarget? ScheduledTask { get; init; }
}

public sealed class RegistryValueTarget
{
    public HiveKind Hive { get; init; }
    public RegistryViewKind View { get; init; }
    public required string KeyPath { get; init; }
    public required string ValueName { get; init; }
}

public sealed class ScheduledTaskTarget
{
    public required string TaskPath { get; init; }
}
