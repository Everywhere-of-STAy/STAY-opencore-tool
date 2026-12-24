using System.Diagnostics;
using System.Text;
using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>校验结果条目。</summary>
public sealed class ValidationIssue
{
    public enum SeverityLevel { Error, Warning, Info }

    public SeverityLevel Severity { get; init; }
    public string Message { get; init; } = string.Empty;
    public string Section { get; init; } = string.Empty;

    public string Glyph => Severity switch
    {
        SeverityLevel.Error => "\uE711",
        SeverityLevel.Warning => "\uE7BA",
        _ => "\uE946"
    };

    public string SeverityText => Severity switch
    {
        SeverityLevel.Error => "错误",
        SeverityLevel.Warning => "警告",
        _ => "提示"
    };
}

/// <summary>
/// OpenCore 配置校验服务。
///
/// 原版 OCAT 调用 OpenCore 自带的 ocvalidate 工具；本实现提供两层：
/// 1) 内建启发式校验（无需外部工具，覆盖常见冲突/错误配置）
/// 2) 可选调用外部 ocvalidate 并解析其输出（若有）
/// </summary>
public static class OcValidateService
{
    /// <summary>对文档执行完整校验，返回问题列表。</summary>
    public static List<ValidationIssue> Validate(PlistDocument doc)
    {
        var issues = new List<ValidationIssue>();
        if (doc?.Root is null)
        {
            issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Error, Message = "未加载任何配置。", Section = "" });
            return issues;
        }

        var root = doc.Root;

        // ---- 必需顶层分区 ----
        string[] requiredSections = { "ACPI", "Booter", "DeviceProperties", "Kernel", "Misc", "NVRAM", "PlatformInfo", "UEFI" };
        foreach (var s in requiredSections)
        {
            if (Find(root, s) is null)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Error, Section = s, Message = $"缺少必需的顶层分区：{s}" });
        }

        CheckMisc(root, issues);
        CheckKernel(root, issues);
        CheckPlatformInfo(root, issues);
        CheckNvram(root, issues);
        CheckBooter(root, issues);
        CheckUefi(root, issues);
        CheckAcpi(root, issues);

        if (issues.Count == 0)
            issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "", Message = "内建校验通过：未发现常见的配置冲突或缺失项。" });

        return issues;
    }

    private static void CheckMisc(PlistNode root, List<ValidationIssue> issues)
    {
        var misc = Find(root, "Misc");
        if (misc is null) return;

        var boot = Find(misc, "Boot");
        if (boot is not null)
        {
            // Timeout：0 表示不显示启动菜单（常见于需要选择系统的场景）
            var timeout = GetScalar(boot, "Timeout");
            if (timeout is not null && int.TryParse(timeout, out var t) && t == 0)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "Misc.Boot", Message = "Boot.Timeout = 0：启动菜单将不会显示，无法选择其他系统。" });

            var pickerMode = GetScalar(boot, "PickerMode");
            if (pickerMode is not null && pickerMode == "Builtin" && Find(boot, "PickerAttributes") is not null)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Warning, Section = "Misc.Boot", Message = "Builtin PickerMode 下部分 PickerAttributes 选项无效。" });
        }

        var security = Find(misc, "Security");
        if (security is not null)
        {
            var vault = GetBool(security, "Vault");
            if (vault == true)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "Misc.Security", Message = "Vault=true：启用签名 vault，需确保已签名所有文件，否则系统无法启动。" });
            var csr = GetBool(security, "EnableCustomAppleCertificate");
            if (csr == true)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "Misc.Security", Message = "启用了自定义 Apple 证书校验，请确认证书配置正确。" });
        }

        var debug = Find(misc, "Debug");
        if (debug is not null)
        {
            // SampleConfig.plist 里 DisplayLevel=2147483648（0x80000000），超过 int.MaxValue；
            // 用 int.TryParse 会让真实的高调试级别永远漏检，改用 ulong。
            var level = GetScalar(debug, "DisplayLevel");
            if (level is not null && ulong.TryParse(level, System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out var lv) && lv > 1)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Warning, Section = "Misc.Debug", Message = $"DisplayLevel={lv}：调试输出级别较高，正式使用建议设为 1 或更低。" });
        }
    }

    private static void CheckKernel(PlistNode root, List<ValidationIssue> issues)
    {
        var kernel = Find(root, "Kernel");
        if (kernel is null) return;

        var add = Find(kernel, "Add");
        if (add is not null)
        {
            var enabled = add.Children.Where(c => GetBool(c, "Enabled") == true).ToList();
            if (enabled.Count == 0)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "Kernel.Add", Message = "Kernel.Add 中没有启用的 Kext。" });

            // 检查同一个 Kext 是否重复
            var bundles = enabled.Select(c => GetScalar(c, "BundlePath")).Where(s => !string.IsNullOrEmpty(s)).ToList();
            var dupes = bundles.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            foreach (var d in dupes)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Error, Section = "Kernel.Add", Message = $"Kext 重复添加：{d}" });

            // Lilu 依赖检查
            var hasLilu = bundles.Any(b => b!.Contains("Lilu.kext"));
            var needLilu = enabled.Where(c => IsLiluDependent(GetScalar(c, "BundlePath") ?? "")).ToList();
            if (!hasLilu && needLilu.Count > 0)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Warning, Section = "Kernel.Add", Message = $"检测到 {needLilu.Count} 个依赖 Lilu 的 Kext，但 Kernel.Add 中未启用 Lilu.kext。" });
        }

        var patch = Find(kernel, "Patch");
        if (patch is not null && patch.Children.Any(c => GetBool(c, "Enabled") == true))
            issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "Kernel.Patch", Message = "启用了 Kernel Patch，请确认补丁与当前 OpenCore 版本匹配。" });

        var quirks = Find(kernel, "Quirks");
        if (quirks is not null)
        {
            // 常见互斥：DisableIoMapper 与 DisableIoMapperMapping 不应同时启用
            if (GetBool(quirks, "DisableIoMapper") == true && GetBool(quirks, "DisableIoMapperMapping") == true)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Error, Section = "Kernel.Quirks", Message = "DisableIoMapper 与 DisableIoMapperMapping 不应同时启用。" });
        }
    }

    private static bool IsLiluDependent(string bundle)
    {
        string[] deps = { "WhateverGreen", "AppleALC", "VirtualSMC", "NullEthernet", "CPUFriend", "HibernationFixup", "RTCMemoryFixup", "LiluFriends" };
        return deps.Any(d => bundle.Contains(d, StringComparison.OrdinalIgnoreCase));
    }

    private static void CheckPlatformInfo(PlistNode root, List<ValidationIssue> issues)
    {
        var pi = Find(root, "PlatformInfo");
        if (pi is null) return;
        var generic = Find(pi, "Generic");
        if (generic is null) return;

        foreach (var key in new[] { "MLB", "SystemSerialNumber", "SystemUUID" })
        {
            var val = GetScalar(generic, key);
            if (string.IsNullOrWhiteSpace(val))
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Warning, Section = "PlatformInfo.Generic", Message = $"{key} 为空，可能导致 iMessage/FaceTime 等服务不可用。" });
        }
        var sn = GetScalar(generic, "SystemSerialNumber");
        if (!string.IsNullOrEmpty(sn) && (sn.Length < 11 || sn.Length > 17))
            issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Warning, Section = "PlatformInfo.Generic", Message = $"SystemSerialNumber 长度异常（{sn.Length}），典型序列号长度 11-17 位。" });
    }

    private static void CheckNvram(PlistNode root, List<ValidationIssue> issues)
    {
        var nvram = Find(root, "NVRAM");
        if (nvram is null) return;
        var add = Find(nvram, "Add");
        if (add is null) return;

        // csr-active-config 检查 SIP 配置
        // OpenCore 标准 NVRAM GUID 是 7C436110-AB2A-4BBB-A880-FE41995C9F82，
        // 原写成 7C436057，导致 SIP 设置提示永远不触发。
        var guid = add.Children.FirstOrDefault(c => c.Key.Contains("7C436110", StringComparison.OrdinalIgnoreCase));
        if (guid is not null)
        {
            var csr = Find(guid, "csr-active-config");
            if (csr is not null)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "NVRAM.Add", Message = "检测到 csr-active-config（SIP 设置），请确认其值符合预期（00000000=完全启用）。" });
        }
    }

    private static void CheckBooter(PlistNode root, List<ValidationIssue> issues)
    {
        var booter = Find(root, "Booter");
        if (booter is null) return;
        var quirks = Find(booter, "Quirks");
        if (quirks is null) return;

        if (GetBool(quirks, "ProvideCustomSlide") == true)
            issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "Booter.Quirks", Message = "ProvideCustomSlide=true：系统内存 slide 将被固定，通常配合 spoof 使用。" });
    }

    private static void CheckUefi(PlistNode root, List<ValidationIssue> issues)
    {
        var uefi = Find(root, "UEFI");
        if (uefi is null) return;
        var drivers = Find(uefi, "Drivers");
        if (drivers is not null && drivers.Children.Any(c => c.Scalar.EndsWith(".efi", StringComparison.OrdinalIgnoreCase)))
            issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Info, Section = "UEFI.Drivers", Message = "UEFI.Drivers 中列有驱动，请确认对应 .efi 文件已放入 EFI/OC/Drivers 目录。" });
    }

    private static void CheckAcpi(PlistNode root, List<ValidationIssue> issues)
    {
        var acpi = Find(root, "ACPI");
        if (acpi is null) return;
        var add = Find(acpi, "Add");
        if (add is not null)
        {
            var dupes = add.Children.Where(c => GetBool(c, "Enabled") == true)
                .Select(c => GetScalar(c, "Path")).Where(s => !string.IsNullOrEmpty(s))
                .GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key);
            foreach (var d in dupes)
                issues.Add(new ValidationIssue { Severity = ValidationIssue.SeverityLevel.Error, Section = "ACPI.Add", Message = $"ACPI 表重复添加：{d}" });
        }
    }

    // ---- 外部 ocvalidate 调用 ----
    public static (bool found, string output) RunExternalValidator(string ocvalidatePath, string configPath)
    {
        try
        {
            if (!File.Exists(ocvalidatePath)) return (false, "未找到 ocvalidate 可执行文件。");
            var psi = new ProcessStartInfo(ocvalidatePath)
            {
                ArgumentList = { configPath },
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p is null) return (false, "无法启动 ocvalidate。");
            var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            return (true, output);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    // ---- 辅助方法 ----
    public static PlistNode? Find(PlistNode parent, string key) =>
        parent.Children.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    public static string? GetScalar(PlistNode parent, string key) => Find(parent, key)?.Scalar;

    public static bool? GetBool(PlistNode parent, string key)
    {
        var node = Find(parent, key);
        if (node is null) return null;
        if (node.Kind == PlistValueKind.Boolean)
        {
            if (bool.TryParse(node.Scalar, out var b)) return b;
            return node.Scalar == "1";
        }
        if (bool.TryParse(node.Scalar, out var b2)) return b2;
        return null;
    }
}
