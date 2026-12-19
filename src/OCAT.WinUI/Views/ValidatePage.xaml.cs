using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class ValidatePage : Page
{
    public ValidateViewModel ViewModel { get; private set; } = null!;

    public ValidatePage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new ValidateViewModel((MainViewModel)e.Parameter);
        DataContext = ViewModel;
    }

    private void Validate_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ValidateCommand.Execute(null);
        ExportReportBtn.IsEnabled = ViewModel.HasRun;
    }
    private void ExportReport_Click(object sender, RoutedEventArgs e) => ViewModel.ExportReportCommand.Execute(null);
    private void OpenExternal_Click(object sender, RoutedEventArgs e) => ViewModel.OpenExternalCommand.Execute(null);
}
