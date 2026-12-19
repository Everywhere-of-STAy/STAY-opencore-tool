using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using OCAT.WinUI.Views;
using WinRT.Interop;

namespace OCAT.WinUI;

/// <summary>
/// 应用入口：负责初始化 Windows App SDK 与创建主窗口。
/// 对应原 Qt 项目 src/main.cpp 中 QApplication 的角色。
/// </summary>
public partial class App : Application
{
    private Window? _mainWindow;

    /// <summary>主窗口实例，供主题切换等需要访问窗口根节点的场景使用。</summary>
    public static Window? MainWindowInstance => (Current as App)?._mainWindow;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _mainWindow = new MainWindow();

        // 通过 AppWindow 设置初始尺寸（避免 XAML 编译器的 Width/Height 解析问题）
        var hwnd = WindowNative.GetWindowHandle(_mainWindow);
        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        if (appWindow is not null)
        {
            appWindow.Resize(new Windows.Graphics.SizeInt32(1280, 800));
        }

        _mainWindow.Activate();

        // 启动时应用保存的主题（明暗 + 家族强调色/云母/侧栏），无需等设置页加载
        OCAT.WinUI.Services.AppThemeService.ApplySavedTheme(
            _mainWindow.Content as Microsoft.UI.Xaml.FrameworkElement);
    }

    /// <summary>获取当前主窗口句柄，供内容对话框挂载使用。</summary>
    public static IntPtr GetMainWindowHandle()
    {
        var app = Current as App;
        return app?._mainWindow is not null
            ? WinRT.Interop.WindowNative.GetWindowHandle(app._mainWindow)
            : IntPtr.Zero;
    }
}
