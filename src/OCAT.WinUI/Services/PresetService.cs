using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>预设方案（原 dlgPreset + Intel/AMD Quirks 建议下拉）。</summary>
public sealed class QuirkPreset
{
    public string Name { get; init; } = string.Empty;
    public string CpuVendor { get; init; } = "通用"; // Intel / AMD / 通用
    public string Description { get; init; } = string.Empty;
    public Dictionary<string, Dictionary<string, string>> Changes { get; init; } = new();
    // 结构: 节名 -> (键名 -> 值)
}

public static class PresetService
{
    public static List<QuirkPreset> GetAll() => new()
    {
        new QuirkPreset
        {
            Name = "Intel 桌面平台推荐 Quirks",
            CpuVendor = "Intel",
            Description = "基于 Dortania OpenCore Install Guide 的 Intel 桌面平台通用 Quirks 组合。",
            Changes = new()
            {
                ["Kernel.Quirks"] = new()
                {
                    ["DisableIoMapper"] = "true",
                    ["PanicKextPatch"] = "true",
                    ["Cpuid1Mask"] = "",
                    ["IgnoreInvalidCPUInfo"] = "false"
                },
                ["Booter.Quirks"] = new()
                {
                    ["DevirtualiseMmio"] = "true",
                    ["ProtectUefiServices"] = "false",
                    ["RebuildAppleMemoryMap"] = "true",
                    ["SetupVirtualMap"] = "true",
                    ["SyncRuntimePermissions"] = "true"
                }
            }
        },
        new QuirkPreset
        {
            Name = "Intel 笔记本推荐 Quirks",
            CpuVendor = "Intel",
            Description = "Intel 笔记本平台，含电池与触控板相关补丁建议。",
            Changes = new()
            {
                ["Kernel.Quirks"] = new()
                {
                    ["DisableIoMapper"] = "true",
                    ["AppleCpuPmCfgLock"] = "false",
                    ["ExternalDiskIcons"] = "true",
                    ["ThirdPartyDrives"] = "true"
                },
                ["Booter.Quirks"] = new()
                {
                    ["DevirtualiseMmio"] = "true",
                    ["SetupVirtualMap"] = "true",
                    ["RebuildAppleMemoryMap"] = "true"
                }
            }
        },
        new QuirkPreset
        {
            Name = "AMD Ryzen 推荐 Quirks",
            CpuVendor = "AMD",
            Description = "基于 Dortania 的 AMD Ryzen 平台通用 Quirks 组合。",
            Changes = new()
            {
                ["Kernel.Quirks"] = new()
                {
                    ["DisableIoMapper"] = "false",
                    ["PanicKextPatch"] = "true",
                    ["LinkTimePatch"] = "false",
                    ["ProvideCustomKextVeto"] = "false"
                },
                ["Booter.Quirks"] = new()
                {
                    ["DevirtualiseMmio"] = "true",
                    ["ProvideCustomSlide"] = "true",
                    ["RebuildAppleMemoryMap"] = "true",
                    ["SetupVirtualMap"] = "true",
                    ["SyncRuntimePermissions"] = "true"
                }
            }
        },
        new QuirkPreset
        {
            Name = "HDA 音频 PCI 路由预设",
            CpuVendor = "通用",
            Description = "为 DeviceProperties 添加常见 HDA 音频设备路径 PciRoot(0x0)/Pci(0x1b,0x0)。",
            Changes = new()
            {
                ["DeviceProperties.Add"] = new()
                {
                    ["PciRoot(0x0)/Pci(0x1b,0x0)"] = ""
                }
            }
        },
        new QuirkPreset
        {
            Name = "最小化稳定配置",
            CpuVendor = "通用",
            Description = "关闭大多数实验性 Quirks，适合追求稳定的系统。",
            Changes = new()
            {
                ["Kernel.Quirks"] = new()
                {
                    ["DisableIoMapper"] = "false",
                    ["LapicKernelPanic"] = "false",
                    ["PanicKextPatch"] = "false"
                },
                ["Booter.Quirks"] = new()
                {
                    ["AvoidRuntimeDefrag"] = "true",
                    ["SetupVirtualMap"] = "false"
                }
            }
        }
    };

    /// <summary>把预设应用到文档，返回修改的节点数。</summary>
    public static int Apply(QuirkPreset preset, PlistDocument doc)
    {
        int count = 0;
        foreach (var (sectionPath, entries) in preset.Changes)
        {
            // 支持 "Kernel.Quirks" 形式的路径
            var parts = sectionPath.Split('.');
            PlistNode? node = doc.Root;
            foreach (var part in parts)
            {
                node = node is null ? null : OcValidateService.Find(node, part);
                if (node is null) break;
            }
            if (node is null) continue;

            foreach (var (key, value) in entries)
            {
                var target = OcValidateService.Find(node, key);
                if (target is null)
                {
                    // 键不存在时按值推断类型创建
                    var kind = value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase)
                        ? PlistValueKind.Boolean : PlistValueKind.String;
                    target = new PlistNode { Key = key, Kind = kind };
                    node.Children.Add(target);
                }
                if (target.Kind == PlistValueKind.Boolean)
                    target.Scalar = value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
                else
                    target.Scalar = value;
                count++;
            }
        }
        if (count > 0) doc.IsDirty = true;
        return count;
    }
}
