using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using OCAT.WinUI.Helpers;
using OCAT.WinUI.ViewModels;

namespace OCAT.WinUI.Views;

public sealed partial class HomePage : Page
{
    private MainViewModel? _vm;

    public IReadOnlyList<SectionCard> Sections { get; } =
        OpenCoreCatalog.Sections.Select(SectionCard.From).ToList();

    public HomePage()
    {
        InitializeComponent();
        RefreshDocumentInfo();
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is MainViewModel vm)
        {
            _vm = vm;
            vm.PropertyChanged += Vm_PropertyChanged;
        }
        RefreshDocumentInfo();
    }

    protected override void OnNavigatedFrom(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (_vm is not null)
            _vm.PropertyChanged -= Vm_PropertyChanged;
        base.OnNavigatedFrom(e);
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.Document) or nameof(MainViewModel.StatusMessage))
            RefreshDocumentInfo();
    }

    private void RefreshDocumentInfo()
    {
        var doc = _vm?.Document;
        DocName.Text = doc?.Name ?? "尚未打开";
        DocPath.Text = doc?.FilePath ?? "—";
        DocStatus.Text = doc is null
            ? "—"
            : $"顶层 {doc.Root.Children.Count} 个键 · {(doc.IsDirty ? "有未保存更改" : "已保存")}";
    }

    private void Open_Click(object sender, RoutedEventArgs e) => _vm?.OpenCommand.Execute(null);

    private void Sample_Click(object sender, RoutedEventArgs e)
    {
        _vm?.LoadSampleCommand.Execute(null);
        RefreshDocumentInfo();
    }

    private void Card_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_vm is null)
            return;
        if (sender is FrameworkElement { Tag: string key } && OpenCoreCatalog.Find(key) is not null)
            Frame.Navigate(typeof(SectionPage), new SectionNavigationArgs(key, _vm));
    }
}
