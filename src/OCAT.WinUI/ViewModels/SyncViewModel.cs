using System.Collections.ObjectModel;
using System.Globalization;
using System.IO.Compression;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.ViewModels;

/// <summary>可下载的发布项（Kext / OpenCore）。</summary>
public sealed class ReleaseItem : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string CurrentVersion { get; init; } = "—";
    public string LatestVersion { get; init; } = "—";
    public string Url { get; init; } = string.Empty;
    public bool IsSelected { get; set; } = true;
    public string SizeText { get; init; } = string.Empty;
}

/// <summary>
/// 同步更新页（原 syncocdialog）。
/// 国内优化：内置多组 GitHub 加速镜像，可一键替换下载域名。
/// </summary>
public sealed class SyncViewModel : ObservableObject
{
    private string _status = "点击“检查更新”从 GitHub 获取 OpenCore / Kext 最新版本（网页抓取，无需 Token）。";
    // 国内优化：中文环境默认使用家族加速引擎的首个可用节点
    private string _mirror = CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
        ? MirrorList[0]
        : "https://github.com/";
    private bool _isChecking;
    private double _downloadProgress;
    private string _selectedVersion = "Latest Version";
    private bool _useDebug;

    public ObservableCollection<ReleaseItem> Items { get; } = new();

    // ---- OpenCore 版本同步（对齐原版 comboOCVersions + 全量包同步）----
    /// <summary>可选 OC 版本列表（Latest + 历史版本，仿原版动态生成）。</summary>
    public IReadOnlyList<string> OcVersions { get; }

    public string SelectedVersion
    {
        get => _selectedVersion;
        set => SetProperty(ref _selectedVersion, value);
    }

    /// <summary>是否使用 DEBUG 版全量包（原版 actionDEBUG）。</summary>
    public bool UseDebug
    {
        get => _useDebug;
        set
        {
            if (SetProperty(ref _useDebug, value))
                OpenCoreVersionService.UseDebug = value;
        }
    }

    /// <summary>当前 OC 版本显示文本（顶栏同源）。</summary>
    public string CurrentVersionText => OpenCoreVersionService.DisplayText;

    // 国内用户 GitHub 加速镜像，统一取家族加速引擎的节点表（gh-proxy.com 等实测可用节点）。
    // 原版 dlgpreference 的镜像列表大面积失效，改用 NetAccelService 统一维护。
    public static readonly string[] MirrorList = OCAT.WinUI.Services.NetAccelService.UserMirrors;

    public string[] Mirrors => MirrorList;
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    public string Mirror { get => _mirror; set => SetProperty(ref _mirror, value); }
    public bool IsChecking { get => _isChecking; set => SetProperty(ref _isChecking, value); }
    /// <summary>下载进度（0–100），供进度条绑定。</summary>
    public double DownloadProgress { get => _downloadProgress; set => SetProperty(ref _downloadProgress, value); }

    public RelayCommand CheckCommand { get; }
    public RelayCommand OpenDownloadCommand { get; }
    public RelayCommand DownloadAndSyncCommand { get; }
    public RelayCommand OpenReleasesCommand { get; }
    public RelayCommand SyncOnlineCommand { get; }
    public RelayCommand ImportLocalCommand { get; }

    /// <summary>由页面注入：选择本地全量包 zip（返回 null 表示取消）。</summary>
    public Func<Task<string?>>? PickPackageAsync { get; set; }
    /// <summary>同步成功后通知（用于刷新顶栏版本徽标 / 校验灯）。</summary>
    public Action? OnVersionSynced { get; set; }

    public SyncViewModel()
    {
        // 版本列表：Latest + 历史版本（动态生成到 0.6.2）
        OcVersions = OpenCoreVersionService.BuildVersionList();
        SelectedVersion = OpenCoreVersionService.Current == "Latest Version"
            ? "Latest Version"
            : (OcVersions.Contains(OpenCoreVersionService.Current) ? OpenCoreVersionService.Current : "Latest Version");
        _useDebug = OpenCoreVersionService.UseDebug;

        CheckCommand = new RelayCommand(async _ => await CheckUpdates());
        OpenDownloadCommand = new RelayCommand(param =>
        {
            if (param is ReleaseItem item && !string.IsNullOrEmpty(item.Url))
                GitHubService.OpenUrl(ApplyMirror(item.Url));
        });
        // 一键：工具自己下载全量包 → 校验 → 解压同步 → 自动切换版本/刷新顶栏与校验灯
        DownloadAndSyncCommand = new RelayCommand(async param => await DownloadAndSync(param as ReleaseItem));
        OpenReleasesCommand = new RelayCommand(_ => GitHubService.OpenUrl(OpenCoreVersionService.ReleasePageUrl(SelectedVersion)));
        SyncOnlineCommand = new RelayCommand(async _ => await SyncOnline());
        ImportLocalCommand = new RelayCommand(async _ => await ImportLocal());
    }

