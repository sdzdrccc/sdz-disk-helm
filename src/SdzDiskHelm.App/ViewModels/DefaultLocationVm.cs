using SdzDiskHelm.Windows.Defaults;

namespace SdzDiskHelm.App.ViewModels;

/// <summary>新机规划页的一行默认位置检测结果。</summary>
public sealed class DefaultLocationVm
{
    public DefaultLocationVm(DefaultLocationItem item)
    {
        Category = item.Category;
        Name = item.Name;
        Path = item.Path;
        Hint = item.Hint;
        Exists = item.Exists;
        IsOnSystemDrive = item.IsOnSystemDrive;
    }

    public string Category { get; }

    public string Name { get; }

    public string Path { get; }

    public string Hint { get; }

    public bool Exists { get; }

    public bool IsOnSystemDrive { get; }

    public bool ShowOnSystem => Exists && IsOnSystemDrive;

    public bool ShowOffSystem => Exists && !IsOnSystemDrive;

    public bool ShowMissing => !Exists;

    public string DisplayPath => Path.Length == 0 ? "（未读取到）" : Path;
}
