using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.Helpers;
using OCAT.WinUI.Models;
using OCAT.WinUI.Services;
using OCAT.WinUI.ViewModels;
using OCAT.WinUI.Views;
using WinRT.Interop;

namespace OCAT.WinUI;

/// <summary>
/// 主窗口：承载 NavigationView 与页面导航，处理文件对话框等平台交互。
/// </summary>
public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; } = new();

    private IntPtr _hwnd;

    public MainWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        FilePickerService.Initialize(_hwnd);

        // 原生 WinUI 3 标题栏 + 云母（Mica Alt）材质：STAY 家族背景的关键。
        // 底层装饰层（StayBackdropBrush）半透明后，云母才能透出桌面壁纸色调。
        // 老系统不支持 BaseAlt 时回落普通 Mica，再不支持则由纯色画刷兜底。
        try
        {
            SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop
            {
                Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.BaseAlt
            };
        }
        catch
        {
            try { SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop(); }
            catch { /* 纯色兜底 */ }
        }

        // 注入平台相关的对话框回调
        ViewModel.PickOpenFileAsync = PickOpenFileAsync;
        ViewModel.PickSaveFileAsync = PickSaveFileAsync;
        ViewModel.ShowInfoDialog = (title, message) => _ = ShowInfoAsync(title, message);

        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusMessage))
                StatusText.Text = ViewModel.StatusMessage;
            else if (e.PropertyName == nameof(MainViewModel.ValidationText)
                  || e.PropertyName == nameof(MainViewModel.ValidationGlyph)
                  || e.PropertyName == nameof(MainViewModel.ValidationColor))
                RefreshValidationBadge();
            else if (e.PropertyName == nameof(MainViewModel.CanUndo)
                  || e.PropertyName == nameof(MainViewModel.CanRedo))
                RefreshUndoRedoButtons();
        };

        // Ctrl+Z 撤销 / Ctrl+Y 重做（新功能）
        RootGrid.AddHandler(UIElement.KeyDownEvent,
            new KeyEventHandler(RootGrid_KeyDown), true);

        RootGrid.DataContext = ViewModel;
        NavList.SelectedIndex = 0;
        NavigateTo("Home");

        // OpenCore 版本：载入当前版本并刷新顶栏徽标（对齐原版 lblVer）
        OpenCoreVersionService.Load();
        RefreshVersionBadge();
        RefreshValidationBadge();
        ViewModel.RefreshValidation();
        OpenCoreVersionService.VersionChanged += () =>
        {
            RefreshVersionBadge();
            ViewModel.RefreshValidation();
        };

        // 提权重启（--auto-mount-esp）后直达 ESP 页，自动完成检测与挂载
        if (App.LaunchArgs.Any(a => string.Equals(a, "--auto-mount-esp", StringComparison.OrdinalIgnoreCase)))
        {
            var items = NavList.Items.OfType<ListViewItem>().ToList();
            var espIndex = items.FindIndex(i => string.Equals(i.Tag?.ToString(), "EspMount", StringComparison.Ordinal));
            if (espIndex >= 0) NavList.SelectedIndex = espIndex;
        }
    }

    private void RefreshVersionBadge()
    {
        if (VersionBadge is null) return;
        VersionBadge.Label = OpenCoreVersionService.DisplayText;
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListViewItem item)
            return;
        var tag = item.Tag?.ToString();
        if (!string.IsNullOrEmpty(tag))
            NavigateTo(tag);
    }

    private void NavigateTo(string tag)
    {
        switch (tag)
        {
            case "Home":
                ContentFrame.Navigate(typeof(HomePage), ViewModel);
                break;
            case "EspMount":
                ContentFrame.Navigate(typeof(EspMountPage));
                break;
            case "Validate":
                ContentFrame.Navigate(typeof(ValidatePage), ViewModel);
                break;
            case "Snapshot":
            {
                ContentFrame.Navigate(typeof(SnapshotPage), ViewModel);
                if (ContentFrame.Content is SnapshotPage page)
                    page.CompareRequested += (doc, label) =>
                        ContentFrame.Navigate(typeof(DiffPage), new DiffNavigationArgs(ViewModel, (doc, label)));
                break;
            }
            case "Diff":
                ContentFrame.Navigate(typeof(DiffPage), new DiffNavigationArgs(ViewModel, null));
                break;
            case "Database":
                ContentFrame.Navigate(typeof(DatabasePage), ViewModel);
                break;
            case "Preset":
                ContentFrame.Navigate(typeof(PresetPage), ViewModel);
                break;
            case "Sync":
                ContentFrame.Navigate(typeof(SyncPage));
                break;
            case "KextDownload":
                ContentFrame.Navigate(typeof(KextDownloadPage), ViewModel);
                break;
            case "Toolbox":
                ContentFrame.Navigate(typeof(ToolboxPage), ViewModel);
                break;
            case "About":
                ContentFrame.Navigate(typeof(AboutPage), ViewModel);
                break;
            case "Settings":
                ContentFrame.Navigate(typeof(SettingsPage), ViewModel);
                break;
            default:
                if (OpenCoreCatalog.Find(tag) is not null)
                    ContentFrame.Navigate(typeof(SectionPage), new SectionNavigationArgs(tag, ViewModel));
                break;
        }
    }

    // ---- 命令栏 ----
    private void Open_Click(object sender, RoutedEventArgs e) => ViewModel.OpenCommand.Execute(null);
    private void Save_Click(object sender, RoutedEventArgs e) => ViewModel.SaveCommand.Execute(null);
    private void SaveAs_Click(object sender, RoutedEventArgs e) => ViewModel.SaveAsCommand.Execute(null);
    private void Sample_Click(object sender, RoutedEventArgs e) => ViewModel.LoadSampleCommand.Execute(null);
    private void QuickMountEsp_Click(object sender, RoutedEventArgs e) => NavigateTo("EspMount");
    private void Undo_Click(object sender, RoutedEventArgs e) => ViewModel.UndoCommand.Execute(null);
    private void Redo_Click(object sender, RoutedEventArgs e) => ViewModel.RedoCommand.Execute(null);

    private void RefreshUndoRedoButtons()
    {
        if (UndoBtn is not null) UndoBtn.IsEnabled = ViewModel.CanUndo;
        if (RedoBtn is not null) RedoBtn.IsEnabled = ViewModel.CanRedo;
    }

    /// <summary>Ctrl+Z 撤销 / Ctrl+Y 或 Ctrl+Shift+Z 重做（焦点在文本框时不劫持）。</summary>
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Z && e.Key != Windows.System.VirtualKey.Y)
            return;
        // 文本框内的 Ctrl+Z 交给文本框自己处理
        if (FocusManager.GetFocusedElement(ContentFrame.XamlRoot) is TextBox)
            return;
        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
            Windows.System.VirtualKey.Control);
        bool isCtrl = ctrl.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!isCtrl) return;

        // Ctrl+Shift+Z 是通用重做键；若只认 Key==Z 会误触发撤销（与注释承诺相反）。
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(
            Windows.System.VirtualKey.Shift);
        bool isShift = shift.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (e.Key == Windows.System.VirtualKey.Z)
        {
            if (isShift && ViewModel.CanRedo)
            {
                ViewModel.RedoCommand.Execute(null);
                e.Handled = true;
            }
            else if (!isShift && ViewModel.CanUndo)
            {
                ViewModel.UndoCommand.Execute(null);
                e.Handled = true;
            }
        }
        else if (e.Key == Windows.System.VirtualKey.Y && ViewModel.CanRedo)
        {
            ViewModel.RedoCommand.Execute(null);
            e.Handled = true;
        }
    }

    // ---- OpenCore 版本徽标（对齐原版 lblVer + comboOCVersions）----
    private void VersionBadge_Click(object sender, RoutedEventArgs e)
    {
        // Flyout 在 Opening 时填充，这里无需额外处理
    }

    private void VersionFlyout_Opening(object? sender, object e)
    {
        VersionFlyout.Items.Clear();

        // 顶部：当前版本标题（不可点）
        var header = new MenuFlyoutItem { Text = $"当前：{OpenCoreVersionService.DisplayText}", IsEnabled = false };
        VersionFlyout.Items.Add(header);
        VersionFlyout.Items.Add(new MenuFlyoutSeparator());

        // 版本列表：Latest + 历史版本（仿原版动态生成）
        foreach (var ver in OpenCoreVersionService.BuildVersionList())
        {
            var item = new MenuFlyoutItem { Text = ver };
            var chosen = ver;
            item.Click += (_, _) => OnVersionSelected(chosen);
            VersionFlyout.Items.Add(item);
        }

        VersionFlyout.Items.Add(new MenuFlyoutSeparator());
        var sync = new MenuFlyoutItem { Text = "同步 / 导入全量包…" };
        sync.Click += (_, _) => NavigateTo("Sync");
        VersionFlyout.Items.Add(sync);
    }

    private void OnVersionSelected(string version)
    {
        OpenCoreVersionService.Save(version);
        RefreshVersionBadge();
        var template = OpenCoreVersionService.TemplatePath(version);
        if (template is not null)
            ViewModel.StatusMessage = $"已切换到 OpenCore {version}（配置模板：{Path.GetFileName(template)}）";
        else
            ViewModel.StatusMessage = $"已切换到 OpenCore {version}；尚未同步该版本全量包，可在「同步更新」页在线同步或导入本地包。";
    }

    // ---- OC 校验状态灯 ----
    private void ValidationBadge_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo("Validate");
    }

    private void RefreshValidationBadge()
    {
        if (ValidationBadge is null || ValidationIcon is null) return;
        ValidationBadge.Label = ViewModel.ValidationText;
        ValidationIcon.Glyph = ViewModel.ValidationGlyph;
        try
        {
            ValidationIcon.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(
                Microsoft.UI.ColorHelper.FromArgb(255,
                    Convert.ToByte(ViewModel.ValidationColor.Substring(1, 2), 16),
                    Convert.ToByte(ViewModel.ValidationColor.Substring(3, 2), 16),
                    Convert.ToByte(ViewModel.ValidationColor.Substring(5, 2), 16)));
        }
        catch { /* 颜色解析失败时保留默认 */ }
    }

    // ---- 文件对话框（WinRT Picker，需绑定窗口句柄）----
    private async Task<string?> PickOpenFileAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Desktop
        };
        picker.FileTypeFilter.Add(".plist");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    private async Task<string?> PickSaveFileAsync(string suggestedName)
    {
        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Desktop,
            SuggestedFileName = suggestedName
        };
        picker.FileTypeChoices.Add("plist 文件", new List<string> { ".plist" });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    private async Task ShowInfoAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "确定",
            XamlRoot = ContentFrame.XamlRoot
        };
        await dialog.ShowAsync();
    }

    /// <summary>
    /// 只同步原生标题栏的明暗模式，不覆盖任何 WinUI 控件配色。
    /// 修复"选了浅色主题、标题栏/系统区却仍是黑的"。
    /// </summary>
    internal void ApplyWindowBorderColor(AppThemeService.ThemeInfo theme)
    {
        try
        {
            int dark = theme.Dark ? 1 : 0;
            DwmSetWindowAttribute(_hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
        }
        catch { /* 老系统忽略 */ }
    }

    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>SectionPage 的导航参数。</summary>
public sealed record SectionNavigationArgs(string SectionKey, MainViewModel ViewModel);
