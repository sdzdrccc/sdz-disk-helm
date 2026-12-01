namespace SdzDiskHelm.Core.Changes;

public enum ChangeKind
{
    Unknown = 0,
    StartupApproval,
    ScheduledTaskState,
    AppxRemove,
    ShellExtensionBlock,
    ClassicContextMenu,
}

public enum ChangeScope
{
    CurrentUser,
    AllUsers,
}

public enum ChangeItemState
{
    Pending,
    Succeeded,
    Failed,
    Skipped,
}

public enum ChangeSetStatus
{
    Pending,
    Running,
    PartiallySucceeded,
    Succeeded,
    Failed,
    Undone,
    Unknown,
}

public enum HiveKind
{
    CurrentUser,
    LocalMachine,
}

public enum RegistryViewKind
{
    Default,
    Registry32,
    Registry64,
}

public enum SignatureState
{
    Unknown,
    Unsigned,
    SignedUntrusted,
    SignedTrusted,
}

public enum StartupSource
{
    RegistryRun,
    RegistryRunOnce,
    StartupFolder,
    ScheduledTask,
    PackagedStartupTask,
    Service,
}
