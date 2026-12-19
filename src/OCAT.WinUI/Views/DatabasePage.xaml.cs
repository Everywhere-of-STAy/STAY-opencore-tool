using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class DatabasePage : Page
{
    public DatabaseViewModel ViewModel { get; private set; } = null!;

    public DatabasePage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new DatabaseViewModel((MainViewModel)e.Parameter);
        DataContext = ViewModel;
    }

    private void Load_Click(object sender, RoutedEventArgs e) => ViewModel.LoadCommand.Execute(null);
    private void GenerateEfi_Click(object sender, RoutedEventArgs e) => ViewModel.GenerateEfiCommand.Execute(null);
    private void Backup_Click(object sender, RoutedEventArgs e) => ViewModel.BackupEfiCommand.Execute(null);
    private void OpenDir_Click(object sender, RoutedEventArgs e) => ViewModel.OpenDirCommand.Execute(null);
}
