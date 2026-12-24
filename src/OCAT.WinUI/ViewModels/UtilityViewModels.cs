using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>OC 校验页。</summary>
public sealed class ValidateViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _summary = "点击“开始校验”检查配置。";
    private bool _hasRun;

    public ObservableCollection<ValidationIssue> Issues { get; } = new();
    public string Summary { get => _summary; set => SetProperty(ref _summary, value); }
    public bool HasRun { get => _hasRun; set => SetProperty(ref _hasRun, value); }

    public RelayCommand ValidateCommand { get; }
    public RelayCommand OpenExternalCommand { get; }
    public RelayCommand ExportReportCommand { get; }

    public ValidateViewModel(MainViewModel main)
    {
        _main = main;
        ValidateCommand = new RelayCommand(_ => Run());
        OpenExternalCommand = new RelayCommand(_ => OpenOCValidatePage());
        ExportReportCommand = new RelayCommand(async _ => await ExportReport(), _ => HasRun);
    }

    private void Run()
    {
        Issues.Clear();
        if (_main.Document is null)
        {
            Summary = "请先打开一份 config.plist。";
            return;
        }
        var result = OcValidateService.Validate(_main.Document);
        foreach (var i in result) Issues.Add(i);
        var errors = result.Count(i => i.Severity == ValidationIssue.SeverityLevel.Error);
        var warns = result.Count(i => i.Severity == ValidationIssue.SeverityLevel.Warning);
        Summary = $"校验完成：{errors} 错误 · {warns} 警告 · {result.Count} 条结果";
        HasRun = true;
        ExportReportCommand.RaiseCanExecuteChanged();
    }

    private async Task ExportReport()
    {
        if (_main.Document is null) { Summary = "请先打开配置再导出报告。"; return; }
        var path = await FilePickerService.PickSaveFileAsync("导出校验报告",
            "oc-validate-report.md", "Markdown 文件", ".md");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var errors = Issues.Count(i => i.Severity == ValidationIssue.SeverityLevel.Error);
            var warns = Issues.Count(i => i.Severity == ValidationIssue.SeverityLevel.Warning);
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# OpenCore 配置校验报告");
            sb.AppendLine();
            sb.AppendLine($"- 配置文件：{_main.Document.Name}");
            sb.AppendLine($"- 校验时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"- 结果：{errors} 错误 · {warns} 警告 · {Issues.Count} 条");
            sb.AppendLine();
            sb.AppendLine("| 级别 | 分区 | 说明 |");
            sb.AppendLine("|---|---|---|");
            foreach (var i in Issues)
            {
                var detail = i.Message.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
                sb.AppendLine($"| {i.SeverityText} | `{i.Section}` | {detail} |");
            }
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine("> 由 STAY-opencore tool 生成（内建启发式校验，仅供参考，最终以 ocvalidate 为准）。");
            File.WriteAllText(path, sb.ToString());
            Summary = $"校验报告已导出：{Path.GetFileName(path)}";
        }
        catch (Exception ex) { Summary = $"导出失败：{ex.Message}"; }
    }

    private void OpenOCValidatePage() =>
        GitHubService.OpenUrl("https://github.com/acidanthera/OpenCorePkg/releases");
}

/// <summary>配置数据库页。</summary>
public sealed class DatabaseViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _filter = string.Empty;
    private BaseConfigItem? _selected;
    private string _status = "选择一份基础配置，可加载或据此生成 EFI。";

    public ObservableCollection<BaseConfigItem> Configs { get; } = new();
    public string Filter { get => _filter; set { if (SetProperty(ref _filter, value)) ApplyFilter(); } }
    public BaseConfigItem? SelectedConfig { get => _selected; set { SetProperty(ref _selected, value); RaiseCommands(); } }
    public string Status { get => _status; set => SetProperty(ref _status, value); }

    public RelayCommand LoadCommand { get; }
    public RelayCommand GenerateEfiCommand { get; }
    public RelayCommand BackupEfiCommand { get; }
    public RelayCommand OpenDirCommand { get; }

    private List<BaseConfigItem> _all = new();

    public DatabaseViewModel(MainViewModel main)
    {
        _main = main;
        _all = DatabaseService.GetBaseConfigs();
        ApplyFilter();
        LoadCommand = new RelayCommand(_ => Load(), _ => SelectedConfig is not null);
        GenerateEfiCommand = new RelayCommand(async _ => await GenerateEfi(), _ => SelectedConfig is not null || _main.HasDocument);
        BackupEfiCommand = new RelayCommand(async _ => await BackupEfi());
        OpenDirCommand = new RelayCommand(_ => OpenDir());
        // 文档打开/关闭会改变 HasDocument，必须刷新「生成 EFI」按钮可用性，否则按钮一直停在旧状态
        _main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.HasDocument)) RaiseCommands();
        };
    }

    private void ApplyFilter()
    {
        Configs.Clear();
        var q = _filter?.Trim() ?? "";
        foreach (var c in _all.Where(c => string.IsNullOrEmpty(q) || c.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)))
            Configs.Add(c);
    }

    private void Load()
    {
        if (SelectedConfig is null) return;
        var doc = DatabaseService.LoadBaseConfig(SelectedConfig);
        _main.ReplaceDocument(doc);
        Status = $"已加载：{SelectedConfig.DisplayName}";
    }

    private async Task GenerateEfi()
    {
        var doc = _main.Document ?? (SelectedConfig is not null ? DatabaseService.LoadBaseConfig(SelectedConfig) : null);
        if (doc is null) { Status = "请先选择配置。"; return; }
        var picker = FilePickerService.PickFolder("选择 EFI 生成位置（将在此创建 EFI 目录）");
        if (string.IsNullOrEmpty(picker)) return;
        var r = DatabaseService.GenerateEfi(doc, picker);
        Status = r.message;
        if (r.ok) await Task.CompletedTask;
    }

    private async Task BackupEfi()
    {
        var source = FilePickerService.PickFolder("选择要备份的 EFI 目录（ESP 上的 EFI 文件夹）");
        if (string.IsNullOrEmpty(source)) return;
        var dest = FilePickerService.PickFolder("选择备份保存位置");
        if (string.IsNullOrEmpty(dest)) return;
        var r = DatabaseService.BackupEfi(source, dest);
        Status = r.message;
        await Task.CompletedTask;
    }

    private void OpenDir()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Assets", "BaseConfigs");
        if (Directory.Exists(dir)) FilePickerService.OpenFolder(dir);
        else Status = "基础配置目录不存在。";
    }

    private void RaiseCommands()
    {
        LoadCommand.RaiseCanExecuteChanged();
        GenerateEfiCommand.RaiseCanExecuteChanged();
    }
}
