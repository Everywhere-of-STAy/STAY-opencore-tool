using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace OCAT.WinUI;

/// <summary>
/// 应用入口：自己写 Main 而非用 XAML 编译器生成的默认入口，配合单文件自包含发布。
/// Windows App SDK 的解包目录初始化由 SDK targets 注入的 [ModuleInitializer] 完成，
/// 这里不要手动设置 MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY，否则会覆盖 SDK 注入值。
/// </summary>
public static class Program
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    private static string CrashLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STAY-opencore tool", "crash.log");

    [STAThread]
    private static void Main(string[] args)
    {
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(p =>
            {
                var context = new DispatcherQueueSynchronizationContext(
                    DispatcherQueue.GetForCurrentThread());
                System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                App.LaunchArgs = args;
                new App();
            });
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
                File.AppendAllText(CrashLogPath, DateTime.Now.ToString("u") + "\n" + ex + "\n\n");
                MessageBoxW(IntPtr.Zero,
                    "启动失败：\n\n" + ex.Message + "\n\n日志：\n" + CrashLogPath,
                    "STAY-opencore tool 启动失败", 0x10);
            }
            catch { }
        }
    }
}
