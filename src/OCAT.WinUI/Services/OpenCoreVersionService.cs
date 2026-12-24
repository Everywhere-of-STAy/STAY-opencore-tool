using System.IO.Compression;
using System.Text.Json;

namespace OCAT.WinUI.Services;

/// <summary>
/// OpenCore 版本管理（对齐原版 ocVer / comboOCVersions / 全量包同步工作流）。
///
/// 原版逻辑：
///  - 顶部 lblVer 显示 "OpenCore X.Y.Z"，版本号存在配置里（默认 0.8.8）
///  - 版本下拉 = "Latest Version" + 0.6.2 ~ 当前最高，动态生成
///  - 选版本 → 下载 OpenCore-X.Y.Z-RELEASE.zip 全量包 → 用包内 Sample.plist 作为该版本配置模板
///  - 支持导入本地全量包（用户自己下载的 zip）
///
/// 本服务：版本持久化 + 版本列表 + 全量包 URL 构造 + 全量包解析（提取 Sample.plist / 资源）。
/// </summary>
public static class OpenCoreVersionService
{
    /// <summary>当前选中的 OC 版本（如 "1.0.2"，或 "Latest Version"）。</summary>
    public static string Current { get; private set; } = "1.0.2";

    /// <summary>是否使用 DEBUG 版全量包（原版 actionDEBUG）。</summary>
    public static bool UseDebug { get; set; }

    /// <summary>版本或全量包变化后触发（顶栏徽标/校验灯订阅刷新）。</summary>
    public static event Action? VersionChanged;

    /// <summary>通知 UI 刷新版本相关显示。</summary>
    public static void RaiseChanged() => VersionChanged?.Invoke();

    /// <summary>启动时载入版本（从统一设置存储的 OcVersion 字段）。</summary>
    public static void Load()
    {
        try
        {
            var s = SettingsStore.GetString("OcVersion");
            if (!string.IsNullOrWhiteSpace(s)) Current = s!;
            UseDebug = SettingsStore.GetBool("OcDebug");
        }
        catch { /* 配置损坏时用默认值 */ }
    }

    /// <summary>持久化版本（只写本模块字段，保留其它设置）。</summary>
    public static void Save(string version)
    {
        Current = version;
        try
        {
            SettingsStore.Set(("OcVersion", version), ("OcDebug", UseDebug));
            RaiseChanged();
        }
        catch { /* 静默 */ }
    }

    /// <summary>
    /// 版本下拉列表：第一项 "Latest Version"，其后从当前最高版本往回生成到 0.6.2。
    /// 仿原版 syncocdialog：按 a.b.c 三位数字递减，最新的排前面。
    /// </summary>
    public static List<string> BuildVersionList(string? highest = null)
    {
        var max = Normalize(highest ?? Current);
        if (max is null) return new List<string> { "Latest Version", "1.0.2", "1.0.1", "1.0.0", "0.9.9" };

        var result = new List<string> { "Latest Version" };
        var (a, b, c) = max.Value;
        // 从最高版本往回生成，直到 0.6.2（原版起始版本）
        for (int i = 0; i < 200; i++)
        {
            var ver = $"{a}.{b}.{c}";
            result.Add(ver);
            if (a == 0 && b == 6 && c == 2) break;
            c--;
            if (c < 0) { c = 9; b--; }
            if (b < 0) { b = 9; a--; }
            if (a < 0) break;
        }
        return result;
    }

