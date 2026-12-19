using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCAT.WinUI.Helpers;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

/// <summary>
/// 原版式分区编辑页：子标签（Add/Delete/Patch/Quirks...）+ 表格/字段编辑。
/// 对应原版 mainwindow.ui 的 listSub + tabTotal 下各子表。
/// 保留侧栏导航，只把编辑区从通用 plist 树浏览器换成 OpenCore 专用表格编辑器。
/// </summary>
public sealed partial class SectionPage : Page
{
    private MainViewModel? _vm;
    private SectionInfo? _section;

    private readonly ObservableCollection<SubsectionModel> _subsections = new();
    private SubsectionModel? _current;

    public SectionPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not SectionNavigationArgs args)
            return;

        _vm = args.ViewModel;
        _vm.DocumentRestored += Vm_DocumentRestored;
        _section = OpenCoreCatalog.Find(args.SectionKey);
        if (_section is not null)
        {
            SectionTitle.Text = _section.Title;
            SectionDesc.Text = _section.Description;
            SectionGlyph.Glyph = _section.Glyph;
        }

        BindSection();
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (_vm is not null)
            _vm.DocumentRestored -= Vm_DocumentRestored;
        base.OnNavigatedFrom(e);
    }

    private void Vm_DocumentRestored()
    {
        // 撤销/重做替换了 Root 的子节点，旧缓存引用失效，重新绑定表格
        BindSection();
    }

    private void BindSection()
    {
        _subsections.Clear();
        _current = null;
        SubTabs.TabItems.Clear();

        var doc = _vm?.Document;
        var sectionNode = doc is not null && _section is not null
            ? doc.GetSection(_section.Key) : null;

        var hasSection = sectionNode is not null;
        EmptyHint.Visibility = hasSection ? Visibility.Collapsed : Visibility.Visible;
        EditorGrid.Visibility = hasSection ? Visibility.Visible : Visibility.Collapsed;
        if (!hasSection || sectionNode is null)
            return;

        foreach (var sub in TableEditorService.Build(sectionNode, () => _vm?.MarkDirty()))
            _subsections.Add(sub);

        // 用 OpenCoreCatalog 声明的顺序补齐原版里存在但当前 plist 没有的子标签（显示为空）
        if (_section is not null)
        {
            foreach (var key in _section.Subsections)
            {
                if (_subsections.Any(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var kind = GuessKind(key);
                var empty = new SubsectionModel(key, kind) { Header = key };
                _subsections.Add(empty);
            }
        }

        for (int i = 0; i < _subsections.Count; i++)
        {
            var tab = new TabViewItem { Header = _subsections[i].Key, IsClosable = false };
            SubTabs.TabItems.Add(tab);
        }

        if (SubTabs.TabItems.Count > 0)
            SubTabs.SelectedIndex = 0;
    }

    /// <summary>plist 里没有该子节时，按命名猜测类型（数组类 vs 字典类）。</summary>
    private static PlistValueKind GuessKind(string key) => key switch
    {
        "Add" or "Delete" or "Patch" or "Force" or "Block" or "Drivers" or
        "MmioWhitelist" or "Entries" or "Tools" or "BlessOverride" or "ReservedMemory"
            => PlistValueKind.Array,
        _ => PlistValueKind.Dictionary
    };

    private void SubTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var idx = SubTabs.SelectedIndex;
        if (idx < 0 || idx >= _subsections.Count)
        {
            _current = null;
            TableView.Visibility = Visibility.Collapsed;
            FieldsView.Visibility = Visibility.Collapsed;
            return;
        }

        _current = _subsections[idx];
        if (_current.IsTable)
        {
            TableView.Visibility = Visibility.Visible;
            FieldsView.Visibility = Visibility.Collapsed;
            ColumnHeaders.ItemsSource = _current.Columns.ToList();
            TableRows.ItemsSource = _current.Rows;
            TableStatus.Text = $"{_current.Rows.Count} 项 · {_current.Columns.Count} 列";
        }
        else
        {
            TableView.Visibility = Visibility.Collapsed;
            FieldsView.Visibility = Visibility.Visible;
            FieldList.ItemsSource = _current.Fields;
        }
    }

    // ---- 表格增删排序 ----
    private void AddRowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null || !_current.IsTable) return;
        var row = TableEditorService.AddRow(_current, () => _vm?.MarkDirty());
        if (row is not null)
        {
            TableRows.ItemsSource = null;
            TableRows.ItemsSource = _current.Rows;
            TableRows.SelectedItem = row;
            TableStatus.Text = $"{_current.Rows.Count} 项 · {_current.Columns.Count} 列";
            _vm?.MarkDirty();
        }
    }

    private void DelRowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null || !_current.IsTable) return;
        if (TableRows.SelectedItem is not TableRow row) return;
        TableEditorService.RemoveRow(_current, row);
        RefreshRows();
        _vm?.MarkDirty();
    }

    private void UpRowBtn_Click(object sender, RoutedEventArgs e) => MoveSelected(-1);
    private void DownRowBtn_Click(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (_current is null || !_current.IsTable) return;
        if (TableRows.SelectedItem is not TableRow row) return;
        TableEditorService.MoveRow(_current, row, delta);
        RefreshRows();
        TableRows.SelectedItem = row;
        _vm?.MarkDirty();
    }

    private void RefreshRows()
    {
        var rows = _current?.Rows;
        TableRows.ItemsSource = null;
        TableRows.ItemsSource = rows;
        if (_current is not null)
            TableStatus.Text = $"{_current.Rows.Count} 项 · {_current.Columns.Count} 列";
    }

    private void TableRows_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 行选中只用于确定增删/排序目标，不需额外处理
    }
}
