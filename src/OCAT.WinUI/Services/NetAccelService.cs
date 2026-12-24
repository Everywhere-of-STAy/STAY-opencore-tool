using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace OCAT.WinUI.Services;

/// <summary>
/// 统一网络加速服务——移植自 STAY 家族的 STAY_net/net_accel.py 核心策略：
///  · gh-proxy.com 主代理（国内 raw 文件秒回）
///  · 按 URL 形态分组节点：raw / release 附件 / GitHub 页面，互不混用
///  · raw 小文件走 jsDelivr CDN 保底
///  · 进程内记住实测最快节点，后续请求优先复用
///  · 坏节点动态过滤 + 多候选自动回退
/// 所有 GitHub 请求统一走这里，Kext / 同步 / 数据库共享同一套加速与快节点记忆。
/// </summary>
public static class NetAccelService
{
    // 主代理：实测 raw 文件远快于直连
    private const string Primary = "https://gh-proxy.com/";

    // 按用途分组：同一镜像对不同 URL 形态支持不同，避免把 raw 专用节点用在 Release 上
    private static readonly string[] PrimaryMirrors =
    {
        "https://gh-proxy.com",
        "https://v4.gh-proxy.org",
    };
    private static readonly string[] DownloadMirrors =
    {
        "https://gh-proxy.com", "https://v4.gh-proxy.org",
        "https://ghproxy.net", "https://github.moeyy.xyz",
    };
    private static readonly string[] RawMirrors =
    {
        "https://gh-proxy.com", "https://v4.gh-proxy.org",
        "https://ghproxy.net", "https://github.moeyy.xyz", "https://fastgit.cc",
    };

    private static HttpClient _client = CreateClient();
    private static HttpClient Client => _client; // 通过属性读取，SetProxy 重建时线程安全
    private static string? _token;                       // 记住 token，重建 client 时恢复
    private static string? _fastPrefix;                 // 进程内最快节点
    private static readonly HashSet<string> _badNodes = new(StringComparer.OrdinalIgnoreCase);
    // 修复：Kext 版本查询 8 路并行下，BuildCandidates/MarkFast/MarkBad 会被多线程同时调用，
    // 普通 HashSet 并发读写会抛 "Collection was modified" 或让快节点状态错乱。
    // 这些操作都是纯内存、无 IO，串行化代价极小，加把锁彻底消除竞态。
    private static readonly object _stateLock = new();

    // 用户可在设置里选的镜像（同步页 Mirrors 与之保持一致）
    public static readonly string[] UserMirrors =
    {
        "https://gh-proxy.com/https://github.com/",
        "https://v4.gh-proxy.org/https://github.com/",
        "https://ghproxy.net/https://github.com/",
        "https://github.moeyy.xyz/https://github.com/",
        "https://github.com/",
    };

