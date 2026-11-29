using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

public sealed class VolumeCardVm : ObservableObject
{
    public VolumeCardVm(VolumeRecord volume)
    {
        Volume = volume;
    }

    public VolumeRecord Volume { get; }

    public string Letter => Volume.DriveLetter.ToString();

    public string Title => Volume.IsSystem
        ? "系统盘"
        : Volume.Label.Length > 0
            ? Volume.Label
            : $"本地磁盘 {Letter}";

    public bool IsSystem => Volume.IsSystem;

    public string RoleText => Volume.IsSystem ? "只放系统内容" : "数据盘";

    public string CapacityText => $"总 {PlanItem.FormatSize(Volume.TotalBytes)} · 可用 {PlanItem.FormatSize(Volume.FreeBytes)}";

    public double UsedPercent => Volume.UsedRatio * 100;

    public string AllowedText => Volume.AllowedTypesText;

    public void RefreshAllowed() => OnPropertyChanged(nameof(AllowedText));
}