    /// <summary>
    /// 一键下载并自动同步：由工具通过国内加速引擎下载 OpenCore 全量包，
    /// 自动校验完整性、解压导入 Sample.plist 模板、切换当前版本并刷新顶栏徽标与校验灯。
    /// 用户点一次「下载并同步」即可，无需浏览器下载或手动导入。
    /// </summary>
    private async Task DownloadAndSync(ReleaseItem? item)
    {
        var url = item?.Url;
        if (string.IsNullOrEmpty(url))
        {
            await SyncOnline();
            return;
        }
        if (IsChecking) return;
        IsChecking = true;
        DownloadProgress = 0;
        try
        {
            var fileName = Path.GetFileName(new Uri(url!).LocalPath);
            var version = InferVersion(fileName) ?? SelectedVersion;
            if (version == "Latest Version") version = OpenCoreVersionService.Current;
            UseDebug = url!.Contains("DEBUG", StringComparison.OrdinalIgnoreCase);

            var dir = OpenCoreVersionService.PackageDir(version);
            var zipPath = Path.Combine(dir, fileName);

            // 已有 zip 先校验完整性，损坏的删掉重下（避免上次中断残留导致反复解压失败）
            if (File.Exists(zipPath) && !IsValidZip(zipPath))
            {
                Status = "检测到损坏的本地全量包，正在重新下载…";
                try { File.Delete(zipPath); } catch { }
            }
            if (!File.Exists(zipPath))
            {
                Status = $"正在下载 OpenCore {version} 全量包（国内加速）…";
                var progress = new Progress<double>(p => DownloadProgress = p);
                await NetAccelService.DownloadFileAsync(url!, zipPath, progress);
            }
            else
            {
                DownloadProgress = 100;
                Status = $"已存在完整全量包，正在自动同步 OpenCore {version}…";
            }

            var (ok, template, msg) = OpenCoreVersionService.SyncFromPackage(zipPath, version);
            if (ok)
            {
                DownloadProgress = 100;
                Status = $"已下载并自动同步 OpenCore {version} · 配置模板：{Path.GetFileName(template)}";
                SelectedVersion = version;
                OnPropertyChanged(nameof(CurrentVersionText));
                OnVersionSynced?.Invoke();
            }
            else
            {
                DownloadProgress = 0;
                Status = msg;
            }
        }
        catch (Exception ex)
        {
            DownloadProgress = 0;
            Status = $"下载并同步失败：{ex.Message}。可切换镜像或使用「导入本地全量包」。";
        }
        finally { IsChecking = false; DownloadProgress = 0; }
    }

    /// <summary>
    /// 在线同步：先把 "Latest Version" 解析为实际 tag，再按版本从 GitHub release 下载全量包，
    /// 解压提取 Sample.plist 作为该版本配置模板（走 NetAccelService 国内加速）。
    /// </summary>
    private async Task SyncOnline()
    {
        if (IsChecking) return; // 防止检查/同步并发：两者共用状态且会写同一 zip
        IsChecking = true;
        DownloadProgress = 0;
        try
        {
            var version = SelectedVersion;
            if (version == "Latest Version")
            {
                Status = "正在解析最新 OpenCore 版本…";
                var (rel, err) = await GitHubService.GetLatestReleaseAsync("acidanthera", "OpenCorePkg");
                if (rel is null) { Status = $"解析最新版本失败：{err}"; return; }
                version = rel.Tag;
            }

            var url = OpenCoreVersionService.DownloadUrl(version, UseDebug);
            var dir = OpenCoreVersionService.PackageDir(version);
            var zipPath = Path.Combine(dir, Path.GetFileName(new Uri(url).LocalPath));

            // 修复：已有的 zip 必须校验完整性，损坏的（上次下载中断残留）删掉重下，
            // 否则会反复用坏包解压失败。
            bool usable = File.Exists(zipPath) && IsValidZip(zipPath);
            if (!usable)
            {
                if (File.Exists(zipPath))
                {
                    Status = "检测到损坏的本地全量包，正在重新下载…";
                    try { File.Delete(zipPath); } catch { }
                }
                else
                {
                    Status = $"正在下载 OpenCore {version} 全量包（国内加速）…";
                }
                var progress = new Progress<double>(p => DownloadProgress = p);
                await NetAccelService.DownloadFileAsync(url, zipPath, progress);
            }
            else
            {
                DownloadProgress = 100;
                Status = "已存在本地全量包，直接导入…";
            }

            var (ok, template, msg) = OpenCoreVersionService.SyncFromPackage(zipPath, version);
            Status = ok ? $"已自动同步 OpenCore {version} · {msg}" : msg;
            DownloadProgress = ok ? 100 : 0;
            if (ok)
            {
                SelectedVersion = version;
                OnPropertyChanged(nameof(CurrentVersionText));
                OnVersionSynced?.Invoke();
            }
        }
        catch (Exception ex)
        {
            DownloadProgress = 0;
            Status = $"在线同步失败：{ex.Message}。可改用「导入本地全量包」或检查网络/镜像设置。";
        }
        finally { IsChecking = false; DownloadProgress = 0; }
    }