    private static HttpClient CreateClient(System.Net.IWebProxy? proxy = null)
    {
        // 显式给 handler 挂代理：HttpClient.DefaultProxy 在首次请求后被 .NET 锁定，
        // 第二次设置会抛异常并被吞掉——这正是"设置页改代理不生效"的根因。
        // 改用可重建的 handler，代理直接固化在 handler 上。
        var handler = new HttpClientHandler();
        if (proxy is not null) { handler.Proxy = proxy; handler.UseProxy = true; }
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.Add("User-Agent", "STAY-opencore-tool");
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrWhiteSpace(_token))
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token.Trim());
        return c;
    }

    public static void SetToken(string? token)
    {
        _token = token;
        Client.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public static void SetProxy(bool enabled, string host, string port)
    {
        System.Net.IWebProxy? proxy = null;
        if (enabled && !string.IsNullOrWhiteSpace(host) && int.TryParse(port, out var p) && p > 0)
            proxy = new System.Net.WebProxy($"http://{host}:{p}");
        // 不 Dispose 旧 client：重建瞬间可能仍有请求在用旧实例，Dispose 会中断下载。
        // 改代理是低频操作，旧实例交给 GC 回收即可。
        _client = CreateClient(proxy);
    }

    private static bool IsGitHub(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
         u.Host.Equals("api.github.com", StringComparison.OrdinalIgnoreCase) ||
         u.Host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
         u.Host.EndsWith("githubassets.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>按 URL 形态生成候选地址（快节点优先、坏节点过滤、CDN 保底）。</summary>
    public static List<string> BuildCandidates(string url)
    {
        var result = new List<string>();
        // KextService.ApplyMirror 等会把原始 GitHub URL 包成 "https://<mirror>/https://github.com/..."。
        // 若直接把这个包裹地址当普通 URL，host 是镜像而非 github.com，IsGitHub 判假、
        // 多节点回退与快节点记忆全部失效，镜像一挂就下载失败。
        // 还原出原始 GitHub URL 走正常候选生成，同时把用户显式选的包裹地址置于首位。
        var wrapped = System.Text.RegularExpressions.Regex.Match(
            url, @"^https?://[^/]+/(https?://(?:github\.com|raw\.githubusercontent\.com|api\.github\.com)/.+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        string wrappedUrl = url;
        if (wrapped.Success) url = wrapped.Groups[1].Value;

        if (!IsGitHub(url)) { result.Add(wrappedUrl); return result; }

        string[] nodes;
        bool raw = url.StartsWith("https://raw.githubusercontent.com/", StringComparison.OrdinalIgnoreCase);
        bool release = url.Contains("/releases/download/", StringComparison.OrdinalIgnoreCase) ||
                       url.Contains("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        if (raw) nodes = RawMirrors;
        else if (release) nodes = DownloadMirrors;
        else nodes = PrimaryMirrors;

        // 快节点/坏节点是进程内共享状态，必须在锁内取快照，避免并行查询时集合被并发修改
        string? fast;
        HashSet<string> bad;
        lock (_stateLock)
        {
            fast = _fastPrefix;
            bad = new HashSet<string>(_badNodes, StringComparer.OrdinalIgnoreCase);
        }

        // 快节点提到最前
        if (!string.IsNullOrEmpty(fast) && nodes.Contains(fast))
        {
            result.Add(Rewrite(url, fast));
        }

        // raw 小文件：jsDelivr CDN 放最前，最稳
        if (raw && TryJsDelivr(url, out var jsd)) result.Add(jsd!);

        foreach (var n in nodes)
        {
            if (string.Equals(n, fast, StringComparison.OrdinalIgnoreCase)) continue;
            if (bad.Contains(n)) continue;
            result.Add(Rewrite(url, n));
        }
        result.Add(url); // 直连保底
        if (wrapped.Success) result.Insert(0, wrappedUrl); // 用户显式选定的镜像优先，失败仍可回退
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Rewrite(string url, string prefix)
    {
        if (url.StartsWith("https://raw.githubusercontent.com/", StringComparison.OrdinalIgnoreCase))
            return prefix.TrimEnd('/') + "/" + url["https://".Length..];
        return prefix.TrimEnd('/') + "/" + url.TrimStart('/');
    }

    private static bool TryJsDelivr(string url, out string? result)
    {
        result = null;
        // raw.githubusercontent.com/{owner}/{repo}/{ref}/{path}
        const string p = "https://raw.githubusercontent.com/";
        if (!url.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
        var parts = url[p.Length..].Split('/', 4);
        if (parts.Length < 4) return false;
        result = $"https://cdn.jsdelivr.net/gh/{parts[0]}/{parts[1]}@{parts[2]}/{parts[3]}";
        return true;
    }

    /// <summary>带加速的文本请求（API / plist / JSON），逐个候选尝试。</summary>
    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default)
    {
        Exception? last = null;
        foreach (var candidate in BuildCandidates(url))
        {
            try
            {
                var text = await Client.GetStringAsync(candidate, ct).ConfigureAwait(false);
                MarkFast(candidate, url);
                return text;
            }
            catch (Exception ex)
            {
                // 显式取消不能当成坏节点，也不能继续轮换下一个候选地址，
                // 否则既取消不生效，又会误拉黑本来健康的加速节点。
                if (ct.IsCancellationRequested) throw;
                last = ex;
                MarkBad(candidate, url);
            }
        }
        throw last ?? new IOException($"无法访问：{url}");
    }

    /// <summary>带加速的文件下载，支持断点续传（Range）+ 多候选回退。</summary>
    public static async Task DownloadFileAsync(
        string url, string dest, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(dest));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        Exception? last = null;
        foreach (var candidate in BuildCandidates(url))
        {
            try
            {
                long existing = File.Exists(dest) ? new FileInfo(dest).Length : 0;
                using var req = new HttpRequestMessage(HttpMethod.Get, candidate);
                if (existing > 0) req.Headers.Range = new RangeHeaderValue(existing, null);
                using var resp = await Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

                // 206=续传有效；200=需从头写；416=Range 越界
                if (resp.StatusCode == System.Net.HttpStatusCode.OK) existing = 0;
                if (resp.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    // 416 只说明本地长度 >= 远端长度，并不代表文件完整：
                    // 若本地残留了更大的旧版本/异常文件，直接认定完成会把错误文件交给解压器。
                    // 从 Content-Range "bytes */12345" 解析远端真实长度，只有恰好相等才算完成。
                    var cr = resp.Content.Headers.ContentRange;
                    if (cr is not null && cr.Length is long remoteLen && existing == remoteLen)
                    {
                        MarkFast(candidate, url);
                        progress?.Report(100);
                        return;
                    }
                    // 长度不符或无法确定：删掉本地残件，让后续候选从头重下
                    try { if (File.Exists(dest)) File.Delete(dest); } catch { }
                    existing = 0;
                    last = new IOException($"本地文件长度与远端不符，已清除残件重新下载：{candidate}");
                    continue;
                }
                if (!resp.IsSuccessStatusCode)
                {
                    last = new IOException($"HTTP {(int)resp.StatusCode}：{candidate}");
                    MarkBad(candidate, url);
                    continue;
                }

                long total = resp.Content.Headers.ContentLength is long len ? existing + len : 0;
                await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var dst = new FileStream(dest, existing > 0 ? FileMode.Append : FileMode.Create,
                    FileAccess.Write, FileShare.None, 81920, true);
                var buf = new byte[81920];
                long read = existing;
                int n;
                while ((n = await src.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    read += n;
                    if (total > 0) progress?.Report(Math.Clamp(read * 100.0 / total, 0, 100));
                }
                MarkFast(candidate, url);
                return;
            }
            catch (Exception ex)
            {
                // 取消时立即抛出，不标记坏节点、不继续轮换候选地址
                if (ct.IsCancellationRequested) throw;
                last = ex;
                MarkBad(candidate, url);
            }
        }
        throw last ?? new IOException($"下载失败：{url}");
    }

    private static void MarkFast(string candidate, string original)
    {
        lock (_stateLock)
        {
            foreach (var n in PrimaryMirrors.Concat(DownloadMirrors).Concat(RawMirrors))
            {
                if (candidate.StartsWith(n, StringComparison.OrdinalIgnoreCase))
                {
                    _fastPrefix = n;
                    _badNodes.Remove(n);
                    return;
                }
            }
        }
    }

    private static void MarkBad(string candidate, string original)
    {
        if (string.Equals(candidate, original, StringComparison.OrdinalIgnoreCase)) return;
        lock (_stateLock)
        {
            foreach (var n in PrimaryMirrors.Concat(DownloadMirrors).Concat(RawMirrors))
            {
                if (candidate.StartsWith(n, StringComparison.OrdinalIgnoreCase))
                {
                    _badNodes.Add(n);
                    if (string.Equals(_fastPrefix, n, StringComparison.OrdinalIgnoreCase)) _fastPrefix = null;
                    return;
                }
            }
        }
    }

    /// <summary>兼容旧接口：把 github.com 换成用户选定镜像。</summary>
    public static string ApplyMirror(string url, string? mirror)
    {
        if (string.IsNullOrEmpty(mirror) || mirror == "https://github.com/") return url;
        return url.Replace("https://github.com/", mirror, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>判断 URL 是否为 GitHub 地址。</summary>
    public static bool IsGitHubUrl(string url) => IsGitHub(url);
}
