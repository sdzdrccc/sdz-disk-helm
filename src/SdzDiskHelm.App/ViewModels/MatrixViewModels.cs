using System.Collections.ObjectModel;
using SdzDiskHelm.Core.Model;

namespace SdzDiskHelm.App.ViewModels;

public sealed class VolumeHeaderVm
{
    public VolumeHeaderVm(VolumeRecord volume)
    {
        Letter = volume.DriveLetter.ToString();
        Tip = volume.IsSystem ? $"{Letter}: 系统盘" : $"{Letter}: 数据盘";
    }

    public string Letter { get; }
    public string Tip { get; }
}

public sealed class MatrixCellVm : ObservableObject
{
    private readonly VolumeRecord _volume;
    private readonly ContentType _type;
    private readonly Action<VolumeRecord, ContentType, bool> _onChanged;
    private bool _isAllowed;

    public MatrixCellVm(
        VolumeRecord volume,
        ContentType type,
        Action<VolumeRecord, ContentType, bool> onChanged)
    {
        _volume = volume;
        _type = type;
        _onChanged = onChanged;
        _isAllowed = volume.AllowedTypes.Contains(type);
        IsLocked = volume.IsSystem || type == ContentType.System;
    }

    public bool IsLocked { get; }

    public bool IsEditable => !IsLocked;

    public bool IsAllowed
    {
        get => _isAllowed;
        set
        {
            if (IsLocked)
            {
                OnPropertyChanged();
                return;
            }

            if (Set(ref _isAllowed, value))
            {
                _onChanged(_volume, _type, value);
            }
        }
    }
}

public sealed class MatrixRowVm
{
    public MatrixRowVm(ContentType type, IEnumerable<MatrixCellVm> cells)
    {
        Label = type.Display();
        Cells = new ObservableCollection<MatrixCellVm>(cells);
    }

    public string Label { get; }
    public ObservableCollection<MatrixCellVm> Cells { get; }
}