    private static (int a, int b, int c)? Normalize(string? ver)
    {
        if (string.IsNullOrWhiteSpace(ver)) return null;
        var parts = ver.Trim().Split('.');
        if (parts.Length != 3) return null;
        if (int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var b) && int.TryParse(parts[2], out var c))
            return (a, b, c);
        return null;
    }

    /// <summary>显示用的版本文本（顶栏徽标）。</summary>
    public static string DisplayText
    {
        get
        {
            var v = Current == "Latest Version" ? "Latest" : Current;
            return $"OpenCore {v}{(UseDebug ? " DEBUG" : "")}";
        }
    }

    /// <summary>全量包下载 URL（GitHub release asset）。</summary>
    public static string DownloadUrl(string version, bool debug)
    {
        var kind = debug ? "DEBUG" : "RELEASE";
        if (version == "Latest Version")
            return $"https://github.com/acidanthera/OpenCorePkg/releases/latest/download/OpenCore-{kind}.zip";
        return $"https://github.com/acidanthera/OpenCorePkg/releases/download/{version}/OpenCore-{version}-{kind}.zip";
    }

    /// <summary>发布页 URL（用于在线同步时先查最新 tag）。</summary>
    public static string ReleasePageUrl(string version) => version == "Latest Version"
        ? "https://github.com/acidanthera/OpenCorePkg/releases/latest"
        : $"https://github.com/acidanthera/OpenCorePkg/releases/tag/{version}";

    /// <summary>本地已同步的全量包/模板存放目录：%LOCALAPPDATA%\STAY-OC\Packages\{version}。</summary>
    public static string PackageDir(string version)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "STAY-OC", "Packages", SafeName(version));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string SafeName(string s) => string.Concat(s.Select(ch =>
        char.IsLetterOrDigit(ch) || ch == '.' || ch == '-' ? ch : '_'));

    /// <summary>该版本配置模板（Sample.plist）路径，若已同步则返回。</summary>
    public static string? TemplatePath(string version)
    {
        var p = Path.Combine(PackageDir(version), "Sample.plist");
        return File.Exists(p) ? p : null;
    }

    /// <summary>
    /// 从全量包 zip 解析：提取 Docs/Sample.plist（或包内 Sample.plist）作为该版本配置模板，
    /// 并把整个包解压到版本目录（供 EFI 资源/驱动使用）。
    /// 返回 (是否成功, 模板路径, 消息)。
    /// </summary>
    public static (bool ok, string template, string message) SyncFromPackage(string zipPath, string version)
    {
        try
        {
            if (!File.Exists(zipPath)) return (false, "", $"全量包不存在：{zipPath}");
            var dir = PackageDir(version);
            var zipFull = Path.GetFullPath(zipPath);
            var parent = Path.GetDirectoryName(dir) ?? Path.GetTempPath();
            var staging = Path.Combine(parent, "." + Path.GetFileName(dir) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                // 先解压到暂存目录并校验模板，全部通过后才替换旧目录。
                // 原实现先清空旧目录再解压，遇到损坏 zip 会连之前同步好的 Sample.plist 一起抹掉。
                ZipFile.ExtractToDirectory(zipPath, staging, true);

                // OpenCore 全量包里配置模板常见路径：Docs/Sample.plist 或 Sample.plist
                var sample = Directory.GetFiles(staging, "Sample.plist", SearchOption.AllDirectories).FirstOrDefault();
                if (sample is null)
                {
                    // 退而求其次：找任意名字含 sample 的 plist
                    sample = Directory.GetFiles(staging, "*.plist", SearchOption.AllDirectories)
                        .FirstOrDefault(f => Path.GetFileName(f).Contains("sample", StringComparison.OrdinalIgnoreCase));
                }
                if (sample is null)
                    return (false, "", "全量包已导入，但未找到 Sample.plist 配置模板（该版本包结构可能不同）。");

                var stagedTemplate = Path.Combine(staging, "Sample.plist");
                if (!string.Equals(sample, stagedTemplate, StringComparison.OrdinalIgnoreCase))
                    File.Copy(sample, stagedTemplate, true);

                // 清空旧包目录，但必须保留 zip 自身（在线同步时 zip 就下载在这个目录里）
                foreach (var f in Directory.GetFiles(dir))
                {
                    if (string.Equals(Path.GetFullPath(f), zipFull, StringComparison.OrdinalIgnoreCase)) continue;
                    File.Delete(f);
                }
                foreach (var d in Directory.GetDirectories(dir)) Directory.Delete(d, true);

                CopyInto(staging, dir, zipFull);
                var template = Path.Combine(dir, "Sample.plist");

                Save(version);
                RaiseChanged();
                return (true, template, $"已导入 OpenCore {version} 全量包，配置模板：{template}");
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); } catch { /* 清理失败可忽略 */ }
            }
        }
        catch (Exception ex)
        {
            return (false, "", $"导入全量包失败：{ex.Message}");
        }
    }

    private static void CopyInto(string src, string dst, string? preserveFile)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src))
        {
            var target = Path.Combine(dst, Path.GetFileName(f));
            if (preserveFile is not null &&
                string.Equals(Path.GetFullPath(target), preserveFile, StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(f, target, true);
        }
        foreach (var d in Directory.GetDirectories(src))
            CopyInto(d, Path.Combine(dst, Path.GetFileName(d)), preserveFile);
    }
}
