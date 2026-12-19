using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml.Linq;

namespace OCAT.WinUI.Services;

/// <summary>GitHub Release 信息。</summary>
public sealed class ReleaseInfo
{
    public string Tag { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string PublishedAt { get; init; } = string.Empty;
    public string HtmlUrl { get; init; } = string.Empty;
    public List<AssetInfo> Assets { get; init; } = new();
}

public sealed class AssetInfo
{
    public string Name { get; init; } = string.Empty;
    public string DownloadUrl { get; init; } = string.Empty;
    public long Size { get; init; }
}

/// <summary>
/// GitHub 版本服务（原 syncocdialog 的网络层）。
/// 默认走 Atom feed（releases.atom）网页抓取——不消耗 API 配额、无需 Token、不限访问次数，
/// 对应原版 rbtnWeb 方案；API 仅作为可选回退。下载链接由 NetAccelService 多节点加速。
/// </summary>
public static class GitHubService
{
    private const string ApiBase = "https://api.github.com";
    private static HttpClient _client = CreateClient();
    private static HttpClient Client => _client;
    private static string? _token;

    private static HttpClient CreateClient(System.Net.IWebProxy? proxy = null)
    {
        var handler = new HttpClientHandler();
        if (proxy is not null) { handler.Proxy = proxy; handler.UseProxy = true; }
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        c.DefaultRequestHeaders.Add("User-Agent", "STAY-opencore-tool");
        c.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (!string.IsNullOrWhiteSpace(_token))
            c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token.Trim());
        return c;
    }

    public static void SetToken(string? token)
    {
        _token = token;
        var auth = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
        Client.DefaultRequestHeaders.Authorization = auth;
        NetAccelService.SetToken(token); // 统一加速服务共享同一 Token
    }

    /// <summary>设置 HTTP 代理（国内访问 GitHub 的备用通道）。</summary>
    public static void SetProxy(bool enabled, string host, string port)
    {
        System.Net.IWebProxy? proxy = null;
        if (enabled && !string.IsNullOrWhiteSpace(host) && int.TryParse(port, out var p) && p > 0)
            proxy = new System.Net.WebProxy($"http://{host}:{p}");
        _client = CreateClient(proxy); // 显式挂代理，绕开全局 DefaultProxy 的"首次后锁定"限制
        NetAccelService.SetProxy(enabled, host, port);
    }

    /// <summary>把 GitHub 下载链接按用户选定镜像重写（加速入口）。</summary>
    public static string ApplyMirror(string url, string? mirror)
        => NetAccelService.ApplyMirror(url, mirror);

