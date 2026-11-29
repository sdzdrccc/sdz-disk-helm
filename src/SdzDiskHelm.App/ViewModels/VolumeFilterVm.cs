namespace SdzDiskHelm.App.ViewModels;

/// <summary>目录清单的磁盘筛选项：全部磁盘或某一块固定卷。</summary>
public sealed class VolumeFilterVm
{
    public VolumeFilterVm(string id, string label)
    {
        Id = id;
        Label = label;
    }

    public string Id { get; }

    public string Label { get; }
}
