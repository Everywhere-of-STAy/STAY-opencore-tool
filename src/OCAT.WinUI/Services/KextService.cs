using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;

namespace OCAT.WinUI.Services;

/// <summary>
/// Kext 仓库条目。下载地址来自 GitHub 官方 releases API（2026-12 实测有效）。
/// </summary>
public sealed class KextRepo
{
    public string Name { get; init; } = string.Empty;
    public string Owner { get; init; } = "acidanthera";
    public string Repo { get; init; } = string.Empty;
    public string Category { get; init; } = "通用";
    public string Description { get; init; } = string.Empty;
    public bool NeedsLilu { get; init; }
    /// <summary>基础必备驱动（Lilu / VirtualSMC），UI 默认预勾。</summary>
    public bool Required { get; init; }
    public string? FixedDownloadUrl { get; init; } // 第三方固定链接

    /// <summary>自动推断 .kext 的 BundlePath（LiveBuddy 等少数例外需手动）。</summary>
    public string BundlePath => Name + ".kext";
}

/// <summary>
/// Kext 在线下载 + 注入 EFI 服务（全新功能）。
/// 流程：GitHub API 获取最新 release → 下载 RELEASE zip → 解压提取 .kext →
///       复制到 EFI/OC/Kexts → 更新 config.plist 的 Kernel.Add。
/// </summary>
public static class KextService
{
    // 网络请求统一走 NetAccelService（家族加速引擎）：快节点记忆 / 回退 / 断点续传。

