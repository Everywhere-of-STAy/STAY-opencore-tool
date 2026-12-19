using System.Diagnostics;
using System.Management;

namespace OCAT.WinUI.Services;

/// <summary>
/// EFI 系统分区（ESP）信息。
/// </summary>
public sealed class EspPartition
{
    /// <summary>卷设备路径，如 \\?\Volume{guid}\ （可直接传给 mountvol）</summary>
    public string DeviceId { get; set; } = string.Empty;

    /// <summary>卷标</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>容量（字节）</summary>
    public ulong Capacity { get; set; }

    /// <summary>当前盘符（如 "S:"），未挂载时为 null</summary>
    public string? DriveLetter { get; set; }

    /// <summary>磁盘/分区描述（来自 Win32_DiskPartition）</summary>
    public string PartitionInfo { get; set; } = string.Empty;

    public string DisplayName =>
        (string.IsNullOrEmpty(DriveLetter) ? "未挂载" : DriveLetter) +
        "  ·  " + FormatSize(Capacity) +
        (string.IsNullOrEmpty(Label) ? "" : "  ·  " + Label) +
        (string.IsNullOrEmpty(PartitionInfo) ? "" : "  ·  " + PartitionInfo);

    public string EffectivePath => string.IsNullOrEmpty(DriveLetter) ? "" : DriveLetter + "\\";

    private static string FormatSize(ulong bytes)
    {
        if (bytes >= 1024UL * 1024 * 1024)
            return $"{bytes / (1024.0 * 1024 * 1024):F1} GB";
        if (bytes >= 1024UL * 1024)
            return $"{bytes / (1024.0 * 1024):F0} MB";
        return $"{bytes} B";
    }
}

/// <summary>
/// ESP 挂载服务 —— 用纯 .NET 重写原 Qt 项目依赖 FindESP.exe / diskutil 的逻辑。
///
/// 原实现（Windows）：调用外部 FindESP.exe -mount:* + winfile.exe。
/// 本实现：用 WMI 枚举 FAT32 卷并识别含 \EFI 目录的卷（即 ESP），
///         再用 mountvol.exe 分配盘符，不依赖任何第三方可执行文件。
/// </summary>
public static class EspService
{
    /// <summary>枚举系统中的所有 ESP 分区。</summary>
    public static IReadOnlyList<EspPartition> Enumerate()
    {
        var result = new List<EspPartition>();
        var partitionInfoMap = GetEspPartitionInfo();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\CIMV2",
                "SELECT DeviceID, DriveLetter, Label, Capacity, FileSystem FROM Win32_Volume");

            foreach (var volume in searcher.Get())
            {
                using (volume)
                {
                    var fs = volume["FileSystem"]?.ToString() ?? string.Empty;
                    if (!fs.Equals("FAT32", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var deviceId = volume["DeviceID"]?.ToString() ?? string.Empty;
                    var drive = volume["DriveLetter"]?.ToString();
                    var label = volume["Label"]?.ToString() ?? string.Empty;
                    var capacity = Convert.ToUInt64(volume["Capacity"] ?? 0);

                    // 识别 ESP：有盘符时检查 \EFI 目录；无盘符时用卷容量与 GPT 分区类型辅助判断
                    // 注意：drive 形如 "S:"，必须拼成 "S:\EFI"（根目录），"S:EFI" 是相对路径会误判。
                    bool isEsp = false;
                    if (!string.IsNullOrEmpty(drive))
                    {
                        var efiDir = drive!.EndsWith('\\') ? drive + "EFI" : drive + "\\EFI";
                        var bootDir = drive!.EndsWith('\\') ? drive + "BOOT" : drive + "\\BOOT";
                        if (Directory.Exists(efiDir) || Directory.Exists(bootDir))
                            isEsp = true;
                        else if (IsLikelyEspBySize(capacity))
                            isEsp = true; // 小 FAT32 卷即便没有 EFI 目录也列出来（可能未初始化）
                    }
                    else if (IsLikelyEspBySize(capacity))
                        isEsp = true;

                    if (!isEsp)
                        continue;

                    result.Add(new EspPartition
                    {
                        DeviceId = deviceId,
                        DriveLetter = string.IsNullOrEmpty(drive) ? null : drive,
                        Label = label,
                        Capacity = capacity,
                        PartitionInfo = partitionInfoMap
                    });
                }
            }
        }
        catch (ManagementException)
        {
            // WMI 不可用，返回空
        }

        return result;
    }

