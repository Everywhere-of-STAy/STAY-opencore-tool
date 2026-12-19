using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class PresetPage : Page
{
    public PresetViewModel ViewModel { get; private set; } = null!;

    public PresetPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new PresetViewModel((MainViewModel)e.Parameter);
        DataContext = ViewModel;
    }

    private void Apply_Click(object sender, RoutedEventArgs e) => ViewModel.ApplyCommand.Execute(null);
}
