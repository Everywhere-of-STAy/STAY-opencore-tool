using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>快照时间线页：列出当前配置的历史快照，支持载入对比 / 回滚 / 删除。</summary>
public sealed class SnapshotViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _status = "打开配置后，每次保存都会自动留一份快照。";
    private SnapshotInfo? _selected;

    public ObservableCollection<SnapshotInfo> Snapshots { get; } = new();
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public SnapshotInfo? SelectedSnapshot
    {
        get => _selected;
        set { if (SetProperty(ref _selected, value)) RaiseCommands(); }
    }

    public RelayCommand RefreshCommand { get; }
    public RelayCommand LoadForCompareCommand { get; }
    public RelayCommand RestoreCommand { get; }
    public RelayCommand DeleteCommand { get; }
    public RelayCommand OpenFolderCommand { get; }

    /// <summary>由 MainWindow 注入：把快照载入为对比的 B 方并跳转 Diff 页。</summary>
    public Action<PlistDocument, string>? CompareWithSnapshot { get; set; }

    public SnapshotViewModel(MainViewModel main)
    {
        _main = main;
        RefreshCommand = new RelayCommand(_ => Refresh());
        LoadForCompareCommand = new RelayCommand(_ => LoadForCompare(), _ => SelectedSnapshot is not null);
        RestoreCommand = new RelayCommand(_ => Restore(), _ => SelectedSnapshot is not null);
        DeleteCommand = new RelayCommand(_ => Delete(), _ => SelectedSnapshot is not null);
        OpenFolderCommand = new RelayCommand(_ => OpenFolder());
        Refresh();
    }

    private string SourcePath => _main.Document?.FilePath ?? string.Empty;

    private void Refresh()
    {
        Snapshots.Clear();
        if (string.IsNullOrEmpty(SourcePath))
        {
            Status = "请先打开一份 config.plist。";
            return;
        }
        foreach (var s in SnapshotService.ListSnapshots(SourcePath))
            Snapshots.Add(s);
        Status = Snapshots.Count == 0
            ? "尚无快照。保存一次配置即可自动生成第一份。"
            : $"共 {Snapshots.Count} 份快照（最新在前）。选中可回滚或载入对比。";
    }

    private void LoadForCompare()
    {
        if (SelectedSnapshot is null) return;
        var doc = SnapshotService.LoadSnapshot(SelectedSnapshot.FilePath);
        if (doc is null) { Status = "快照载入失败（文件可能已损坏）。"; return; }
        doc.Name = SelectedSnapshot.FileName;
        CompareWithSnapshot?.Invoke(doc, SelectedSnapshot.CreatedText);
        Status = $"已载入快照 {SelectedSnapshot.FileName} 进行对比。";
    }

    private void Restore()
    {
        if (SelectedSnapshot is null) return;
        if (string.IsNullOrEmpty(SourcePath)) { Status = "请先打开配置。"; return; }
        if (!SnapshotService.RestoreTo(SelectedSnapshot.FilePath, SourcePath))
        { Status = "回滚失败：目标路径不可写。"; return; }
        PlistDocument? doc;
        try { doc = PlistService.LoadFromFile(SourcePath); }
        catch (Exception ex) { Status = $"回滚后重新载入失败：{ex.Message}（磁盘文件已恢复，可重新打开）。"; return; }
        if (doc is null) { Status = "回滚完成，但重新载入失败，请手动打开配置。"; return; }
        _main.ReplaceDocument(doc);
        Status = $"已回滚到 {SelectedSnapshot.CreatedText}（当前文件已恢复）。";
    }

    private void Delete()
    {
        if (SelectedSnapshot is null) return;
        if (SnapshotService.Delete(SelectedSnapshot.FilePath))
        {
            Status = "已删除该快照。";
            Refresh();
        }
        else Status = "删除失败（文件可能被占用）。";
    }

    private void OpenFolder()
    {
        if (string.IsNullOrEmpty(SourcePath)) { Status = "请先打开配置。"; return; }
        SnapshotService.OpenFolder(SourcePath);
    }

    private void RaiseCommands()
    {
        LoadForCompareCommand.RaiseCanExecuteChanged();
        RestoreCommand.RaiseCanExecuteChanged();
        DeleteCommand.RaiseCanExecuteChanged();
    }
}

/// <summary>配置对比页：递归对比两份 plist，展示键级差异。</summary>
public sealed class DiffViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _status = "选择要对比的两份配置。A 默认为当前打开的配置。";
    private string _nameA = "（未设置）";
    private string _nameB = "（未设置）";
    private bool _isBusy;

    public ObservableCollection<DiffEntry> Entries { get; } = new();
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string NameA { get => _nameA; set => SetProperty(ref _nameA, value); }
    public string NameB { get => _nameB; set => SetProperty(ref _nameB, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }

    public RelayCommand PickACommand { get; }
    public RelayCommand PickBCommand { get; }
    public RelayCommand CompareCommand { get; }
    public RelayCommand ExportCommand { get; }

    private PlistDocument? _docA;
    private PlistDocument? _docB;
    private DiffResult? _lastResult;

    public DiffViewModel(MainViewModel main)
    {
        _main = main;
        PickACommand = new RelayCommand(async _ => await Pick(true));
        PickBCommand = new RelayCommand(async _ => await Pick(false));
        CompareCommand = new RelayCommand(_ => RunCompare());
        ExportCommand = new RelayCommand(async _ => await Export(), _ => _lastResult is not null);

        // 默认 A = 当前文档
        if (main.Document is not null)
        {
            _docA = main.Document;
            NameA = main.Document.Name + "（当前）";
        }
    }

    /// <summary>由快照页注入：把某份快照设为 B 方并立即对比。</summary>
    public void SetB(PlistDocument doc, string label)
    {
        _docB = doc;
        NameB = label;
        RunCompare();
    }

    private async Task Pick(bool isA)
    {
        var path = await FilePickerService.PickFileAsync(
            isA ? "选择基准配置 A" : "选择对比配置 B", "plist");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var doc = PlistService.LoadFromFile(path);
            if (isA) { _docA = doc; NameA = Path.GetFileName(path); }
            else { _docB = doc; NameB = Path.GetFileName(path); }
            Status = isA ? "已设置基准 A，点击「开始对比」。" : "已设置对比 B，点击「开始对比」。";
        }
        catch (Exception ex) { Status = $"载入失败：{ex.Message}"; }
    }

    private void RunCompare()
    {
        if (_docA is null || _docB is null)
        {
            Status = "请先选择两份配置（A 和 B）。";
            return;
        }
        IsBusy = true;
        _lastResult = DiffService.Compare(_docA, _docB);
        Entries.Clear();
        foreach (var e in _lastResult.Entries) Entries.Add(e);
        ExportCommand.RaiseCanExecuteChanged();
        IsBusy = false;
        Status = _lastResult.HasDifferences
            ? $"发现 {_lastResult.Entries.Count} 处差异：新增 {_lastResult.Added} · 删除 {_lastResult.Removed} · 修改 {_lastResult.Modified}"
            : "两份配置完全一致，无差异。";
    }

    private async Task Export()
    {
        if (_lastResult is null) return;
        var path = await FilePickerService.PickSaveFileAsync("导出配置对比报告",
            "config-diff.md", "Markdown 文件", ".md");
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            var md = DiffService.ToMarkdown(_lastResult, NameA, NameB);
            File.WriteAllText(path, md);
            Status = $"对比报告已导出：{Path.GetFileName(path)}";
        }
        catch (Exception ex) { Status = $"导出失败：{ex.Message}"; }
    }
}
