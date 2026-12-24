using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>差异类型。</summary>
public enum DiffKind { Added, Removed, Modified }

/// <summary>一条键级差异。</summary>
public sealed class DiffEntry
{
    public DiffKind Kind { get; init; }
    public string Path { get; init; } = string.Empty;
    public string OldValue { get; init; } = string.Empty;
    public string NewValue { get; init; } = string.Empty;

    public string KindText => Kind switch
    {
        DiffKind.Added => "新增",
        DiffKind.Removed => "删除",
        _ => "修改"
    };
    public string Glyph => Kind switch
    {
        DiffKind.Added => "\uE8A5",   // 添加
        DiffKind.Removed => "\uE738", // 删除
        _ => "\uE8AC"                 // 编辑
    };
    public string Detail => Kind == DiffKind.Modified
        ? $"{OldValue}  →  {NewValue}"
        : Kind == DiffKind.Added ? NewValue : OldValue;
}

/// <summary>对比结果统计。</summary>
public sealed class DiffResult
{
    public List<DiffEntry> Entries { get; } = new();
    public int Added => Entries.Count(e => e.Kind == DiffKind.Added);
    public int Removed => Entries.Count(e => e.Kind == DiffKind.Removed);
    public int Modified => Entries.Count(e => e.Kind == DiffKind.Modified);
    public bool HasDifferences => Entries.Count > 0;
}

/// <summary>
/// 配置对比服务（新功能）：递归对比两份 plist 的键级差异，忽略注释与展开状态。
/// 用于升级 OpenCore 时对比新旧 config，或对比当前配置与历史快照。
/// </summary>
public static class DiffService
{
    public static DiffResult Compare(PlistDocument? a, PlistDocument? b)
    {
        var result = new DiffResult();
        if (a is null || b is null) return result;
        Walk(a.Root, b.Root, string.Empty, result);
        return result;
    }

    private static void Walk(PlistNode oldNode, PlistNode newNode, string path, DiffResult result)
    {
        // 字典：按键对比
        if (oldNode.Kind == PlistValueKind.Dictionary && newNode.Kind == PlistValueKind.Dictionary)
        {
            // 畸形 plist 可能有重复键，ToDictionary 会抛异常让对比功能整个失效。
            var oldMap = ToSafeMap(oldNode.Children);
            var newMap = ToSafeMap(newNode.Children);

            foreach (var key in oldMap.Keys.Except(newMap.Keys, StringComparer.OrdinalIgnoreCase))
                Add(result, DiffKind.Removed, Join(path, key), Describe(oldMap[key]), "");

            foreach (var key in newMap.Keys.Except(oldMap.Keys, StringComparer.OrdinalIgnoreCase))
                Add(result, DiffKind.Added, Join(path, key), "", Describe(newMap[key]));

            foreach (var key in oldMap.Keys.Intersect(newMap.Keys, StringComparer.OrdinalIgnoreCase))
                Walk(oldMap[key], newMap[key], Join(path, key), result);
            return;
        }

        // 数组：按索引对比（OpenCore 的 Add/Patch 等顺序敏感）
        if (oldNode.Kind == PlistValueKind.Array && newNode.Kind == PlistValueKind.Array)
        {
            int max = Math.Max(oldNode.Children.Count, newNode.Children.Count);
            for (int i = 0; i < max; i++)
            {
                var p = $"{path}[{i}]";
                if (i >= oldNode.Children.Count)
                    Add(result, DiffKind.Added, p, "", Describe(newNode.Children[i]));
                else if (i >= newNode.Children.Count)
                    Add(result, DiffKind.Removed, p, Describe(oldNode.Children[i]), "");
                else
                    Walk(oldNode.Children[i], newNode.Children[i], p, result);
            }
            return;
        }

        // 叶子：比较类型与值
        if (oldNode.Kind != newNode.Kind || !string.Equals(oldNode.Scalar, newNode.Scalar, StringComparison.Ordinal))
            Add(result, DiffKind.Modified, path, Describe(oldNode), Describe(newNode));
    }

    private static Dictionary<string, PlistNode> ToSafeMap(IEnumerable<PlistNode> nodes)
    {
        var map = new Dictionary<string, PlistNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in nodes)
            if (!map.ContainsKey(n.Key)) map[n.Key] = n;
        return map;
    }

    private static void Add(DiffResult result, DiffKind kind, string path, string oldV, string newV)
    {
        result.Entries.Add(new DiffEntry
        {
            Kind = kind,
            Path = string.IsNullOrEmpty(path) ? "(根)" : path,
            OldValue = oldV,
            NewValue = newV
        });
    }

    private static string Describe(PlistNode node) => node.Kind switch
    {
        PlistValueKind.Dictionary => $"{{ {node.Children.Count} 项 }}",
        PlistValueKind.Array => $"[ {node.Children.Count} 项 ]",
        PlistValueKind.Boolean => node.Scalar.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false",
        _ => string.IsNullOrEmpty(node.Scalar) ? "(空)" : node.Scalar
    };

    private static string Join(string parent, string key) =>
        string.IsNullOrEmpty(parent) ? key : parent + "." + key;

    /// <summary>把对比结果导出为 Markdown。</summary>
    public static string ToMarkdown(DiffResult result, string nameA, string nameB)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("# OpenCore 配置对比报告");
        sb.AppendLine();
        sb.AppendLine($"- 基准 A：**{nameA}**");
        sb.AppendLine($"- 对比 B：**{nameB}**");
        sb.AppendLine($"- 生成时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine();
        sb.AppendLine($"差异汇总：新增 {result.Added} · 删除 {result.Removed} · 修改 {result.Modified}");
        sb.AppendLine();
        if (!result.HasDifferences)
        {
            sb.AppendLine("> 两份配置完全一致。");
            return sb.ToString();
        }
        sb.AppendLine("| 类型 | 路径 | 详情 |");
        sb.AppendLine("|---|---|---|");
        foreach (var e in result.Entries)
            sb.AppendLine($"| {e.KindText} | `{e.Path}` | {Escape(e.Detail)} |");
        return sb.ToString();
    }

    private static string Escape(string s) =>
        s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
