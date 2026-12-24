using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;

namespace OCAT.WinUI.Models;

/// <summary>
/// 表格中的一个可编辑单元格。对应原版 QTableWidget 的一个 item。
/// 保存对底层 PlistNode 的引用，编辑时直接写回 plist 节点树。
/// </summary>
public sealed class TableCell : ObservableObject
{
    private string _text = string.Empty;
    private bool _isBool;

    public string Column { get; }

    /// <summary>该单元格对应的 plist 子节点（数组元素字典里的一个键值项）。</summary>
    public PlistNode? Node { get; }

    /// <summary>单元格被编辑时触发（由页面注入，用于标记文档 dirty + 刷新校验灯）。</summary>
    public Action? Edited { get; set; }

    public bool IsBool
    {
        get => _isBool;
        set => SetProperty(ref _isBool, value);
    }

    public Visibility BoolVisibility => IsBool ? Visibility.Visible : Visibility.Collapsed;
    public Visibility TextVisibility => IsBool ? Visibility.Collapsed : Visibility.Visible;

    public string Text
    {
        get => _text;
        set
        {
            // 表格直接编辑 <integer>/<real> 单元格时，任意文本会写出非法 plist，
            // 导致 ocvalidate 报错、OpenCore 无法解析配置；非法输入直接拒绝（界面保持原值）。
            if (Node is not null)
            {
                if (Node.Kind == PlistValueKind.Integer &&
                    !long.TryParse(value, System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out _)) return;
                if (Node.Kind == PlistValueKind.Real &&
                    !double.TryParse(value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out _)) return;
            }
            if (!SetProperty(ref _text, value)) return;
            if (Node is not null) Node.Scalar = value;
            Edited?.Invoke();
        }
    }

    public bool BoolValue
    {
        get => Text.Equals("true", StringComparison.OrdinalIgnoreCase);
        set
        {
            Text = value ? "true" : "false";
            OnPropertyChanged();
        }
    }

    public TableCell(string column, PlistNode? node)
    {
        Column = column;
        Node = node;
        _isBool = node?.Kind == PlistValueKind.Boolean;
        _text = node?.Scalar ?? string.Empty;
    }

    /// <summary>外部改了 Node 后刷新显示。</summary>
    public void Refresh()
    {
        if (Node is null) return;
        _text = Node.Scalar;
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(BoolValue));
    }
}

/// <summary>
/// 原版式表格的一行：一个数组元素（Dictionary）。
/// </summary>
public sealed class TableRow : ObservableObject
{
    public int Index { get; set; }
    public PlistNode Node { get; }
    public ObservableCollection<TableCell> Cells { get; } = new();

    public TableRow(int index, PlistNode node)
    {
        Index = index;
        Node = node;
    }
}

/// <summary>
/// 子标签页的数据模型：要么是一个表格（Array），要么是一个键值表单（Dictionary）。
/// </summary>
public sealed class SubsectionModel : ObservableObject
{
    private string _header = string.Empty;

    public string Key { get; }
    public string Header { get => _header; set => SetProperty(ref _header, value); }
    public PlistValueKind Kind { get; }

    /// <summary>表格列（当 Kind == Array 时有效）。</summary>
    public ObservableCollection<string> Columns { get; } = new();

    /// <summary>表格行（当 Kind == Array 时有效）。</summary>
    public ObservableCollection<TableRow> Rows { get; } = new();

    /// <summary>键值项（当 Kind == Dictionary 时有效，对应 Quirks/Boot/Security 等）。</summary>
    public ObservableCollection<TableCell> Fields { get; } = new();

    /// <summary>对应的 plist 节点（供增删行、保存迁移使用）。</summary>
    public PlistNode? Node { get; set; }

    public bool IsTable => Kind == PlistValueKind.Array;
    public bool IsFields => Kind == PlistValueKind.Dictionary;
    public Visibility TableVisibility => IsTable ? Visibility.Visible : Visibility.Collapsed;
    public Visibility FieldsVisibility => IsFields ? Visibility.Visible : Visibility.Collapsed;

    public SubsectionModel(string key, PlistValueKind kind)
    {
        Key = key;
        Kind = kind;
        Header = key;
    }
}
