using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class EspMountPage : Page
{
    public EspMountViewModel ViewModel { get; } = new();

    public EspMountPage()
    {
        InitializeComponent();
        // 关键：本页 XAML 全部用传统 {Binding}，必须设置 DataContext，
        // 否则绑定会落到继承的 MainViewModel 上而全部静默失效（按钮无响应、列表空白）。
        DataContext = ViewModel;
        AdminWarning.Visibility = ViewModel.IsAdministrator
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        // 进入页面即一键完成：自动检测 → 优选 ESP → 自动分配盘符 → 挂载并打开 EFI 目录。
        // 用户无需手动扫描、选择分区或填写盘符。
        ViewModel.AutoMountCommand.Execute(null);
    }
}