    /// <summary>导入用户自己下载的 OpenCore 全量包 zip。</summary>
    private async Task ImportLocal()
    {
        if (PickPackageAsync is null) { Status = "当前环境不支持选择文件。"; return; }
        var zip = await PickPackageAsync();
        if (string.IsNullOrEmpty(zip)) return;

        // 从文件名推断版本：OpenCore-1.0.2-RELEASE.zip -> 1.0.2
        var version = InferVersion(Path.GetFileName(zip)) ?? SelectedVersion;
        if (version == "Latest Version") version = OpenCoreVersionService.Current;

        // 导入的若是 DEBUG 全量包，必须同步 UseDebug，否则顶栏徽标和持久化设置仍显示 RELEASE
        if (zip!.Contains("DEBUG", StringComparison.OrdinalIgnoreCase)) UseDebug = true;
        else if (zip!.Contains("RELEASE", StringComparison.OrdinalIgnoreCase)) UseDebug = false;
        OpenCoreVersionService.RaiseChanged();

        var (ok, template, msg) = OpenCoreVersionService.SyncFromPackage(zip!, version);
        Status = msg;
        if (ok)
        {
            SelectedVersion = version;
            OnPropertyChanged(nameof(CurrentVersionText));
            OnVersionSynced?.Invoke();
        }
    }

    private static string? InferVersion(string fileName)
    {
        var m = System.Text.RegularExpressions.Regex.Match(fileName, @"(\d+\.\d+\.\d+)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>校验 zip 是否完整（能打开且中央目录条目可读）。</summary>
    private static bool IsValidZip(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return archive.Entries.Count > 0;
        }
        catch { return false; }
    }

    private async Task CheckUpdates()
    {
        if (IsChecking) return; // 防止检查/同步并发
        IsChecking = true;
        try
        {
            Status = "正在检查 OpenCore 最新版本（网页抓取，无需 Token）…";

            // 走 Atom feed 网页抓取，不消耗 API 配额、无需 Token
            var (rel, err) = await GitHubService.GetLatestReleaseAsync("acidanthera", "OpenCorePkg");
            Items.Clear();
            if (rel is not null)
            {
                // 按版本构造 RELEASE / DEBUG 两个全量包下载项（网页抓取无资产清单，直接构造 URL）
                Items.Add(new ReleaseItem
                {
                    Name = $"OpenCore-{rel.Tag}-RELEASE.zip",
                    LatestVersion = rel.Tag,
                    Url = OpenCoreVersionService.DownloadUrl(rel.Tag, false),
                    SizeText = "全量包"
                });
                Items.Add(new ReleaseItem
                {
                    Name = $"OpenCore-{rel.Tag}-DEBUG.zip",
                    LatestVersion = rel.Tag,
                    Url = OpenCoreVersionService.DownloadUrl(rel.Tag, true),
                    SizeText = "全量包"
                });
                Status = $"OpenCore 最新版本：{rel.Tag}（网页抓取，无访问限制）· 发布页：{rel.HtmlUrl}";
            }
            else
            {
                Status = $"检查失败：{err}。可切换镜像或使用「导入本地全量包」后重试。";
            }
        }
        catch (Exception ex)
        {
            Status = $"检查更新异常：{ex.Message}";
        }
        finally { IsChecking = false; DownloadProgress = 0; }
    }

    /// <summary>把 GitHub 下载链接替换为所选镜像。</summary>
    private string ApplyMirror(string url)
    {
        if (Mirror == "https://github.com/") return url;
        return url.Replace("https://github.com/", Mirror, StringComparison.OrdinalIgnoreCase);
    }
}
