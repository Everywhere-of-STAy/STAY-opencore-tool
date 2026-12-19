using System.Collections.ObjectModel;
using OCAT.WinUI.Helpers;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>
/// 应用主视图模型：管理当前配置文档、导航与文件操作。
/// 对应原项目 mainwindow.cpp 中的主控逻辑。
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private PlistDocument? _document;
    private string _statusMessage = "就绪";
    private string _windowTitle = "STAY-opencore tool";
    private readonly UndoRedoService _undoRedo = new();

    /// <summary>文档内容被撤销/重做恢复后触发，页面据此重新绑定缓存的节点引用。</summary>
    public event Action? DocumentRestored;

    public PlistDocument? Document
    {
        get => _document;
        private set
        {
            if (SetProperty(ref _document, value))
            {
                OnPropertyChanged(nameof(HasDocument));
                SaveCommand.RaiseCanExecuteChanged();
                SaveAsCommand.RaiseCanExecuteChanged();
                RefreshSections();
                RefreshValidation();
                // 切换/载入新文档时清空上一份配置的撤销历史：
                // 否则在新文档按 Ctrl+Z 会把旧文档的节点状态灌进来，造成数据串味。
                _undoRedo.Clear();
                if (value is not null) _undoRedo.Commit(value);
                RaiseUndoRedoState();
            }
        }
    }

    public bool HasDocument => Document is not null;
    public bool CanUndo => HasDocument && _undoRedo.CanUndo;
    public bool CanRedo => HasDocument && _undoRedo.CanRedo;

    // ---- OC 校验状态（顶栏状态灯，对齐原版顶部校验反馈）----
    private string _validationText = "未加载配置";
    private string _validationGlyph = "\uE946";   // Info
    private string _validationColor = "#8A8A8A";  // 灰

    /// <summary>顶栏校验状态文案，如 "校验通过" / "2 错误 3 警告"。</summary>
    public string ValidationText { get => _validationText; private set => SetProperty(ref _validationText, value); }
    /// <summary>顶栏校验状态图标（Segoe Fluent Icons glyph）。</summary>
    public string ValidationGlyph { get => _validationGlyph; private set => SetProperty(ref _validationGlyph, value); }
    /// <summary>顶栏校验状态颜色：绿=通过、红=错误、橙=警告、灰=未加载。</summary>
    public string ValidationColor { get => _validationColor; private set => SetProperty(ref _validationColor, value); }

    /// <summary>重新计算当前配置的校验状态（文档加载/保存/编辑后调用）。</summary>
    public void RefreshValidation()
    {
        if (Document is null)
        {
            ValidationText = "未加载配置";
            ValidationGlyph = "\uE946";
            ValidationColor = "#8A8A8A";
            return;
        }
        var issues = OcValidateService.Validate(Document);
        int errors = issues.Count(i => i.Severity == ValidationIssue.SeverityLevel.Error);
        int warns = issues.Count(i => i.Severity == ValidationIssue.SeverityLevel.Warning);
        if (errors > 0)
        {
            ValidationText = $"{errors} 错误{(warns > 0 ? $" · {warns} 警告" : "")}";
            ValidationGlyph = "\uE783";   // Error
            ValidationColor = "#E81123";
        }
        else if (warns > 0)
        {
            ValidationText = $"{warns} 警告";
            ValidationGlyph = "\uE7BA";   // Warning
            ValidationColor = "#F7630C";
        }
        else
        {
            ValidationText = "校验通过";
            ValidationGlyph = "\uE73E";   // CheckMark
            ValidationColor = "#107C10";
        }
    }

    public ObservableCollection<SectionInfo> Sections { get; } = new();

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string WindowTitle
    {
        get => _windowTitle;
        set => SetProperty(ref _windowTitle, value);
    }

    public RelayCommand OpenCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand SaveAsCommand { get; }
    public RelayCommand LoadSampleCommand { get; }
    public RelayCommand UndoCommand { get; }
    public RelayCommand RedoCommand { get; }

    /// <summary>由 MainWindow 注入，用于弹出文件对话框（返回 null 表示取消）。</summary>
    public Func<Task<string?>>? PickOpenFileAsync { get; set; }
    public Func<string, Task<string?>>? PickSaveFileAsync { get; set; }
    public Action<string, string>? ShowInfoDialog { get; set; }

    public MainViewModel()
    {
        OpenCommand = new RelayCommand(async _ => await OpenDocumentAsync());
        SaveCommand = new RelayCommand(_ => SaveDocument(), _ => HasDocument);
        SaveAsCommand = new RelayCommand(async _ => await SaveAsDocumentAsync(), _ => HasDocument);
        LoadSampleCommand = new RelayCommand(_ => LoadSample());
        UndoCommand = new RelayCommand(_ => Undo(), _ => CanUndo);
        RedoCommand = new RelayCommand(_ => Redo(), _ => CanRedo);
    }

    private void Undo()
    {
        if (Document is null) return;
        var msg = _undoRedo.Undo(Document);
        if (msg is null) return;
        Document.IsDirty = true;
        StatusMessage = msg;
        RefreshValidation();
        RaiseUndoRedoState();
        DocumentRestored?.Invoke(); // 通知编辑页重绑新节点
    }

    private void Redo()
    {
        if (Document is null) return;
        var msg = _undoRedo.Redo(Document);
        if (msg is null) return;
        Document.IsDirty = true;
        StatusMessage = msg;
        RefreshValidation();
        RaiseUndoRedoState();
        DocumentRestored?.Invoke();
    }

    private void RaiseUndoRedoState()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoCommand.RaiseCanExecuteChanged();
        RedoCommand.RaiseCanExecuteChanged();
    }

    private void RefreshSections()
    {
        Sections.Clear();
        foreach (var s in OpenCoreCatalog.Sections)
            Sections.Add(s);
    }

    private async Task OpenDocumentAsync()
    {
        if (PickOpenFileAsync is null)
            return;
        var path = await PickOpenFileAsync();
        if (!string.IsNullOrEmpty(path))
            TryLoad(path);
    }

    private void LoadSample()
    {
        var sample = Path.Combine(AppContext.BaseDirectory, "SampleData", "SampleConfig.plist");
        if (!File.Exists(sample))
        {
            StatusMessage = "示例配置未找到。";
            ShowInfoDialog?.Invoke("无法加载示例", "示例配置文件缺失，请检查安装目录。");
            return;
        }
        TryLoad(sample);
    }

    private void TryLoad(string path)
    {
        try
        {
            var doc = PlistService.LoadFromFile(path);
            Document = doc;
            WindowTitle = $"{doc.Name} · STAY-opencore tool";
            StatusMessage = $"已打开 {Path.GetFileName(path)} · 顶层 {doc.Root.Children.Count} 个键";
        }
        catch (Exception ex)
        {
            StatusMessage = $"打开失败：{ex.Message}";
            ShowInfoDialog?.Invoke("打开失败", ex.Message);
        }
    }

    private void SaveDocument()
    {
        if (Document is null)
            return;
        if (string.IsNullOrEmpty(Document.FilePath))
        {
            _ = SaveAsDocumentAsync();
            return;
        }
        try
        {
            // 修复：读取设置页开关——此前 AutoBackup / AutoValidate 从未被保存流程读取，
            // 用户在设置页关掉开关后依然照常备份/校验，开关形同虚设。
            bool autoBackup = SettingsStore.GetBool("AutoBackup", true);
            bool autoValidate = SettingsStore.GetBool("AutoValidate", true);

            // 原版隐藏功能：保存前先把旧配置备份为 oldConfig.plist（受 AutoBackup 开关控制）
            bool oldConfigBackedUp = false;
            if (autoBackup)
            {
                try
                {
                    if (File.Exists(Document.FilePath))
                    {
                        var dir = Path.GetDirectoryName(Document.FilePath) ?? string.Empty;
                        var backup = Path.Combine(dir, "oldConfig.plist");
                        File.Copy(Document.FilePath, backup, true);
                        oldConfigBackedUp = true;
                    }
                }
                catch { /* 备份失败不阻断保存 */ }
            }

            // 新功能：保存前自动留一份带时间戳的快照（安全网时间线，独立于 oldConfig 开关常驻）
            var snapshot = SnapshotService.CreateSnapshot(Document.FilePath);

            PlistService.SaveToFile(Document, Document.FilePath);
            _undoRedo.Commit(Document); // 保存后开启新一轮编辑会话
            RaiseUndoRedoState();
            var note = snapshot is not null ? " · 已留快照"
                     : oldConfigBackedUp ? " · 旧版已备份为 oldConfig.plist" : "";
            StatusMessage = $"已保存：{Path.GetFileName(Document.FilePath)}" + note;

            // 保存时自动校验（受 AutoValidate 开关控制）：发现错误时明确提示。
            // 顶栏状态灯的实时校验不受此开关影响，它只是一次性的"保存时体检"。
            if (autoValidate)
            {
                var issues = OcValidateService.Validate(Document);
                int errors = issues.Count(i => i.Severity == ValidationIssue.SeverityLevel.Error);
                if (errors > 0) StatusMessage += $" · 校验发现 {errors} 个错误";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = $"保存失败：{ex.Message}";
            ShowInfoDialog?.Invoke("保存失败", ex.Message);
        }
    }

    private async Task SaveAsDocumentAsync()
    {
        if (Document is null || PickSaveFileAsync is null)
            return;
        var path = await PickSaveFileAsync(Document.Name ?? "config.plist");
        if (string.IsNullOrEmpty(path))
            return;
        try
        {
            PlistService.SaveToFile(Document, path);
            Document.Name = Path.GetFileNameWithoutExtension(path);
            WindowTitle = $"{Document.Name} · STAY-opencore tool";
            // 修复：另存为也是一次保存，必须和 SaveDocument 一样重置撤销栈基线。
            // 否则随后立即编辑会并入上一会话，撤销时跳回到另存为之前的旧状态。
            _undoRedo.Commit(Document);
            RaiseUndoRedoState();
            StatusMessage = $"已另存为：{Path.GetFileName(path)}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"另存失败：{ex.Message}";
            ShowInfoDialog?.Invoke("另存失败", ex.Message);
        }
    }

    /// <summary>用外部加载的文档替换当前文档（数据库加载预设配置时使用）。</summary>
    public void ReplaceDocument(PlistDocument doc)
    {
        Document = doc;
        WindowTitle = $"{doc.Name ?? "config"} · STAY-opencore tool";
        StatusMessage = $"已加载：{doc.Name}";
    }

    /// <summary>节点值被编辑时由页面调用，标记文档已修改。</summary>
    public void MarkDirty()
    {
        if (Document is not null)
        {
            Document.IsDirty = true;
            StatusMessage = "有未保存的更改";
            _undoRedo.MarkDirty(Document);
            RaiseUndoRedoState();
            RefreshValidation();
        }
    }
}
