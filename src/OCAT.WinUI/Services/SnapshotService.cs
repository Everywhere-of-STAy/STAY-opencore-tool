using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>一份配置快照的元信息。</summary>
public sealed class SnapshotInfo
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName => Path.GetFileName(FilePath);
    public string CreatedText { get; init; } = string.Empty;
    public string SizeText { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; }
}

/// <summary>
/// 配置快照时间线（新功能）：每次保存自动留一份带时间戳的 plist 副本，
/// 按原配置文件名分目录存到 %LOCALAPPDATA%\STAY-OC\snapshots\，最多保留 20 份。
/// 改崩了可以从任意快照一键回滚——原版只留一个 oldConfig.plist，覆盖一次就没了。
/// </summary>
public static class SnapshotService
{
    private const int MaxSnapshots = 20;
    private static string RootDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STAY-OC", "snapshots");

    private static string DirFor(string sourcePath)
    {
        var full = Path.GetFullPath(sourcePath);
        var name = Path.GetFileNameWithoutExtension(full);
        if (string.IsNullOrWhiteSpace(name)) name = "config";
        // 去掉文件名里的非法路径字符
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        // 仅按文件名分目录时，两块 ESP 上的同名 config.plist 会共用同一份快照，
        // 回滚时可能把另一块盘的快照恢复到当前盘。用完整路径的短哈希区分来源。
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(full)))[..8].ToLowerInvariant();
        var dir = Path.Combine(RootDir, name + "-" + hash);
        // 一次性迁移旧版按纯文件名存放的快照，避免老用户升级后看不到历史时间线
        var legacy = Path.Combine(RootDir, name);
        if (!Directory.Exists(dir) && Directory.Exists(legacy))
        {
            try
            {
                Directory.CreateDirectory(dir);
                foreach (var f in Directory.GetFiles(legacy, "*.plist"))
                    System.IO.File.Move(f, Path.Combine(dir, Path.GetFileName(f)), true);
                Directory.Delete(legacy);
            }
            catch { /* 迁移失败不阻断新目录使用 */ }
        }
        return dir;
    }

    /// <summary>保存前为当前磁盘上的配置留档。返回快照路径，失败返回 null。</summary>
    public static string? CreateSnapshot(string sourcePath)
    {
        if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath)) return null;
        try
        {
            var dir = DirFor(sourcePath);
            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var dest = Path.Combine(dir, $"{stamp}.plist");
            // 同一秒内重复保存时加序号避免覆盖
            int n = 1;
            while (File.Exists(dest))
                dest = Path.Combine(dir, $"{stamp}-{n++}.plist");
            File.Copy(sourcePath, dest, true);
            Prune(dir);
            return dest;
        }
        catch { return null; }
    }

    /// <summary>列出某配置的所有快照（最新在前）。</summary>
    public static List<SnapshotInfo> ListSnapshots(string sourcePath)
    {
        var result = new List<SnapshotInfo>();
        if (string.IsNullOrEmpty(sourcePath)) return result;
        try
        {
            var dir = DirFor(sourcePath);
            if (!Directory.Exists(dir)) return result;
            foreach (var f in Directory.GetFiles(dir, "*.plist"))
            {
                var fi = new FileInfo(f);
                result.Add(new SnapshotInfo
                {
                    FilePath = f,
                    CreatedAt = fi.CreationTime,
                    CreatedText = fi.CreationTime.ToString("yyyy-MM-dd HH:mm:ss"),
                    SizeText = fi.Length < 1024
                        ? $"{fi.Length} B"
                        : $"{fi.Length / 1024.0:F1} KB"
                });
            }
        }
        catch { /* 目录不可读时返回空 */ }
        return result.OrderByDescending(s => s.CreatedAt).ToList();
    }

    /// <summary>载入快照内容为文档（不改动原文件）。</summary>
    public static PlistDocument? LoadSnapshot(string snapshotPath)
    {
        try
        {
            if (!File.Exists(snapshotPath)) return null;
            return PlistService.LoadFromFile(snapshotPath);
        }
        catch { return null; }
    }

    /// <summary>把快照恢复到原配置路径（覆盖前先留一份当前档，可反悔）。</summary>
    public static bool RestoreTo(string snapshotPath, string targetPath)
    {
        try
        {
            if (!File.Exists(snapshotPath)) return false;
            var targetDir = Path.GetDirectoryName(targetPath);
            if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir)) return false;
            // 回滚是破坏性操作：先把"回滚前的当前配置"留一份快照，
            // 这样回滚错了还能再回滚回来（时间线闭环）。留档失败不阻断回滚。
            if (File.Exists(targetPath)) CreateSnapshot(targetPath);
            File.Copy(snapshotPath, targetPath, true);
            return true;
        }
        catch { return false; }
    }

    public static bool Delete(string snapshotPath)
    {
        try { if (File.Exists(snapshotPath)) { File.Delete(snapshotPath); return true; } }
        catch { /* 忽略 */ }
        return false;
    }

    public static void OpenFolder(string sourcePath)
    {
        var dir = DirFor(sourcePath);
        if (Directory.Exists(dir)) FilePickerService.OpenFolder(dir);
    }

    /// <summary>只保留最近 MaxSnapshots 份，删除更旧的。</summary>
    private static void Prune(string dir)
    {
        try
        {
            var files = Directory.GetFiles(dir, "*.plist")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.CreationTime)
                .Skip(MaxSnapshots);
            foreach (var f in files) f.Delete();
        }
        catch { /* 清理失败不阻断快照 */ }
    }
}