    /// <summary>
    /// 从家族项目 STAY-hackintosh 共享的 kext_catalog.json 加载目录（96 个 kext）。
    /// 若资源文件不存在，回退到内置精选列表。
    /// </summary>
    public static List<KextRepo> GetKnownKexts()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "Assets", "kext_catalog.json");
        try
        {
            if (File.Exists(catalogPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(catalogPath));
                var list = new List<KextRepo>();
                foreach (var el in doc.RootElement.EnumerateArray())
                {
                    var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    if (string.IsNullOrEmpty(name)) continue;
                    var owner = el.TryGetProperty("owner", out var o) ? o.GetString() ?? "" : "acidanthera";
                    var repo = el.TryGetProperty("repo", out var r) ? r.GetString() ?? "" : name;
                    var dl = el.TryGetProperty("downloadUrl", out var du) ? du.GetString() ?? "" : "";
                    var desc = el.TryGetProperty("description", out var de) ? de.GetString() ?? "" : "";
                    var cat = el.TryGetProperty("category", out var c) ? c.GetString() ?? "" : "通用";
                    var req = el.TryGetProperty("requires", out var rq) && rq.ValueKind == JsonValueKind.Array
                        ? rq.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToArray()
                        : Array.Empty<string>();
                    list.Add(new KextRepo
                    {
                        Name = name,
                        Owner = string.IsNullOrEmpty(owner) ? "acidanthera" : owner,
                        Repo = string.IsNullOrEmpty(repo) ? name : repo,
                        Category = TranslateCategory(cat),
                        Description = desc,
                        NeedsLilu = req.Any(x => x.Equals("Lilu", StringComparison.OrdinalIgnoreCase)),
                        Required = el.TryGetProperty("required", out var rqd) &&
                                   (rqd.ValueKind == JsonValueKind.True ||
                                    (rqd.ValueKind == JsonValueKind.String &&
                                     string.Equals(rqd.GetString(), "required", StringComparison.OrdinalIgnoreCase))),
                        FixedDownloadUrl = string.IsNullOrEmpty(dl) ? null : dl
                    });
                }
                if (list.Count > 0) return list;
            }
        }
        catch { /* 资源损坏则回退 */ }
        return GetBuiltinKexts();
    }

    private static string TranslateCategory(string c) => c switch
    {
        "Required" => "基础", "Graphics" => "显卡", "Audio" => "音频", "Wi-Fi" => "无线网卡",
        "Bluetooth" => "蓝牙", "Ethernet" => "有线网卡", "Storage" => "存储", "Input" => "输入设备",
        "VirtualSMC Plugins" => "传感器", "TSC Synchronization" => "处理器", "Brand Specific" => "品牌专用",
        "Card Reader" => "读卡器", "USB" => "USB", "Extras" => "扩展", _ => "通用"
    };

    /// <summary>内置精选 Kext（资源文件缺失时的回退）。真实地址来自 GitHub releases API。</summary>
    public static List<KextRepo> GetBuiltinKexts() => new()
    {
        new KextRepo { Name = "Lilu", Repo = "Lilu", Category = "基础", Description = "补丁引擎，绝大多数 Kext 的前置依赖（必装）" },
        new KextRepo { Name = "WhateverGreen", Repo = "WhateverGreen", Category = "显卡", Description = "显卡补丁（亮度/休眠/驱动），依赖 Lilu", NeedsLilu = true },
        new KextRepo { Name = "AppleALC", Repo = "AppleALC", Category = "音频", Description = "声卡驱动，依赖 Lilu", NeedsLilu = true },
        new KextRepo { Name = "VirtualSMC", Repo = "VirtualSMC", Category = "传感器", Description = "SMC 传感器模拟，依赖 Lilu", NeedsLilu = true },
        new KextRepo { Name = "NVMeFix", Repo = "NVMeFix", Category = "存储", Description = "NVMe SSD 电源管理与性能优化，依赖 Lilu", NeedsLilu = true },
        new KextRepo { Name = "RestrictEvents", Repo = "RestrictEvents", Category = "系统", Description = "规避 OTA 更新限制、CPU 名称显示，依赖 Lilu", NeedsLilu = true },
        new KextRepo { Name = "HibernationFixup", Repo = "HibernationFixup", Category = "电源", Description = "休眠修复，依赖 Lilu", NeedsLilu = true },
        new KextRepo { Name = "CpuTscSync", Repo = "CpuTscSync", Category = "处理器", Description = "Intel CPU TSC 同步，依赖 Lilu", NeedsLilu = true },
        new KextRepo
        {
            Name = "AirportItlwm", Owner = "OpenIntelWireless", Repo = "itlwm", Category = "网卡",
            Description = "Intel 无线网卡驱动（AirportItlwm），固定版 Sonoma 14.4",
            FixedDownloadUrl = "https://github.com/OpenIntelWireless/itlwm/releases/download/v2.3.0/AirportItlwm_v2.3.0_stable_Sonoma14.4.kext.zip"
        },
        new KextRepo
        {
            Name = "itlwm", Owner = "OpenIntelWireless", Repo = "itlwm", Category = "网卡",
            Description = "Intel 无线网卡驱动（itlwm 通用版）",
            FixedDownloadUrl = "https://github.com/OpenIntelWireless/itlwm/releases/download/v2.3.0/itlwm_v2.3.0_stable.kext.zip"
        },
        new KextRepo
        {
            Name = "ALC256", Owner = "ic005k", Repo = "ALC256", Category = "音频",
            Description = "ALC256 声卡补丁（原作者仓库）",
            FixedDownloadUrl = "https://github.com/ic005k/ALC256/releases/download/20210920/ALC256.kext.zip"
        },
    };

    /// <summary>获取 Kext 的最新 RELEASE 下载链接与版本。</summary>
    public static async Task<(string url, string version, string error)> GetLatestDownloadAsync(KextRepo k)
    {
        if (!string.IsNullOrEmpty(k.FixedDownloadUrl))
            return (ApplyMirror(k.FixedDownloadUrl), "内置固定版", string.Empty);
        // 主通道：Atom feed + expanded_assets 页面，全部网页抓取。
        // 修复：原实现直连 api.github.com，96 个 Kext 并行查询会瞬间撞匿名 60 次/小时限流，
        // 与"无 Token、不限访问"的承诺矛盾（token UI 已移除，无兜底）。改走网页抓取彻底绕开。
        try
        {
            var (release, tagErr) = await GitHubService.GetLatestReleaseFromWebAsync(k.Owner, k.Repo);
            if (release is not null && !string.IsNullOrEmpty(release.Tag))
            {
                var tag = release.Tag;
                var (assets, assetErr) = await GitHubService.GetReleaseAssetsFromWebAsync(k.Owner, k.Repo, tag);
                if (assets.Count > 0)
                {
                    // 优先 RELEASE（非 DEBUG），其次任意 zip；链接是相对路径，拼上 GitHub host
                    var pick = assets.FirstOrDefault(a => a.Contains("RELEASE", StringComparison.OrdinalIgnoreCase) &&
                                                          !a.Contains("DEBUG", StringComparison.OrdinalIgnoreCase))
                               ?? assets.FirstOrDefault(a => !a.Contains("DEBUG", StringComparison.OrdinalIgnoreCase))
                               ?? assets[0];
                    var full = "https://github.com" + pick;
                    return (ApplyMirror(full), tag, string.Empty);
                }
                // 拿到了 tag 但没解析到资产链接，继续走 API 回退
            }
        }
        catch { /* 网页通道失败，落到 API 回退 */ }

        // 回退通道：API（仅网页抓取失败时才走，不会每次都撞限流）
        try
        {
            var json = await NetAccelService.GetStringAsync($"https://api.github.com/repos/{k.Owner}/{k.Repo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            string? dl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                // 优先 RELEASE（非 DEBUG），其次任意 zip
                foreach (var a in assets.EnumerateArray())
                {
                    var name = a.GetProperty("name").GetString() ?? "";
                    if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && name.Contains("RELEASE", StringComparison.OrdinalIgnoreCase) && !name.Contains("DEBUG", StringComparison.OrdinalIgnoreCase))
                    { dl = a.GetProperty("browser_download_url").GetString(); break; }
                }
                if (dl is null)
                    foreach (var a in assets.EnumerateArray())
                    {
                        var name = a.GetProperty("name").GetString() ?? "";
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && !name.Contains("DEBUG", StringComparison.OrdinalIgnoreCase))
                        { dl = a.GetProperty("browser_download_url").GetString(); break; }
                    }
            }
            if (string.IsNullOrEmpty(dl)) return ("", tag, "该 release 未找到 .zip 资产");
            return (ApplyMirror(dl!), tag, string.Empty);
        }
        catch (Exception ex)
        {
            return ("", "", ex.Message);
        }
    }

    private static string? _mirror;
    public static void SetMirror(string? mirror) => _mirror = mirror;
    private static string ApplyMirror(string url)
        => NetAccelService.ApplyMirror(url, _mirror);

    /// <summary>下载并注入 Kext 到 EFI。返回 (成功, 状态消息, 是否改动了 config.plist)。</summary>
    public static async Task<(bool ok, string message, bool configChanged)> DownloadAndInjectAsync(
        KextRepo kext, string efiRoot, PlistDocument? doc, string mirror)
    {
        SetMirror(mirror);
        string? temp = null;
        try
        {
            var (url, version, err) = await GetLatestDownloadAsync(kext);
            if (string.IsNullOrEmpty(url)) return (false, $"获取下载地址失败：{err}", false);

            temp = Path.Combine(Path.GetTempPath(), "stay_kext_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            var zipPath = Path.Combine(temp, "kext.zip");

            // 下载：走家族统一加速引擎（多节点回退 + Range 断点续传）
            await NetAccelService.DownloadFileAsync(url, zipPath);

            // 解压
            var extractDir = Path.Combine(temp, "extracted");
            ZipFile.ExtractToDirectory(zipPath, extractDir, true);

            // 修复：原逻辑只取 FirstOrDefault()，像 VirtualSMC 这类含多个独立插件的包会漏注入。
            // 找出所有 .kext，再剔除嵌套在别的 .kext 内部的（Contents/PlugIns 里的插件随父级
            // 一起复制即可，单独注入 Kernel.Add 反而产生重复条目）。
            var allKexts = Directory.GetDirectories(extractDir, "*.kext", SearchOption.AllDirectories);
            if (allKexts.Length == 0) return (false, "压缩包中未找到 .kext 目录", false);
            var topLevel = allKexts
                .Where(d => !allKexts.Any(other =>
                    !string.Equals(other, d, StringComparison.OrdinalIgnoreCase) &&
                    d.StartsWith(other + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var kextsDir = Path.Combine(efiRoot, "OC", "Kexts");
            Directory.CreateDirectory(kextsDir);

            var copied = new List<string>();
            var injected = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kextDir in topLevel)
            {
                var bundlePath = Path.GetFileName(kextDir);
                if (string.IsNullOrEmpty(bundlePath) || !seen.Add(bundlePath)) continue;

                // 原子替换：先拷到暂存目录，再把旧版挪作备份，新版就位后才删备份。
                // 原实现先删旧 kext 再拷贝，一旦磁盘满/权限不足，用户 EFI 里的旧驱动一并丢失。
                var dest = Path.Combine(kextsDir, bundlePath);
                var tag = Guid.NewGuid().ToString("N");
                var staging = Path.Combine(kextsDir, "." + bundlePath + "." + tag + ".tmp");
                var backup = Path.Combine(kextsDir, "." + bundlePath + "." + tag + ".bak");
                bool movedBackup = false;
                try
                {
                    CopyDirectory(kextDir, staging);
                    if (Directory.Exists(dest))
                    {
                        Directory.Move(dest, backup);
                        movedBackup = true;
                    }
                    Directory.Move(staging, dest);
                    if (movedBackup) { Directory.Delete(backup, true); movedBackup = false; }
                }
                catch
                {
                    // 新版就位前失败：把旧版挪回去，EFI 不留空位
                    if (movedBackup && !Directory.Exists(dest))
                    {
                        try { Directory.Move(backup, dest); movedBackup = false; } catch { }
                    }
                    throw;
                }
                finally
                {
                    try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { }
                    try { if (movedBackup && Directory.Exists(backup)) Directory.Delete(backup, true); } catch { }
                }
                copied.Add(bundlePath);

                if (doc is not null && InjectIntoConfig(doc, bundlePath, kextDir) > 0)
                    injected.Add(bundlePath);
            }

            if (copied.Count == 0) return (false, "压缩包中未找到可注入的顶层 .kext", false);

            var msg = $"已下载并注入 {string.Join("、", copied)}（{version}）→ {kextsDir}";
            msg += doc is not null
                ? $"；已更新 Kernel.Add（{injected.Count} 处）"
                : "；未打开配置，跳过 Kernel.Add 更新";
            return (true, msg, injected.Count > 0);
        }
        catch (Exception ex)
        {
            return (false, $"下载/注入失败：{ex.Message}", false);
        }
        finally
        {
            // 顺带修复：原逻辑每次下载都在 Temp 留下一个 GUID 目录，从不清理。
            if (temp is not null)
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
                catch { /* 清理失败可忽略 */ }
            }
        }
    }

    /// <summary>
    /// 更新 config.plist 的 Kernel.Add：添加或启用该 Kext。
    /// 从 kext 内的 Info.plist 读取 CFBundleExecutable 填入 ExecutablePath。
    /// </summary>
    private static int InjectIntoConfig(PlistDocument doc, string bundlePath, string kextDir)
    {
        var kernel = OcValidateService.Find(doc.Root, "Kernel");
        if (kernel is null) return 0;
        var add = OcValidateService.Find(kernel, "Add");
        if (add is null) { add = new PlistNode { Key = "Add", Kind = PlistValueKind.Array }; kernel.Children.Add(add); }

        // 查找已有条目
        var entry = add.Children.FirstOrDefault(c => OcValidateService.Find(c, "BundlePath")?.Scalar == bundlePath);
        bool isNew = entry is null;
        if (entry is null)
        {
            entry = new PlistNode { Kind = PlistValueKind.Dictionary };
            add.Children.Add(entry);
        }

        // 读取 Info.plist 的 CFBundleExecutable
        string executable = "MacOS/" + Path.GetFileNameWithoutExtension(bundlePath);
        var infoPath = Path.Combine(kextDir, "Contents", "Info.plist");
        try
        {
            if (File.Exists(infoPath))
            {
                var infoDoc = PlistService.LoadFromFile(infoPath);
                var execNode = OcValidateService.Find(infoDoc.Root, "CFBundleExecutable");
                if (execNode is not null && !string.IsNullOrEmpty(execNode.Scalar))
                    executable = "MacOS/" + execNode.Scalar;
            }
        }
        catch { /* 用默认值 */ }

        SetDictValue(entry, "BundlePath", bundlePath, PlistValueKind.String);
        SetDictValue(entry, "Enabled", "true", PlistValueKind.Boolean);
        SetDictValue(entry, "ExecutablePath", executable, PlistValueKind.String);
        // 空串是非法值，ocvalidate 会报 MinKernel invalid；Sample.plist 默认用 Any。
        // 但只能给新建条目设默认值：已有条目可能带了 MinKernel/MaxKernel 版本限制
        // （如 AirportItlwm 固定 Sonoma 14.4），无条件覆写成 Any 会破坏这些限制。
        if (isNew) SetDictValue(entry, "MinKernel", "Any", PlistValueKind.String);
        SetDictValue(entry, "PlistPath", "Contents/Info.plist", PlistValueKind.String);
        doc.IsDirty = true;
        return 1;
    }

    private static void SetDictValue(PlistNode dict, string key, string value, PlistValueKind kind)
    {
        var node = OcValidateService.Find(dict, key);
        if (node is null) { node = new PlistNode { Key = key, Kind = kind }; dict.Children.Add(node); }
        node.Kind = kind;
        node.Scalar = value;
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src))
            CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
    }
}
