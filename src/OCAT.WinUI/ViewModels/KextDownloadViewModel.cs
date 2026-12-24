using System.Collections.ObjectModel;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>Kext 仓库条目（UI 绑定用）。</summary>
public sealed class KextEntry : ObservableObject
{
    public KextRepo Repo { get; init; } = null!;
    public string Name => Repo.Name;
    public string Category => Repo.Category;
    public string Description => Repo.Description;
    public string NeedsLiluText => Repo.NeedsLilu ? "依赖 Lilu" : "";
    private string _version = "—";
    public string Version { get => _version; set => SetProperty(ref _version, value); }
    // 默认不勾选：96 个 Kext 全勾会一次性注入大量冲突驱动，极易把 EFI 搞崩。
    // 仅预勾 required 的基础驱动（Lilu / VirtualSMC），其余由用户按需选择。
    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }
}

/// <summary>
/// Kext 在线下载页：从 GitHub 官方仓库下载最新 Kext 并注入 EFI。
/// 全新功能（原版仅有 Sync 检查，无自动下载注入）。
/// </summary>
public sealed class KextDownloadViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _efiRoot = string.Empty;
    private string _mirror = "https://github.com/";
    private string _status = "选择 EFI 根目录（如 S:\\），勾选 Kext 后点击下载注入。";
    private bool _isBusy;

    public ObservableCollection<KextEntry> Kexts { get; } = new();
    public string EfiRoot { get => _efiRoot; set => SetProperty(ref _efiRoot, value); }
    public string Mirror { get => _mirror; set => SetProperty(ref _mirror, value); }
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public bool IsBusy { get => _isBusy; set => SetProperty(ref _isBusy, value); }
    public string[] Mirrors => SyncViewModel.MirrorList;

    public RelayCommand RefreshVersionsCommand { get; }
    public RelayCommand DownloadSelectedCommand { get; }
    public RelayCommand PickEfiCommand { get; }
    public RelayCommand OpenKextsDirCommand { get; }

    public KextDownloadViewModel(MainViewModel main)
    {
        _main = main;
        foreach (var r in KextService.GetKnownKexts())
            Kexts.Add(new KextEntry { Repo = r, IsSelected = r.Required });

        RefreshVersionsCommand = new RelayCommand(async _ => await RefreshVersions());
        DownloadSelectedCommand = new RelayCommand(async _ => await DownloadSelected());
        PickEfiCommand = new RelayCommand(_ => PickEfi());
        OpenKextsDirCommand = new RelayCommand(_ => OpenKextsDir());
    }

    private void PickEfi()
    {
        var folder = FilePickerService.PickFolder("选择 ESP 上的 EFI 目录（例如 S:\\EFI）");
        if (!string.IsNullOrEmpty(folder)) EfiRoot = folder;
    }

    private async Task RefreshVersions()
    {
        if (IsBusy) return; // 防止重复点击叠加查询
        IsBusy = true;
        try
        {
        Status = "正在从 GitHub 查询各 Kext 最新版本…";
        KextService.SetMirror(Mirror);

        var snapshot = Kexts.ToList();
        int total = snapshot.Count;
        int done = 0;
        // 修复：原串行查询 96 个 Kext、每个最多 20s，最坏接近 32 分钟且界面假死。
        // 改为限流并行（8 路）——既有速度，又不会瞬间打爆加速节点触发限流。
        // 结果先存进数组，全部完成后统一写回绑定属性，杜绝跨线程改 UI 的风险；
        // Progress<T> 在 UI 线程构造，Report 回调自动回到 UI 线程。
        var results = new (string version, string error)[total];
        IProgress<int> progress = new Progress<int>(n => Status = $"正在查询版本（{n}/{total}）…");
        using var gate = new SemaphoreSlim(8, 8);
        var tasks = snapshot.Select(async (k, i) =>
        {
            await gate.WaitAsync();
            try
            {
                var (_, version, err) = await KextService.GetLatestDownloadAsync(k.Repo);
                results[i] = (version, err);
            }
            catch (Exception ex)
            {
                results[i] = ("", ex.Message);
            }
            finally
            {
                progress.Report(Interlocked.Increment(ref done));
                gate.Release();
            }
        });
        await Task.WhenAll(tasks);

        int ok = 0;
        for (int i = 0; i < total; i++)
        {
            var (version, err) = results[i];
            snapshot[i].Version = string.IsNullOrEmpty(err) ? version : "查询失败";
            if (string.IsNullOrEmpty(err)) ok++;
        }
        Status = $"版本查询完成：{ok}/{total} 成功。";
        }
        catch (Exception ex)
        {
            Status = $"版本查询异常：{ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private async Task DownloadSelected()
    {
        if (IsBusy) return; // 防止下载中反复点击并发写同一 EFI/Kext，导致文件损坏
        if (string.IsNullOrWhiteSpace(EfiRoot))
        {
            Status = "请先选择 EFI 根目录（可用「挂载 ESP」页面先挂载）。";
            return;
        }
        if (!Directory.Exists(EfiRoot))
        {
            Status = "EFI 目录不存在，请检查路径。";
            return;
        }

        var selected = Kexts.Where(k => k.IsSelected).ToList();
        if (selected.Count == 0) { Status = "请至少勾选一个 Kext。"; return; }

        IsBusy = true;
        int success = 0, fail = 0;
        try
        {
            foreach (var k in selected)
            {
                Status = $"正在下载并注入 {k.Name}…";
                var (ok, msg, configChanged) = await KextService.DownloadAndInjectAsync(k.Repo, EfiRoot, _main.Document, Mirror);
                if (ok) success++; else fail++;
                // 注入改写了当前文档的 Kernel.Add：必须通知中枢刷新校验灯、dirty 标记与撤销栈，
                // 否则用户看到的校验状态是旧的，且撤销/保存行为不一致。
                if (ok && configChanged) _main.MarkDirty();
                Status = msg;
            }
            Status = $"批量完成：成功 {success}，失败 {fail}。Kext 已注入 {Path.Combine(EfiRoot, "OC", "Kexts")}";
        }
        catch (Exception ex)
        {
            Status = $"批量下载异常：{ex.Message}";
        }
        finally { IsBusy = false; }
    }

    private void OpenKextsDir()
    {
        var dir = Path.Combine(EfiRoot, "OC", "Kexts");
        if (Directory.Exists(dir)) FilePickerService.OpenFolder(dir);
        else Status = "Kexts 目录不存在，请先下载注入。";
    }
}
