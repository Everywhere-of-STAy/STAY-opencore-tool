using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using OCAT.WinUI.Services;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class SyncPage : Page
{
    public SyncViewModel ViewModel { get; } = new();

    public SyncPage()
    {
        InitializeComponent();
        DataContext = ViewModel;
        // 导入本地全量包：用 WinRT FileOpenPicker 选 zip（必须绑定窗口句柄）
        ViewModel.PickPackageAsync = async () => await FilePickerService.PickFileAsync("选择 OpenCore 全量包 zip", ".zip");
        // 同步成功后由 OpenCoreVersionService.VersionChanged 统一刷新顶栏徽标，这里仅更新状态栏
        ViewModel.OnVersionSynced = () => { };
    }

    private void Check_Click(object sender, RoutedEventArgs e) => ViewModel.CheckCommand.Execute(null);
    private void SyncOnline_Click(object sender, RoutedEventArgs e) => ViewModel.SyncOnlineCommand.Execute(null);
    private void ImportLocal_Click(object sender, RoutedEventArgs e) => ViewModel.ImportLocalCommand.Execute(null);
    private void OpenReleases_Click(object sender, RoutedEventArgs e) => ViewModel.OpenReleasesCommand.Execute(null);
    private void Download_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is ReleaseItem item)
            ViewModel.OpenDownloadCommand.Execute(item);
    }
}
