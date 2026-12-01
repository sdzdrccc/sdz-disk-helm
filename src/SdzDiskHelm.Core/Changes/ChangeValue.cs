namespace SdzDiskHelm.Core.Changes;

public sealed class ChangeValue
{
    public bool Exists { get; init; }
    public byte[]? Binary { get; init; }
    public int? Integer { get; init; }
    public string? Text { get; init; }
}
