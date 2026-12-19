using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>一次搜索命中。</summary>
public sealed class SearchHit
{
    public PlistNode Node { get; init; } = null!;
    public string Path { get; init; } = string.Empty;
    public string MatchedField { get; init; } = string.Empty;
}

/// <summary>
/// 全局搜索服务（原版 Ctrl+F）：跨键名、值、注释搜索 plist 树。
/// </summary>
public static class SearchService
{
    public static List<SearchHit> Search(PlistDocument doc, string query)
    {
        var hits = new List<SearchHit>();
        if (doc?.Root is null || string.IsNullOrWhiteSpace(query)) return hits;
        var q = query.Trim();
        Walk(doc.Root, string.Empty, q, hits);
        return hits;
    }

    private static void Walk(PlistNode node, string parentPath, string q, List<SearchHit> hits)
    {
        var path = string.IsNullOrEmpty(parentPath) ? node.Key : parentPath + "." + node.Key;

        if (node.Key.Contains(q, StringComparison.OrdinalIgnoreCase))
            hits.Add(new SearchHit { Node = node, Path = path, MatchedField = "键名" });
        if (!string.IsNullOrEmpty(node.Scalar) && node.Scalar.Contains(q, StringComparison.OrdinalIgnoreCase))
            hits.Add(new SearchHit { Node = node, Path = path, MatchedField = "值" });
        if (!string.IsNullOrEmpty(node.Comment) && node.Comment.Contains(q, StringComparison.OrdinalIgnoreCase))
            hits.Add(new SearchHit { Node = node, Path = path, MatchedField = "注释" });

        foreach (var child in node.Children)
            Walk(child, path, q, hits);
    }
}
