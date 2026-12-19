using System.Diagnostics;
using WinRT.Interop;

namespace OCAT.WinUI.Services;

/// <summary>
/// 文件夹选择服务。MainWindow 启动时通过 <see cref="Initialize"/> 注入窗口句柄，
/// 供各功能页复用 WinRT FolderPicker（WinUI 3 必须绑定窗口句柄）。
/// </summary>
public static class FilePickerService
{
    private static IntPtr _hwnd;

    public static void Initialize(IntPtr hwnd) => _hwnd = hwnd;

    /// <summary>选择文件夹，返回完整路径；取消返回 null。</summary>
    public static string? PickFolder(string title)
    {
        if (_hwnd == IntPtr.Zero) return null;
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Desktop
            };
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, _hwnd);
            // 同步等待：本服务在 RelayCommand 的异步包装里调用，这里用 GetAwaiter 阻塞量极小
            var folder = picker.PickSingleFolderAsync().GetAwaiter().GetResult();
            return folder?.Path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>选择单个文件（可指定扩展名过滤），返回完整路径；取消返回 null。</summary>
    public static async Task<string?> PickFileAsync(string title, params string[] extensions)
    {
        if (_hwnd == IntPtr.Zero) return null;
        try
        {
            var picker = new Windows.Storage.Pickers.FileOpenPicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads,
                ViewMode = Windows.Storage.Pickers.PickerViewMode.List
            };
            var exts = extensions ?? Array.Empty<string>();
            if (exts.Length == 0) picker.FileTypeFilter.Add("*");
            foreach (var ext in exts) if (!string.IsNullOrEmpty(ext)) picker.FileTypeFilter.Add(ext.StartsWith('.') ? ext : "." + ext);
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSingleFileAsync();
            return file?.Path;
        }
        catch { return null; }
    }

    /// <summary>选择保存文件位置，返回完整路径；取消返回 null。</summary>
    public static async Task<string?> PickSaveFileAsync(string title, string suggestedName, string filterName, string extension)
    {
        if (_hwnd == IntPtr.Zero) return null;
        try
        {
            var picker = new Windows.Storage.Pickers.FileSavePicker
            {
                SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.Downloads,
                SuggestedFileName = suggestedName
            };
            picker.FileTypeChoices.Add(filterName, new List<string> { extension });
            InitializeWithWindow.Initialize(picker, _hwnd);
            var file = await picker.PickSaveFileAsync();
            return file?.Path;
        }
        catch { return null; }
    }

    /// <summary>在资源管理器中打开目录。</summary>
    public static void OpenFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { /* 忽略 */ }
    }
}