    /// <summary>
    /// 获取仓库最新 release。默认走 Atom feed（网页抓取，不限流、无需 Token），
    /// 对应原版 rbtnWeb 方案；失败时回退 API。
    /// </summary>
    public static async Task<(ReleaseInfo? release, string error)> GetLatestReleaseAsync(string owner, string repo)
    {
        // 主通道：releases.atom —— GitHub 官方订阅源，不受 API 60 次/小时限制
        var (web, webErr) = await GetLatestReleaseFromWebAsync(owner, repo);
        if (web is not null) return (web, string.Empty);

        // 回退：API（也可能被限流，但作为兜底）
        try
        {
            var json = await Client.GetStringAsync($"{ApiBase}/repos/{owner}/{repo}/releases/latest");
            return (ParseRelease(json), string.Empty);
        }
        catch (Exception ex)
        {
            return (null, $"网页抓取失败：{webErr}；API 回退失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 从 GitHub releases.atom 抓取最新 release（无 Token、无 API 限流）。
    /// Atom 里每个 &lt;entry&gt; 的 &lt;link&gt; 指向 releases/tag/VERSION，标题含资产名。
    /// 返回基础 ReleaseInfo（Tag/HtmlUrl/Name），资产列表为空——下载链接由
    /// OpenCoreVersionService.DownloadUrl 按版本直接构造，无需资产清单。
    /// </summary>
    public static async Task<(ReleaseInfo? release, string error)> GetLatestReleaseFromWebAsync(string owner, string repo)
    {
        try
        {
            var feedUrl = $"https://github.com/{owner}/{repo}/releases.atom";
            // 走统一加速引擎：raw/page 类走 gh-proxy 节点，国内可达
            var xml = await NetAccelService.GetStringAsync(feedUrl);
            if (string.IsNullOrWhiteSpace(xml)) return (null, "Atom feed 返回空内容");

            var doc = XDocument.Parse(xml);
            XNamespace ns = "http://www.w3.org/2005/Atom";
            var entry = doc.Root?.Elements(ns + "entry").FirstOrDefault();
            if (entry is null) return (null, "Atom feed 中没有 release 条目");

            var link = entry.Elements(ns + "link").FirstOrDefault();
            var href = link?.Attribute("href")?.Value ?? string.Empty;
            var tag = href.Contains("/releases/tag/", StringComparison.OrdinalIgnoreCase)
                ? href[(href.LastIndexOf('/') + 1)..]
                : string.Empty;
            if (string.IsNullOrEmpty(tag))
            {
                // 从 title 兜底：如 "OpenCore 1.0.2"
                var title = entry.Element(ns + "title")?.Value ?? string.Empty;
                var m = System.Text.RegularExpressions.Regex.Match(title, @"(\d+\.\d+\.\d+)");
                tag = m.Success ? m.Groups[1].Value : string.Empty;
            }
            if (string.IsNullOrEmpty(tag)) return (null, "未能从 Atom feed 解析版本号");

            return (new ReleaseInfo
            {
                Tag = tag,
                Name = entry.Element(ns + "title")?.Value ?? tag,
                HtmlUrl = href,
                PublishedAt = entry.Element(ns + "updated")?.Value ?? ""
            }, string.Empty);
        }
        catch (Exception ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// 从 release 的 expanded_assets 页面（网页抓取，不计 API 配额）解析 .zip 下载链接。
    /// 供 Kext 版本查询使用——彻底绕开 api.github.com 匿名 60 次/小时的限流。
    /// 返回的下载链接是相对路径，调用方需拼 GitHub host。
    /// </summary>
    public static async Task<(List<string> assetPaths, string error)> GetReleaseAssetsFromWebAsync(string owner, string repo, string tag)
    {
        try
        {
            var pageUrl = $"https://github.com/{owner}/{repo}/releases/expanded_assets/{tag}";
            // 走统一加速引擎（gh-proxy 节点），国内可达、无 API 限流
            var html = await NetAccelService.GetStringAsync(pageUrl);
            if (string.IsNullOrWhiteSpace(html)) return (new(), "asset 页面返回空内容");

            var paths = new List<string>();
            // expanded_assets 页面里的下载链接形如：/owner/repo/releases/download/TAG/file.zip
            var matches = System.Text.RegularExpressions.Regex.Matches(
                html, @"href=""(/[^\""]+/releases/download/[^\""]+\.zip)""",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            foreach (System.Text.RegularExpressions.Match m in matches)
            {
                var p = m.Groups[1].Value.Replace("&amp;", "&");
                if (!paths.Contains(p, StringComparer.OrdinalIgnoreCase)) paths.Add(p);
            }
            return (paths, paths.Count == 0 ? "asset 页面未找到 .zip 链接" : string.Empty);
        }
        catch (Exception ex)
        {
            return (new(), ex.Message);
        }
    }

    /// <summary>获取所有 release（用于选择版本）。</summary>
    public static async Task<(List<ReleaseInfo> releases, string error)> GetReleasesAsync(string owner, string repo, int count = 10)
    {
        try
        {
            var json = await Client.GetStringAsync($"{ApiBase}/repos/{owner}/{repo}/releases?per_page={count}");
            using var doc = JsonDocument.Parse(json);
            var list = new List<ReleaseInfo>();
            foreach (var el in doc.RootElement.EnumerateArray())
                list.Add(ParseRelease(el.GetRawText()));
            return (list, string.Empty);
        }
        catch (Exception ex)
        {
            return (new List<ReleaseInfo>(), ex.Message);
        }
    }

    private static ReleaseInfo ParseRelease(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var assets = new List<AssetInfo>();
        if (root.TryGetProperty("assets", out var arr))
        {
            foreach (var a in arr.EnumerateArray())
            {
                assets.Add(new AssetInfo
                {
                    Name = a.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    DownloadUrl = a.TryGetProperty("browser_download_url", out var d) ? d.GetString() ?? "" : "",
                    Size = a.TryGetProperty("size", out var s) ? s.GetInt64() : 0
                });
            }
        }
        return new ReleaseInfo
        {
            Tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "",
            Name = root.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "",
            PublishedAt = root.TryGetProperty("published_at", out var p) ? p.GetString() ?? "" : "",
            HtmlUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "",
            Assets = assets
        };
    }

    /// <summary>用系统浏览器打开下载/发布页（不直接下载二进制，避免许可与体积问题）。</summary>
    public static bool OpenUrl(string url)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true };
            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch { return false; }
    }
}
