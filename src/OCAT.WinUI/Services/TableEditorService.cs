using System.Collections.ObjectModel;
using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>
/// 把 OpenCore 配置节转换成原版式表格编辑器的数据模型。
/// 列是数据驱动的：从 Array 元素的 Dictionary 键自动推导，列顺序遵循原版规则。
/// 对应原版 Method::init_Table / get_HorizontalHeaderList。
/// </summary>
public static class TableEditorService
{
    // 原版列排序规则：Path/Identifier/Name 置顶；MinKernel/MaxKernel 等置底。
    private static readonly string[] Front =
        { "Name", "Identifier", "Path", "BundlePath", "Comment" };
    private static readonly string[] Back =
        { "MinKernel", "MaxKernel", "TableSignature", "Arch", "All" };

    /// <summary>把某个 section 节点下的所有子节转换成子标签模型。</summary>
    public static ObservableCollection<SubsectionModel> Build(PlistNode? section, Action? onEdited = null)
    {
        var result = new ObservableCollection<SubsectionModel>();
        if (section is null) return result;

        foreach (var child in section.Children)
        {
            if (child.Kind == PlistValueKind.Array)
                result.Add(BuildTable(child, onEdited));
            else if (child.Kind == PlistValueKind.Dictionary)
                result.Add(BuildFields(child, onEdited));
        }
        return result;
    }

    private static SubsectionModel BuildTable(PlistNode arrayNode, Action? onEdited = null)
    {
        var model = new SubsectionModel(arrayNode.Key, PlistValueKind.Array)
        {
            Node = arrayNode,
            Header = arrayNode.Key
        };

        // 收集所有行出现过的列（并集），保持首次出现顺序
        var colSet = new List<string>();
        foreach (var rowNode in arrayNode.Children.Where(n => n.Kind == PlistValueKind.Dictionary))
            foreach (var cell in rowNode.Children)
                if (!colSet.Contains(cell.Key, StringComparer.OrdinalIgnoreCase))
                    colSet.Add(cell.Key);

        // 按原版规则排序
        var ordered = OrderColumns(colSet);
        foreach (var c in ordered) model.Columns.Add(c);

        int idx = 1;
        foreach (var rowNode in arrayNode.Children.Where(n => n.Kind == PlistValueKind.Dictionary))
        {
            var row = new TableRow(idx++, rowNode);
            // 用字典查找，忽略大小写；畸形配置里同一行可能有重复键，
            // ToDictionary 会直接抛 ArgumentException 让整页打不开，这里保留首个值。
            var dict = new Dictionary<string, PlistNode>(StringComparer.OrdinalIgnoreCase);
            foreach (var cell in rowNode.Children)
                if (!dict.ContainsKey(cell.Key)) dict[cell.Key] = cell;
            foreach (var col in ordered)
            {
                dict.TryGetValue(col, out var node);
                row.Cells.Add(new TableCell(col, node) { Edited = onEdited });
            }
            model.Rows.Add(row);
        }
        return model;
    }

    private static SubsectionModel BuildFields(PlistNode dictNode, Action? onEdited = null)
    {
        var model = new SubsectionModel(dictNode.Key, PlistValueKind.Dictionary)
        {
            Node = dictNode,
            Header = dictNode.Key
        };
        foreach (var child in dictNode.Children)
        {
            if (child.IsLeaf)
                model.Fields.Add(new TableCell(child.Key, child) { Edited = onEdited });
        }
        return model;
    }

    private static IEnumerable<string> OrderColumns(IEnumerable<string> cols)
    {
        var list = cols.ToList();
        var front = Front.Where(f => list.Contains(f, StringComparer.OrdinalIgnoreCase)).ToList();
        var back = Back.Where(b => list.Contains(b, StringComparer.OrdinalIgnoreCase)).ToList();
        var middle = list.Where(c =>
            !front.Contains(c, StringComparer.OrdinalIgnoreCase) &&
            !back.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        return front.Concat(middle).Concat(back);
    }

    /// <summary>在表格里新增一行（复制首行结构，全空值），返回新行。</summary>
    public static TableRow? AddRow(SubsectionModel model, Action? onEdited = null)
    {
        if (!model.IsTable || model.Node is null) return null;
        var template = model.Node.Children.FirstOrDefault(n => n.Kind == PlistValueKind.Dictionary);
        var newRecord = new PlistNode { Kind = PlistValueKind.Dictionary };
        if (template is not null)
        {
            foreach (var cell in template.Children)
            {
                var clone = new PlistNode
                {
                    Key = cell.Key,
                    Kind = cell.Kind,
                    // Integer / Real 节点写空串会序列化成 <integer></integer> 非法 plist，
                    // 新增行必须给数值类型填 "0"。
                    Scalar = cell.Kind switch
                    {
                        PlistValueKind.Boolean => "false",
                        PlistValueKind.Integer or PlistValueKind.Real => "0",
                        _ => string.Empty
                    }
                };
                newRecord.Children.Add(clone);
            }
        }
        else
        {
            // 没有模板行时，按列建空字符串字段
            foreach (var col in model.Columns)
                newRecord.Children.Add(new PlistNode { Key = col, Kind = PlistValueKind.String, Scalar = string.Empty });
        }
        model.Node.Children.Add(newRecord);
        var row = new TableRow(model.Rows.Count + 1, newRecord);
        foreach (var col in model.Columns)
        {
            var node = newRecord.Children.FirstOrDefault(n =>
                string.Equals(n.Key, col, StringComparison.OrdinalIgnoreCase));
            row.Cells.Add(new TableCell(col, node) { Edited = onEdited });
        }
        model.Rows.Add(row);
        return row;
    }

    /// <summary>删除一行（同时从 plist 节点树移除）。</summary>
    public static void RemoveRow(SubsectionModel model, TableRow row)
    {
        if (model.Node is null) return;
        model.Node.Children.Remove(row.Node);
        Reindex(model);
    }

    /// <summary>上移/下移一行。</summary>
    public static void MoveRow(SubsectionModel model, TableRow row, int delta)
    {
        var i = model.Rows.IndexOf(row);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= model.Rows.Count) return;
        model.Rows.Move(i, j);
        if (model.Node is not null)
        {
            var ni = model.Node.Children.IndexOf(row.Node);
            var nj = ni + delta;
            if (ni >= 0 && nj >= 0 && nj < model.Node.Children.Count)
                model.Node.Children.Move(ni, nj);
        }
        Reindex(model);
    }

    private static void Reindex(SubsectionModel model)
    {
        for (int i = 0; i < model.Rows.Count; i++) model.Rows[i].Index = i + 1;
    }
}
