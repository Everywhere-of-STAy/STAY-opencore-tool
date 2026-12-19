using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class ToolboxPage : Page
{
    public ToolboxViewModel ViewModel { get; private set; } = null!;

    public ToolboxPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new ToolboxViewModel((MainViewModel)e.Parameter);
        DataContext = ViewModel;
    }

    private void AsciiToHex_Click(object sender, RoutedEventArgs e) => ViewModel.AsciiToHexCommand.Execute(null);
    private void HexToAscii_Click(object sender, RoutedEventArgs e) => ViewModel.HexToAsciiCommand.Execute(null);
    private void RefreshFlags_Click(object sender, RoutedEventArgs e) => ViewModel.RefreshFlagsCommand.Execute(null);
    private void ApplyFlags_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyFlagsCommand.Execute(null);
    private void AddKey_Click(object sender, RoutedEventArgs e) => ViewModel.AddKeyCommand.Execute(null);
    private void GenIdentity_Click(object sender, RoutedEventArgs e) => ViewModel.GenIdentityCommand.Execute(null);
    private void GenPassword_Click(object sender, RoutedEventArgs e) => ViewModel.GenPasswordCommand.Execute(null);
    private void ApplyIdentity_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyIdentityCommand.Execute(null);
    private void Warranty_Click(object sender, RoutedEventArgs e) => ViewModel.WarrantyCommand.Execute(null);
    private void Search_Click(object sender, RoutedEventArgs e) => ViewModel.SearchCommand.Execute(null);
    private void FvPasswordBox_PasswordChanged(object sender, RoutedEventArgs e) => ViewModel.FvPassword = FvPasswordBox.Password;
}