    /// <summary>把 ESP 挂载到指定盘符（mountvol，需管理员权限）。</summary>
    public static string? Mount(EspPartition partition, string driveLetter, out string error)
    {
        error = string.Empty;
        if (!IsAdministrator())
        {
            error = "需要管理员权限才能挂载 ESP。请以管理员身份运行本程序。";
            return null;
        }

        var letter = NormalizeDriveLetter(driveLetter);
        if (letter is null)
        {
            error = "盘符无效，请输入单个字母（A–Z）。";
            return null;
        }

        // 若目标盘符已被占用，自动挑一个空闲盘符（原版 FindESP 也是自动分配）。
        // 典型场景：S: 已被之前的 ESP 占用，再挂就会失败 "驱动器正在使用"。
        if (IsDriveInUse(letter))
        {
            var free = FindFreeDriveLetter();
            if (free is null)
            {
                error = $"盘符 {letter} 已被占用，且没有可用的空闲盘符。";
                return null;
            }
            letter = free;
        }

        try
        {
            // mountvol X: \\?\Volume{guid}\  —— 把指定卷挂到盘符
            var psi = new ProcessStartInfo
            {
                FileName = "mountvol.exe",
                Arguments = $"{letter} \"{partition.DeviceId}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 mountvol.exe。");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                error = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                return null;
            }
            return letter;
        }
        catch (Exception ex)
        {
            error = $"挂载时发生异常：{ex.Message}";
            return null;
        }
    }

    /// <summary>卸载指定盘符的卷。</summary>
    public static bool Unmount(string driveLetter, out string error)
    {
        error = string.Empty;
        if (!IsAdministrator())
        {
            error = "需要管理员权限才能卸载 ESP。";
            return false;
        }
        var letter = NormalizeDriveLetter(driveLetter);
        if (letter is null) { error = "盘符无效。"; return false; }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "mountvol.exe",
                Arguments = $"{letter} /D",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 mountvol.exe。");
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) { error = stderr; return false; }
            return true;
        }
        catch (Exception ex)
        {
            error = $"卸载时发生异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>用资源管理器打开路径。</summary>
    public static bool OpenInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>当前进程是否以管理员身份运行。</summary>
    public static bool IsAdministrator()
    {
        try
        {
            using var windowsIdentity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(windowsIdentity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string? NormalizeDriveLetter(string input)
    {
        var s = input.Trim().TrimEnd(':').TrimEnd('\\');
        if (s.Length != 1 || !char.IsLetter(s[0]))
            return null;
        return char.ToUpperInvariant(s[0]) + ":";
    }

    /// <summary>盘符是否已被占用（含网络驱动器 / 映射）。</summary>
    private static bool IsDriveInUse(string letter)
    {
        var name = letter + "\\";
        return DriveInfo.GetDrives().Any(d =>
            string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>从后往前找一个空闲盘符（S→Z→R…C，跳过 A/B 软驱习惯位）。</summary>
    private static string? FindFreeDriveLetter()
    {
        var used = new HashSet<string>(
            DriveInfo.GetDrives().Select(d => d.Name.TrimEnd('\\').TrimEnd(':')),
            StringComparer.OrdinalIgnoreCase);
        // 优先 S-Z（ESP 常用），再 R..C
        var candidates = "ZYXWVUTSRQPONMLKJIHGFEDC";
        foreach (var ch in candidates)
        {
            var l = ch.ToString();
            if (!used.Contains(l)) return l + ":";
        }
        return null;
    }

    // ESP 通常 100–600 MB
    private static bool IsLikelyEspBySize(ulong bytes) =>
        bytes >= 50UL * 1024 * 1024 && bytes <= 1024UL * 1024 * 1024;

    // 找出 GPT 上被标记为 EFI System 的分区，作为展示用的补充信息。
    // 只在系统里恰好有一个 EFI 分区时返回其信息；多个 ESP 时无法把某条信息可靠对应到具体卷，
    // 此时返回空串，避免把所有卷都标成同一个磁盘/分区号（张冠李戴）。
    private static string GetEspPartitionInfo()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\CIMV2",
                "SELECT DiskIndex, PartitionNumber, Type FROM Win32_DiskPartition");
            string? first = null;
            foreach (var p in searcher.Get())
            {
                using (p)
                {
                    var type = p["Type"]?.ToString() ?? string.Empty;
                    // 中文 Windows 返回 "EFI 系统分区"，英文返回 "EFI System Partition"
                    if (type.Contains("EFI", StringComparison.OrdinalIgnoreCase) &&
                        (type.Contains("System", StringComparison.OrdinalIgnoreCase) || type.Contains("系统")))
                    {
                        if (first is not null) return string.Empty; // 多个 EFI 分区，无法一一对应
                        first = $"磁盘 {p["DiskIndex"]} · 分区 {p["PartitionNumber"]}";
                    }
                }
            }
            return first ?? string.Empty;
        }
        catch { /* 忽略 */ }
        return string.Empty;
    }
}
