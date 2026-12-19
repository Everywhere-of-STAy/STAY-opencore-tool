using System.Collections.ObjectModel;

namespace OCAT.WinUI.Models;

/// <summary>
/// plist 值类型。
/// </summary>
public enum PlistValueKind
{
    Dictionary,
    Array,
    String,
    Integer,
    Boolean,
    Real,
    Data,
    Date
}

/// <summary>
/// plist 中的单个节点（递归结构）。
/// 对应原 C++ 项目 Plist.hpp / plistparser 里的节点概念，
/// 但用可观察集合实现，直接服务于 WinUI 的数据绑定。
/// </summary>
public class PlistNode : ObservableObject
{
    private string _key = string.Empty;
    private string _scalar = string.Empty;
    private bool _isExpanded;

    /// <summary>在父字典中的键名；数组元素与根节点为空。</summary>
    public string Key
    {
        get => _key;
        set => SetProperty(ref _key, value);
    }

    /// <summary>节点值类型。</summary>
    public PlistValueKind Kind { get; set; }

    /// <summary>标量文本（字符串/整数/实数/数据/日期的值）。布尔值用 Scalar 的 "true"/"false" 表示。</summary>
    public string Scalar
    {
        get => _scalar;
        set
        {
            if (SetProperty(ref _scalar, value))
                OnPropertyChanged(nameof(DisplayValue));
        }
    }

    /// <summary>子节点：Dictionary 的键值项，或 Array 的元素。</summary>
    public ObservableCollection<PlistNode> Children { get; } = new();

    /// <summary>字典项的注释（plist 中 &lt;key&gt; 之前的 &lt;!-- --&gt;）。</summary>
    public string? Comment { get; set; }

    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>树上显示的简短值预览。</summary>
    public string DisplayValue => Kind switch
    {
        PlistValueKind.Dictionary => $"{{ {Children.Count} 项 }}",
        PlistValueKind.Array => $"[ {Children.Count} 项 ]",
        PlistValueKind.Boolean => Scalar.Equals("true", StringComparison.OrdinalIgnoreCase) ? "真" : "假",
        PlistValueKind.String when string.IsNullOrEmpty(Scalar) => "（空）",
        _ => Scalar
    };

    /// <summary>类型对应的图标字形（Segoe Fluent Icons）。</summary>
    public string KindGlyph => Kind switch
    {
        PlistValueKind.Dictionary => "\uE8FD", // 文件夹
        PlistValueKind.Array => "\uE8FD",
        PlistValueKind.Boolean => "\uE7B3",    // 复选
        PlistValueKind.Integer => "\uE9F5",
        PlistValueKind.Real => "\uE9F5",
        PlistValueKind.Date => "\uE787",       // 日历
        PlistValueKind.Data => "\uE8A5",       // 二进制
        _ => "\uE9A1"                           // 文本
    };

    /// <summary>是否叶子节点（无子节点）。</summary>
    public bool IsLeaf => Kind is not (PlistValueKind.Dictionary or PlistValueKind.Array);

    public PlistNode Clone()
    {
        var copy = new PlistNode
        {
            Key = Key,
            Kind = Kind,
            Scalar = Scalar,
            Comment = Comment,
            IsExpanded = IsExpanded
        };
        foreach (var child in Children)
            copy.Children.Add(child.Clone());
        return copy;
    }
}

/// <summary>
/// 打开的一份配置文档。
/// </summary>
public class PlistDocument : ObservableObject
{
    private string _filePath = string.Empty;
    private bool _isDirty;
    private string _name = "未命名配置";

    public PlistNode Root { get; set; } = new() { Kind = PlistValueKind.Dictionary };

    public string FilePath
    {
        get => _filePath;
        set => SetProperty(ref _filePath, value);
    }

    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    public bool IsDirty
    {
        get => _isDirty;
        set => SetProperty(ref _isDirty, value);
    }

    /// <summary>按顶层键取一个节（如 ACPI、Kernel）。</summary>
    public PlistNode? GetSection(string key) =>
        Root.Children.FirstOrDefault(n =>
            string.Equals(n.Key, key, StringComparison.OrdinalIgnoreCase));
}
