using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

/// <summary>扫描范围里可勾选的一块磁盘。</summary>
public sealed class VolumeOptionVm : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isSelected = true;

    public VolumeOptionVm(VolumeRecord volume, Action onChanged)
    {
        Id = volume.Id;
        Letter = $"{volume.DriveLetter}:";
        Tip = volume.IsSystem ? $"{Letter} 系统盘" : $"{Letter} 数据盘";
        _onChanged = onChanged;
    }

    public string Id { get; }

    public string Letter { get; }

    public string Tip { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                _onChanged();
            }
        }
    }

    public void SetSilently(bool value)
    {
        if (_isSelected == value)
        {
            return;
        }

        _isSelected = value;
        OnPropertyChanged(nameof(IsSelected));
    }
}
