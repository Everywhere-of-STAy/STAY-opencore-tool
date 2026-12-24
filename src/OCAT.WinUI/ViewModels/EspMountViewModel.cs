using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>
/// ESP 一键挂载页视图模型：进入页面即自动检测、优选、挂载并打开 EFI 目录，
/// 用户无需手动扫描、选分区或填盘符。
/// </summary>
public sealed class EspMountViewModel : ObservableObject
{
    private string _status = "准备自动检测 ESP…";
    private EspPartition? _selected;
    private string _targetDrive = "S";
    private bool _isAdmin;
    private bool _isBusy;
    private string _efiPath = string.Empty;

    public ObservableCollection<EspPartition> Partitions { get; } = new();

    public bool IsAdministrator
    {
        get => _isAdmin;
        set => SetProperty(ref _isAdmin, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            RefreshCommands();
        }
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    /// <summary>已就绪的 EFI 目录路径（未挂载时为空）。</summary>
    public string EfiPath
    {
        get => _efiPath;
        private set
        {
            if (!SetProperty(ref _efiPath, value)) return;
            RefreshCommands();
        }
    }

    public EspPartition? SelectedPartition
    {
        get => _selected;
        set
        {
            if (!SetProperty(ref _selected, value)) return;
            RefreshCommands();
        }
    }

    /// <summary>首选盘符，仅作偏好；被占用时 EspService 会自动挑空闲盘符，用户无需修改。</summary>
    public string TargetDrive
    {
        get => _targetDrive;
        set => SetProperty(ref _targetDrive, value);
    }

    public RelayCommand AutoMountCommand { get; }
    public RelayCommand ElevateCommand { get; }
    public RelayCommand RefreshCommand { get; }
    public RelayCommand MountCommand { get; }
    public RelayCommand OpenEfiCommand { get; }
    public RelayCommand OpenConfigCommand { get; }
    public RelayCommand UnmountCommand { get; }

    public EspMountViewModel()
    {
        IsAdministrator = EspService.IsAdministrator();
        AutoMountCommand = new RelayCommand(_ => AutoMount());
        ElevateCommand = new RelayCommand(_ => Elevate());
        // 兼容旧命令名：同样走全自动流程，不再要求用户手动选中分区
        RefreshCommand = new RelayCommand(_ => AutoMount());
        MountCommand = new RelayCommand(_ => AutoMount());
        OpenEfiCommand = new RelayCommand(_ => OpenEfi(), _ => CanOpenEfi);
        OpenConfigCommand = new RelayCommand(_ => OpenPath(@"EFI\OC\config.plist"), _ => CanOpenConfig);
        UnmountCommand = new RelayCommand(_ => Unmount(), _ => CanUnmount);
    }

    private bool CanOpenEfi =>
        !string.IsNullOrEmpty(EfiPath) || SelectedPartition?.DriveLetter is not null;

    private bool CanOpenConfig
    {
        get
        {
            var drive = SelectedPartition?.DriveLetter;
            return drive is not null && File.Exists(Path.Combine(drive + "\\", "EFI", "OC", "config.plist"));
        }
    }

    private bool CanUnmount => SelectedPartition?.DriveLetter is not null;

    /// <summary>一键完成：自动检测 → 自动优选 → 自动挂载（含避让盘符）→ 打开 EFI 目录。</summary>
    public void AutoMount(bool openFolder = true)
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            Status = "正在自动检测并挂载 ESP…";
            var path = EspService.AutoMount(out var message, TargetDrive);
            RefreshListAndSelectBest();
            EfiPath = path ?? string.Empty;
            Status = message;

            if (path is not null)
            {
                if (openFolder && EspService.OpenInExplorer(path))
                    Status += " · 已打开 EFI 目录";
            }
            else if (!IsAdministrator)
            {
                Status += " · 点「一键提权并挂载」可自动完成";
            }
        }
        catch (Exception ex)
        {
            Status = $"自动挂载异常：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>非管理员时一键 UAC 提权重启，提权后凭 --auto-mount-esp 自动完成挂载。</summary>
    private void Elevate()
    {
        if (IsBusy) return;
        Status = "正在请求管理员权限…";
        if (EspService.TryRelaunchElevated())
        {
            Status = "已请求提权，重启后将自动挂载 ESP…";
            // 提权实例已启动，退出当前非管理员进程，避免桌面留下两个窗口、旧窗口仍显示"无法挂载"。
            Microsoft.UI.Xaml.Application.Current?.Exit();
        }
        else
        {
            Status = "提权已取消或被拒绝；也可以手动以管理员身份运行本程序。";
        }
    }

    /// <summary>重新扫描并自动选中最佳 ESP（保留为备用，主流程无需点击）。</summary>
    private void RefreshListAndSelectBest()
    {
        Partitions.Clear();
        try
        {
            var list = EspService.Enumerate();
            foreach (var p in list)
                Partitions.Add(p);

            // 与服务层共用同一优选判定，自动选中最佳分区，用户无需手动挑
            SelectedPartition = EspService.PickBest(list);
        }
        catch (Exception ex)
        {
            Status = $"扫描失败：{ex.Message}";
        }
    }

    private void OpenEfi()
    {
        var path = EfiPath;
        if (string.IsNullOrEmpty(path) && SelectedPartition?.DriveLetter is not null)
            path = Path.Combine(SelectedPartition.DriveLetter + "\\", "EFI");
        if (string.IsNullOrEmpty(path)) return;
        Status = EspService.OpenInExplorer(path) ? $"已打开：{path}" : $"无法打开：{path}";
    }

    private void OpenPath(string relative)
    {
        if (SelectedPartition?.DriveLetter is null) return;
        var full = Path.Combine(SelectedPartition.DriveLetter + "\\", relative);
        Status = EspService.OpenInExplorer(full) ? $"已打开：{full}" : $"无法打开：{full}";
    }

    private void Unmount()
    {
        if (SelectedPartition?.DriveLetter is null) return;
        if (EspService.Unmount(SelectedPartition.DriveLetter, out var error))
        {
            var letter = SelectedPartition.DriveLetter;
            Status = $"已卸载 {letter}。";
            EfiPath = string.Empty;
            // EspPartition 非 INotifyPropertyChanged，直接改 DriveLetter 不会刷新列表项显示；
            // 重新枚举让 DisplayName（[S:] → [待挂载]）与 CanOpenConfig 与系统真实状态一致。
            RefreshListAndSelectBest();
        }
        else
        {
            Status = $"卸载失败：{error}";
        }
    }

    private void RefreshCommands()
    {
        AutoMountCommand.RaiseCanExecuteChanged();
        ElevateCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        MountCommand.RaiseCanExecuteChanged();
        OpenEfiCommand.RaiseCanExecuteChanged();
        OpenConfigCommand.RaiseCanExecuteChanged();
        UnmountCommand.RaiseCanExecuteChanged();
    }
}
