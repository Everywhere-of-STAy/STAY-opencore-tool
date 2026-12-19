using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.Services;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class SettingsPage : Page
{
    public PreferenceViewModel ViewModel { get; private set; } = null!;
    private bool _themeSyncing;

    public SettingsPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        ViewModel = new PreferenceViewModel();
        DataContext = ViewModel;

        // 应用启动时保存的主题
        ApplyTheme(ViewModel.ThemeKey);

        // 同步选中当前主题（避免触发 SelectionChanged）
        _themeSyncing = true;
        var current = AppThemeService.Themes.FirstOrDefault(t => t.Key == ViewModel.ThemeKey);
        if (current is not null) ThemeGrid.SelectedItem = current;
        _themeSyncing = false;
    }

    private void ApplyTheme(string key)
    {
        AppThemeService.Apply(key, App.MainWindowInstance?.Content as FrameworkElement);
        ViewModel.ThemeKey = key;
        ViewModel.ApplyThemeCommand.Execute(key);
    }

    private void ThemeGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_themeSyncing) return;
        if (ThemeGrid.SelectedItem is AppThemeService.ThemeInfo theme)
            ApplyTheme(theme.Key);
    }

    private void ResetRepos_Click(object sender, RoutedEventArgs e)
        => ViewModel.ResetReposCommand.Execute(null);

    private void PickOcvalidate_Click(object sender, RoutedEventArgs e)
        => ViewModel.PickOcvalidateCommand.Execute(null);

    private void Save_Click(object sender, RoutedEventArgs e)
        => ViewModel.SaveCommand.Execute(null);
}
