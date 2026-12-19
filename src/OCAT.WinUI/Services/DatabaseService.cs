using System.IO;
using System.Text;
using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>基础配置项（配置数据库）。</summary>
public sealed class BaseConfigItem
{
    public string FileName { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string Platform => FileName.StartsWith("Desktop", StringComparison.OrdinalIgnoreCase) ? "桌面" :
                              FileName.StartsWith("Laptop", StringComparison.OrdinalIgnoreCase) ? "笔记本" : "其它";
    public string CpuVendor => FileName.Contains("AMD", StringComparison.OrdinalIgnoreCase) ? "AMD" : "Intel";
    public string DisplayName => Path.GetFileNameWithoutExtension(FileName);
}

/// <summary>
/// 配置数据库 + EFI 生成 + 备份 + 迁移服务。
/// 原版：dlgdatabase + mymethod.generateEFI。
/// </summary>
public static class DatabaseService
{
    private static string BaseConfigDir =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "BaseConfigs");

    public static List<BaseConfigItem> GetBaseConfigs()
    {
        var result = new List<BaseConfigItem>();
        try
        {
            if (!Directory.Exists(BaseConfigDir)) return result;
            foreach (var f in Directory.GetFiles(BaseConfigDir, "*.plist").OrderBy(x => x))
                result.Add(new BaseConfigItem { FileName = Path.GetFileName(f), FullPath = f });
        }
        catch { /* 忽略权限问题 */ }
        return result;
    }

    public static PlistDocument LoadBaseConfig(BaseConfigItem item) => PlistService.LoadFromFile(item.FullPath);

    /// <summary>
    /// 从当前 config 生成完整 EFI 目录结构（BOOT/ + OC/ 及子目录）。
    /// 只创建目录结构与 config.plist，不复制开源二进制（许可与体积原因），
    /// 并在 README 中提示用户还需放置 OpenCore 引导文件与 Kext。
    /// </summary>
    public static (bool ok, string path, string message) GenerateEfi(PlistDocument doc, string targetRoot)
    {
        try
        {
            var efi = Path.Combine(targetRoot, "EFI");
            var boot = Path.Combine(efi, "BOOT");
            var oc = Path.Combine(efi, "OC");
            Directory.CreateDirectory(boot);
            Directory.CreateDirectory(oc);
            foreach (var sub in new[] { "ACPI", "Drivers", "Kexts", "Resources", "Tools" })
                Directory.CreateDirectory(Path.Combine(oc, sub));

            // 用 ToXmlString 写副本，不能用 SaveToFile——后者会把 doc.FilePath 改写成 EFI 里的
            // 新路径并清掉 IsDirty，导致用户之后按 Ctrl+S 存错位置、未保存修改被误标记已保存。
            File.WriteAllText(Path.Combine(oc, "config.plist"), PlistService.ToXmlString(doc), new UTF8Encoding(false));

            var readme = Path.Combine(efi, "README-STAY.txt");
            File.WriteAllText(readme,
                "此 EFI 目录由 STAY-opencore tool 生成。\n" +
                "目录结构已就绪，config.plist 已写入 EFI/OC/。\n\n" +
                "使用前请自行放置：\n" +
                "  - EFI/BOOT/BOOTx64.efi（OpenCore 引导器）\n" +
                "  - EFI/OC/OpenCore.efi\n" +
                "  - EFI/OC/Drivers/*.efi\n" +
                "  - EFI/OC/Kexts/*.kext\n" +
                "  - EFI/OC/ACPI/*.aml\n\n" +
                "可通过 STAY-opencore tool 的「同步更新」功能下载官方 OpenCore 与 Kext。\n",
                Encoding.UTF8);

            return (true, efi, $"EFI 目录已生成：{efi}");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, $"生成失败：{ex.Message}");
        }
    }

    /// <summary>备份 EFI 目录到目标位置（保留原结构）。</summary>
    public static (bool ok, string message) BackupEfi(string sourceEfiDir, string backupRoot)
    {
        try
        {
            if (!Directory.Exists(sourceEfiDir))
                return (false, "源 EFI 目录不存在。请先挂载 ESP 并确认 EFI 路径。");
            var name = $"EFI_Backup_{DateTime.Now:yyyyMMdd_HHmmss}";
            var dest = Path.Combine(backupRoot, name);
            CopyDirectory(sourceEfiDir, dest);
            return (true, $"备份完成：{dest}");
        }
        catch (Exception ex)
        {
            return (false, $"备份失败：{ex.Message}");
        }
    }

    private static void CopyDirectory(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var f in Directory.GetFiles(src))
            File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
        foreach (var d in Directory.GetDirectories(src))
            CopyDirectory(d, Path.Combine(dst, Path.GetFileName(d)));
    }

    /// <summary>
    /// 保存时自动迁移：以参考配置为蓝本，补齐当前 config 缺失的键（不覆盖已有值）。
    /// 对应原版"保存即迁移到最新规格"。
    /// </summary>
    public static int Migrate(PlistDocument doc, PlistDocument reference)
    {
        if (doc?.Root is null || reference?.Root is null) return 0;
        return MergeMissing(doc.Root, reference.Root);
    }

    private static int MergeMissing(PlistNode target, PlistNode reference)
    {
        int count = 0;
        foreach (var refChild in reference.Children)
        {
            var existing = target.Children.FirstOrDefault(c => c.Key.Equals(refChild.Key, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                var clone = refChild.Clone();
                target.Children.Add(clone);
                count++;
            }
            else if (existing.Kind == PlistValueKind.Dictionary && refChild.Kind == PlistValueKind.Dictionary)
            {
                count += MergeMissing(existing, refChild);
            }
        }
        return count;
    }
}
