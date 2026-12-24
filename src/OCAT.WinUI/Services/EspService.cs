using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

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

    /// <summary>是否为自动优选的最佳 ESP（★ 推荐）</summary>
    public bool IsRecommended { get; set; }

    /// <summary>主标题：人话描述「是什么 · 多大 · 挂在哪」，自动优选带 ★ 推荐。</summary>
    public string DisplayName =>
        (IsRecommended ? "★ " : "") +
        (string.IsNullOrEmpty(Label) ? "ESP 系统分区" : $"ESP · {Label}") +
        "  ·  " + FormatSize(Capacity) +
        "  [" + (string.IsNullOrEmpty(DriveLetter) ? "待挂载" : DriveLetter) + "]";

    /// <summary>副标题：精简的磁盘分区与卷标识，不再堆一长串 GUID 路径。</summary>
    public string SubTitle
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(PartitionInfo)) parts.Add(PartitionInfo);
            var shortId = ShortVolumeId;
            if (!string.IsNullOrEmpty(shortId)) parts.Add(shortId);
            return parts.Count == 0 ? "EFI 系统分区 · 未分配到已知磁盘" : string.Join("  ·  ", parts);
        }
    }

    /// <summary>从 \\?\Volume{guid}\ 提取短卷标识，如「卷 8F3A12C4」。</summary>
    public string ShortVolumeId
    {
        get
        {
            var open = DeviceId.IndexOf('{');
            var close = DeviceId.IndexOf('}');
            if (open >= 0 && close > open)
            {
                var guid = DeviceId.Substring(open + 1, close - open - 1);
                return "卷 " + (guid.Length >= 8 ? guid.Substring(0, 8).ToUpperInvariant() : guid);
            }
            return string.Empty;
        }
    }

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
        var partitionInfoMap = GetEspPartitionInfo(); // 兜底：无法精确定位物理磁盘时使用
        var diskModels = GetDiskModels();
        var partitionOffsets = GetPartitionOffsets();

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

                    var diskInfo = ResolveDiskPartitionInfo(deviceId, diskModels, partitionOffsets);
                    result.Add(new EspPartition
                    {
                        DeviceId = deviceId,
                        DriveLetter = string.IsNullOrEmpty(drive) ? null : drive,
                        Label = label,
                        Capacity = capacity,
                        PartitionInfo = string.IsNullOrEmpty(diskInfo) ? partitionInfoMap : diskInfo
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

    /// <summary>
    /// 一键自动检测并挂载最佳 ESP，无需用户手动扫描、选分区或填盘符。
    /// 优先复用已挂载且含 EFI\OC\config.plist 的分区，其次已挂载含 EFI 的分区，
    /// 再其次 GPT 明确标记为 EFI System 的未挂载分区；盘符被占用时自动挑空闲盘符。
    /// 返回 EFI 目录路径（若返回 null，错误信息见 message）。
    /// </summary>
    public static string? AutoMount(out string message, string preferredDrive = "S")
    {
        IReadOnlyList<EspPartition> list;
        try
        {
            list = Enumerate();
        }
        catch (Exception ex)
        {
            message = $"自动检测 ESP 失败：{ex.Message}";
            return null;
        }

        if (list.Count == 0)
        {
            message = "未找到 EFI 系统分区。请确认磁盘为 GPT 分区表且存在 ESP（通常 100–600 MB FAT32）。";
            return null;
        }

        var best = PickBest(list);
        if (best is null)
        {
            message = "未找到 EFI 系统分区。请确认磁盘为 GPT 分区表且存在 ESP（通常 100–600 MB FAT32）。";
            return null;
        }

        string drive;
        bool newlyMounted = false;
        if (!string.IsNullOrEmpty(best.DriveLetter))
        {
            drive = best.DriveLetter!;
        }
        else
        {
            var mounted = Mount(best, preferredDrive, out var error);
            if (mounted is null)
            {
                message = $"自动挂载失败：{error}";
                return null;
            }
            drive = mounted;
            best.DriveLetter = mounted;
            newlyMounted = true;
        }

        var efiDir = Path.Combine(drive + "\\", "EFI");
        var hasEfi = Directory.Exists(efiDir);
        var hasConfig = File.Exists(Path.Combine(efiDir, "OC", "config.plist"));
        var detail = hasConfig ? " · 已发现 EFI\\OC\\config.plist"
                   : hasEfi ? " · 已发现 EFI 目录"
                   : " · 该分区暂未包含 EFI 目录";
        message = (newlyMounted ? "已自动挂载到 " : "已自动定位到 ") + drive + detail
                  + (list.Count > 1 ? $"（检测到 {list.Count} 个 ESP，已优选最佳分区）" : "");
        return hasEfi ? efiDir : drive + "\\";
    }

    /// <summary>从已枚举的 ESP 中自动优选最佳分区（服务层与界面层共用同一判定）。</summary>
    public static EspPartition? PickBest(IReadOnlyList<EspPartition> list)
    {
        foreach (var p in list) p.IsRecommended = false;
        var best = list.OrderByDescending(AutoScore).ThenByDescending(p => p.Capacity).FirstOrDefault();
        if (best is not null) best.IsRecommended = true;
        return best;
    }

    /// <summary>自动选择优先级：已挂载含 OC 配置 &gt; 已挂载含 EFI &gt; GPT 明确标记 &gt; 其它。</summary>
    private static int AutoScore(EspPartition p)
    {
        int score = 0;
        if (!string.IsNullOrEmpty(p.DriveLetter))
        {
            score += 10;
            var drive = p.DriveLetter!;
            if (Directory.Exists(Path.Combine(drive + "\\", "EFI"))) score += 20;
            if (File.Exists(Path.Combine(drive + "\\", "EFI", "OC", "config.plist"))) score += 30;
        }
        else if (!string.IsNullOrEmpty(p.PartitionInfo))
        {
            score += 5; // GPT 中明确标记为 EFI System 的未挂载分区
        }
        return score;
    }

    /// <summary>以管理员权限重启自身并带参数执行一键挂载（用于非管理员时的一键提权）。</summary>
    public static bool TryRelaunchElevated(string argument = "--auto-mount-esp")
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return false;
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = exe,
                Arguments = argument,
                UseShellExecute = true,
                Verb = "runas"
            });
            return true;
        }
        catch
        {
            return false; // 用户取消了 UAC 弹窗或提权被策略拒绝
        }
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
        // 优先 S-Z（ESP 常用，S 排最前），再 R..C；原串从 Z 开始，与注释和首选盘符 S 相反
        var candidates = "STUVWXYZRQPONMLKJIHGFEDC";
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

    // ---- 精确定位每个 ESP 的所属物理磁盘（IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS）----
    // 不依赖盘符与 WMI 关联猜测，即使 ESP 未挂载盘符或系统存在多个 ESP 也能准确对应到磁盘号/型号/分区号。

    private const uint IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS = 0x00560000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize,
        IntPtr lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    private static bool GetVolumeDiskAndOffset(string volumeDeviceId, out int diskNumber, out ulong startingOffset)
    {
        diskNumber = -1;
        startingOffset = 0;
        if (string.IsNullOrEmpty(volumeDeviceId)) return false;

        // IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS 属于 FILE_ANY_ACCESS，
        // 以 0 访问权限打开即可，普通权限下也能查到所属物理磁盘，无需管理员。
        using var handle = CreateFileW(volumeDeviceId, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return false;

        // VOLUME_DISK_EXTENTS: DWORD NumberOfDiskExtents + 4 字节对齐 + DISK_EXTENT[DiskNumber(4) + StartingOffset(8) + ExtentLength(8)]
        var buffer = Marshal.AllocHGlobal(4096);
        try
        {
            if (!DeviceIoControl(handle, IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS,
                    IntPtr.Zero, 0, buffer, 4096, out var returned, IntPtr.Zero))
                return false;
            // 至少要有 NumberOfDiskExtents(4) + 对齐(4) + 首个 DISK_EXTENT(24) = 32 字节，
            // 否则读到的是未初始化内存，绝不能用于磁盘归属判断。
            if (returned < 32) return false;
            if (Marshal.ReadInt32(buffer) <= 0) return false;
            var extent = IntPtr.Add(buffer, 8);
            diskNumber = Marshal.ReadInt32(extent);
            startingOffset = (ulong)Marshal.ReadInt64(extent, 4);
            return diskNumber >= 0;
        }
        catch { return false; }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static Dictionary<int, string> GetDiskModels()
    {
        var map = new Dictionary<int, string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\CIMV2", "SELECT Index, Model FROM Win32_DiskDrive");
            foreach (var d in searcher.Get())
            {
                using (d)
                {
                    if (int.TryParse(d["Index"]?.ToString(), out var idx))
                    {
                        var model = (d["Model"]?.ToString() ?? string.Empty).Trim();
                        if (model.Length > 34) model = model.Substring(0, 34).TrimEnd() + "…";
                        map[idx] = model;
                    }
                }
            }
        }
        catch { /* 忽略 */ }
        return map;
    }

    private static Dictionary<(int Disk, ulong Offset), int> GetPartitionOffsets()
    {
        var map = new Dictionary<(int, ulong), int>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "root\\CIMV2", "SELECT DiskIndex, PartitionNumber, StartingOffset FROM Win32_DiskPartition");
            foreach (var p in searcher.Get())
            {
                using (p)
                {
                    if (int.TryParse(p["DiskIndex"]?.ToString(), out var disk) &&
                        int.TryParse(p["PartitionNumber"]?.ToString(), out var num) &&
                        ulong.TryParse(p["StartingOffset"]?.ToString(), out var offset))
                        map[(disk, offset)] = num;
                }
            }
        }
        catch { /* 忽略 */ }
        return map;
    }

    private static string ResolveDiskPartitionInfo(
        string volumeDeviceId,
        Dictionary<int, string> diskModels,
        Dictionary<(int Disk, ulong Offset), int> partitionOffsets)
    {
        if (!GetVolumeDiskAndOffset(volumeDeviceId, out var disk, out var offset)) return string.Empty;
        var text = $"磁盘 {disk}";
        if (diskModels.TryGetValue(disk, out var model) && !string.IsNullOrWhiteSpace(model))
            text += $"（{model}）";
        if (partitionOffsets.TryGetValue((disk, offset), out var partNum))
            text += $" · 分区 {partNum}";
        return text;
    }
}
