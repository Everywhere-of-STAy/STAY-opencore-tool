using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class SnapshotPage : Page
{
    public SnapshotViewModel ViewModel { get; private set; } = null!;

    public SnapshotPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new SnapshotViewModel((MainViewModel)e.Parameter);
        // 注入"载入快照去对比"的回调：MainWindow 会设置它
        ViewModel.CompareWithSnapshot = (doc, label) => CompareRequested?.Invoke(doc, label);
        DataContext = ViewModel;
    }

    /// <summary>请求带着快照文档跳转到对比页，由 MainWindow 订阅。</summary>
    public event Action<PlistDocument, string>? CompareRequested;

    private void Snapshots_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // 兜底：SelectedItem 的 TwoWay 绑定通常会回写 SelectedSnapshot，但个别时序下
        // 事件先于绑定触发，这里直接从事件参数取选中项确保 ViewModel 状态同步。
        if (sender is ListView list && list.SelectedItem is SnapshotInfo selected)
            ViewModel.SelectedSnapshot = selected;
        else if (e.RemovedItems.Count > 0 && e.AddedItems.Count == 0)
            ViewModel.SelectedSnapshot = null;

        var has = ViewModel?.SelectedSnapshot is not null;
        CompareBtn.IsEnabled = has;
        RestoreBtn.IsEnabled = has;
        DeleteBtn.IsEnabled = has;
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => ViewModel.RefreshCommand.Execute(null);
    private void LoadForCompare_Click(object sender, RoutedEventArgs e) => ViewModel.LoadForCompareCommand.Execute(null);
    private void Restore_Click(object sender, RoutedEventArgs e) => ViewModel.RestoreCommand.Execute(null);
    private void Delete_Click(object sender, RoutedEventArgs e) => ViewModel.DeleteCommand.Execute(null);
    private void OpenFolder_Click(object sender, RoutedEventArgs e) => ViewModel.OpenFolderCommand.Execute(null);
}
