using System.Globalization;

namespace SdzDiskHelm.Core.Changes;

public sealed class ChangeSet
{
    public string Id { get; init; } =
        DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" +
        Guid.NewGuid().ToString("N")[..6];
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.Now;
    public string OsBuild { get; init; } = Environment.OSVersion.Version.ToString();
    public string Feature { get; init; } = "startup";
    public ChangeSetStatus Status { get; set; } = ChangeSetStatus.Pending;
    public List<ChangeItem> Items { get; init; } = new();
    public bool Pinned { get; set; }
}
