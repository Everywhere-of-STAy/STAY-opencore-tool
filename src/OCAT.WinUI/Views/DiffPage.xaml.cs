using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.Models;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class DiffPage : Page
{
    public DiffViewModel ViewModel { get; private set; } = null!;

    public DiffPage() => InitializeComponent();

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is DiffNavigationArgs args)
        {
            ViewModel = new DiffViewModel(args.Main);
            if (args.PresetB is not null)
                ViewModel.SetB(args.PresetB.Value.doc, args.PresetB.Value.label);
        }
        else
        {
            ViewModel = new DiffViewModel((MainViewModel)e.Parameter);
        }
        DataContext = ViewModel;
    }

    private void PickA_Click(object sender, RoutedEventArgs e) => ViewModel.PickACommand.Execute(null);
    private void PickB_Click(object sender, RoutedEventArgs e) => ViewModel.PickBCommand.Execute(null);
    private void Compare_Click(object sender, RoutedEventArgs e) => ViewModel.CompareCommand.Execute(null);
    private void Export_Click(object sender, RoutedEventArgs e) => ViewModel.ExportCommand.Execute(null);
}

/// <summary>Diff 页导航参数：可选预置一份对比 B（来自快照页）。</summary>
public sealed record DiffNavigationArgs(
    MainViewModel Main,
    (PlistDocument doc, string label)? PresetB);
