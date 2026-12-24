using System.Runtime.InteropServices;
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

    /// <summary>启动命令行参数（如 --auto-mount-esp：提权重启后自动挂载 ESP）。</summary>
    public static string[] LaunchArgs { get; set; } = Array.Empty<string>();

    /// <summary>主窗口实例，供主题切换等需要访问窗口根节点的场景使用。</summary>
    public static Window? MainWindowInstance => (Current as App)?._mainWindow;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    public App()
    {
        InitializeComponent();
        // Program.Main 的 try/catch 管不到 WinUI 回调里的异常；若只写日志并
        // e.Handled = true，InitializeComponent / OnLaunched / new MainWindow 失败时
        // 会留下「进程活着、没有窗口、没有任何提示」的假死现场。
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData), "STAY-opencore tool");
                Directory.CreateDirectory(dir);
                var log = Path.Combine(dir, "crash.log");
                File.AppendAllText(log, DateTime.Now.ToString("u") + "\n" + e.Exception + "\n\n");
                MessageBoxW(IntPtr.Zero, "启动或运行出错：\n\n" + e.Exception.Message + "\n\n日志：\n" + log,
                    "STAY-opencore tool 出错", 0x10);
            }
            catch { }
            Environment.Exit(1);
        };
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
