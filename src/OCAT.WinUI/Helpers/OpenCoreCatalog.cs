namespace OCAT.WinUI.Helpers;

/// <summary>
/// OpenCore 配置节元数据。
/// 8 大节对应原 Qt 项目 tabTotal 下的：
/// tabACPI / tabBooter / tabDP / tabKernel / tabMisc / tabNVRAM / tabPlatformInfo / tabUEFI
/// </summary>
public sealed record SectionInfo(
    string Key,
    string Title,
    string Subtitle,
    string Glyph,
    string Description,
    IReadOnlyList<string> Subsections);

public static class OpenCoreCatalog
{
    public static readonly IReadOnlyList<SectionInfo> Sections = new[]
    {
        new SectionInfo(
            "ACPI", "ACPI", "固件表与补丁", "\uE8EE",
            "管理 ACPI 表的添加、删除、补丁与 Quirks。用于修复 DSDT/SSDT 兼容性问题。",
            new[] { "Add", "Delete", "Patch", "Quirks" }),

        new SectionInfo(
            "Booter", "Booter", "引导注入与内存", "\uE7B8",
            "引导阶段的内核注入、内存映射修复与 Quirks 配置。",
            new[] { "Add", "Delete", "Force", "Patch", "MmioWhitelist", "Quirks" }),

        new SectionInfo(
            "Kernel", "Kernel", "内核驱动与补丁", "\uE8BF",
            "Kext 注入、内核补丁、CPU 屏蔽与驱动加载策略。",
            new[] { "Add", "Block", "Delete", "Emulate", "Force", "Patch", "Quirks", "Scheme" }),

        new SectionInfo(
            "Misc", "Misc", "引导界面与调试", "\uE90B",
            "启动菜单、调试、安全策略、工具与序列号等杂项配置。",
            new[] { "Boot", "Debug", "Entries", "Security", "Tools", "BlessOverride" }),

        new SectionInfo(
            "NVRAM", "NVRAM", "固件变量", "\uE8CE",
            "NVRAM 变量的添加、删除与旧版映射（LegacySchema）。",
            new[] { "Add", "Delete", "LegacySchema" }),

        new SectionInfo(
            "PlatformInfo", "PlatformInfo", "机型与 SMBIOS", "\uE9B2",
            "生成硬件型号信息：Generic、DataHub、Memory、PlatformNVRAM、SMBIOS。",
            new[] { "Generic", "DataHub", "Memory", "PlatformNVRAM", "SMBIOS" }),

        new SectionInfo(
            "UEFI", "UEFI", "驱动与协议", "\uE9A5",
            "UEFI 驱动、音频、输入、输出及协议覆盖等底层配置。",
            new[] { "Drivers", "APFS", "AppleInput", "Audio", "Input", "Output",
                    "ProtocolOverrides", "Quirks", "ReservedMemory" })
    };

    /// <summary>
    /// 常见键的说明字典，移植自原 mainwindow.ui 中的 tooltip 文本。
    /// 键名不区分大小写。
    /// </summary>
    private static readonly Dictionary<string, string> KeyHints =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["FadtEnableReset"] = "在 FADT 表中提供复位寄存器与标志，以启用重启与关机。",
            ["NormalizeHeaders"] = "清理 ACPI 头字段，规避 macOS 的 ACPI 实现缺陷导致的启动崩溃。",
            ["ResetLogoStatus"] = "将 BGRT 表的显示状态字段重置为 false。",
            ["ResetHwSig"] = "将 FACS 表的 HardwareSignature 值重置为 0。",
            ["RebaseRegions"] = "尝试启发式重定位 ACPI 内存区域，不建议使用。",
            ["SyncTableIds"] = "同步表 ID 以保持 ACPI 表一致性。",
            ["AllowRelocationBlock"] = "允许通过重定位块引导 macOS。",
            ["AvoidRuntimeDefrag"] = "防止 boot.efi 对运行时内存进行碎片整理。",
            ["DevirtualiseMmio"] = "从选定的 MMIO 区域移除运行时属性。",
            ["DisableSingleUser"] = "禁用单用户模式。",
            ["DisableVariableWrite"] = "防止 macOS 写入 NVRAM。",
            ["DiscardHibernateMap"] = "复用原始休眠内存映射。",
            ["EnableSafeModeSlide"] = "在安全模式下为 bootloader 打补丁以启用 KASLR。",
            ["EnableWriteUnprotector"] = "允许对 UEFI 运行时服务代码进行写访问。",
            ["ForceExitBootServices"] = "内存映射变化导致失败时重试 ExitBootServices。",
            ["ProvideCustomSlide"] = "在低内存情况下提供自定义 KASLR slide。",
            ["ProtectMemoryRegions"] = "保护内存区域免受错误访问。",
            ["SetupVirtualMap"] = "在 SetVirtualAddresses 处设置虚拟内存。",
            ["RebuildAppleMemoryMap"] = "生成与 macOS 兼容的内存映射。",
            ["Enabled"] = "是否启用此项。",
            ["Comment"] = "用户备注，不影响功能。",
            ["Path"] = "文件路径。",
            ["BundlePath"] = "驱动包的相对路径，如 Kexts/xxx.kext。",
            ["ExecutablePath"] = "可执行文件路径。",
            ["MinKernel"] = "生效的最低内核版本。",
            ["MaxKernel"] = "生效的最高内核版本。"
        };

    /// <summary>根据键名取提示文本；没有则返回通用说明。</summary>
    public static string GetHint(string key) =>
        KeyHints.TryGetValue(key, out var hint)
            ? hint
            : "配置值。修改后点击“保存”写回 config.plist。";

    public static SectionInfo? Find(string key) =>
        Sections.FirstOrDefault(s => string.Equals(s.Key, key, StringComparison.OrdinalIgnoreCase));
}
