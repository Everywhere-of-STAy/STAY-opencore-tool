using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class KextDownloadPage : Page
{
    public KextDownloadViewModel ViewModel { get; private set; } = null!;

    public KextDownloadPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new KextDownloadViewModel((MainViewModel)e.Parameter);
        DataContext = ViewModel;
    }

    private void PickEfi_Click(object sender, RoutedEventArgs e) => ViewModel.PickEfiCommand.Execute(null);
    private void RefreshVersions_Click(object sender, RoutedEventArgs e) => ViewModel.RefreshVersionsCommand.Execute(null);
    private void DownloadSelected_Click(object sender, RoutedEventArgs e) => ViewModel.DownloadSelectedCommand.Execute(null);
    private void OpenKextsDir_Click(object sender, RoutedEventArgs e) => ViewModel.OpenKextsDirCommand.Execute(null);
}
