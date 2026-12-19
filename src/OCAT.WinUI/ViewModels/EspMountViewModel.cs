using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>ESP 挂载页视图模型。</summary>
public sealed class EspMountViewModel : ObservableObject
{
    private string _status = "就绪 · 点击“刷新”扫描 ESP 分区";
    private EspPartition? _selected;
    private string _targetDrive = "S";
    private bool _isAdmin;

    public ObservableCollection<EspPartition> Partitions { get; } = new();

    public bool IsAdministrator
    {
        get => _isAdmin;
        set => SetProperty(ref _isAdmin, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public EspPartition? SelectedPartition
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            // 选中/取消选中分区后，挂载、打开、卸载按钮的可用性都要重算，
            // 否则按钮永远停在初始禁用态，用户即使选中 ESP 也点不了“挂载”。
            RefreshCommands();
        }
    }

    public string TargetDrive
    {
        get => _targetDrive;
        set => SetProperty(ref _targetDrive, value);
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand MountCommand { get; }
    public RelayCommand OpenEfiCommand { get; }
    public RelayCommand OpenConfigCommand { get; }
    public RelayCommand UnmountCommand { get; }

    public EspMountViewModel()
    {
        IsAdministrator = EspService.IsAdministrator();
        RefreshCommand = new RelayCommand(_ => Refresh());
        MountCommand = new RelayCommand(_ => Mount(), _ => SelectedPartition is not null);
        OpenEfiCommand = new RelayCommand(_ => OpenPath("EFI"), _ => CanOpen);
        OpenConfigCommand = new RelayCommand(_ => OpenPath(@"EFI\OC\config.plist"), _ => CanOpen);
        UnmountCommand = new RelayCommand(_ => Unmount(), _ => CanOpen);
    }

    private bool CanOpen => SelectedPartition?.DriveLetter is not null;

    private void Refresh()
    {
        Partitions.Clear();
        try
        {
            var list = EspService.Enumerate();
            foreach (var p in list)
                Partitions.Add(p);
            Status = list.Count == 0
                ? "未找到 ESP 分区。请确认磁盘为 GPT 分区表且存在 EFI 系统分区。"
                : $"找到 {list.Count} 个 ESP 分区。";
        }
        catch (Exception ex)
        {
            Status = $"扫描失败：{ex.Message}";
        }
    }

    private void Mount()
    {
        if (SelectedPartition is null) return;
        if (SelectedPartition.DriveLetter is not null)
        {
            Status = $"该 ESP 已挂载到 {SelectedPartition.DriveLetter}，无需重复挂载。";
            return;
        }

        var mounted = EspService.Mount(SelectedPartition, TargetDrive, out var error);
        if (mounted is null)
        {
            Status = $"挂载失败：{error}";
            return;
        }

        SelectedPartition.DriveLetter = mounted;
        Status = $"已挂载到 {mounted}。可点击“打开 EFI 目录”查看。";
        RefreshCommands();
    }

    private void OpenPath(string relative)
    {
        if (SelectedPartition?.DriveLetter is null) return;
        var full = Path.Combine(SelectedPartition.DriveLetter + "\\", relative);
        if (!EspService.OpenInExplorer(full))
            Status = $"无法打开：{full}";
        else
            Status = $"已打开：{full}";
    }

    private void Unmount()
    {
        if (SelectedPartition?.DriveLetter is null) return;
        if (EspService.Unmount(SelectedPartition.DriveLetter, out var error))
        {
            Status = $"已卸载 {SelectedPartition.DriveLetter}。";
            SelectedPartition.DriveLetter = null;
            RefreshCommands();
        }
        else
        {
            Status = $"卸载失败：{error}";
        }
    }

    private void RefreshCommands()
    {
        MountCommand.RaiseCanExecuteChanged();
        OpenEfiCommand.RaiseCanExecuteChanged();
        OpenConfigCommand.RaiseCanExecuteChanged();
        UnmountCommand.RaiseCanExecuteChanged();
    }
}
