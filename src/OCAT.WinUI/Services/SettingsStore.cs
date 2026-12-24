using System.Text.Json;

namespace OCAT.WinUI.Services;

/// <summary>
/// 统一设置存储。
///
/// 修复两个历史 bug：
///  1) 旧代码把 stay.settings.json 写进 AppContext.BaseDirectory——单文件版解包到
///     %TEMP%\.net\STAY-opencore-tool\&lt;hash&gt;\，hash 随 exe 变化，重新打包后用户设置全丢。
///  2) 多个模块各用不同序列化方式写同一个文件，互相覆盖字段（如保存偏好把 OcVersion 冲掉）。
///
/// 现在所有设置统一落在 %LOCALAPPDATA%\STAY-OC\stay.settings.json，读写时合并保留其它字段，
/// 并在首次运行时从旧的 BaseDirectory 位置迁移一次（兼容文件夹版老用户）。
/// </summary>
public static class SettingsStore
{
    public static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "STAY-OC", "stay.settings.json");

    private static readonly object _lock = new();

    private static Dictionary<string, object?> ReadAllLocked()
    {
        var data = new Dictionary<string, object?>();
        try
        {
            if (System.IO.File.Exists(Path))
            {
                using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Path));
                foreach (var p in doc.RootElement.EnumerateObject())
                    data[p.Name] = ToObject(p.Value);
            }
        }
        catch { }

        // 首次运行：从旧的 BaseDirectory 位置迁移一次（文件夹版老用户）
        if (data.Count == 0)
        {
            try
            {
                var legacy = System.IO.Path.Combine(AppContext.BaseDirectory, "stay.settings.json");
                if (!string.Equals(legacy, Path, StringComparison.OrdinalIgnoreCase)
                    && System.IO.File.Exists(legacy))
                {
                    using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(legacy));
                    foreach (var p in doc.RootElement.EnumerateObject())
                        data[p.Name] = ToObject(p.Value);
                }
            }
            catch { }
        }
        return data;
    }

    private static object? ToObject(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.TryGetInt64(out var l) ? l : e.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => e.GetRawText()
    };

    private static void WriteAllLocked(Dictionary<string, object?> data)
    {
        var dir = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(dir)) System.IO.Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
        // 原子写：同目录临时文件写完后替换，写入中途异常（磁盘满/权限）不会清空用户现有设置。
        var temp = System.IO.Path.Combine(dir ?? System.IO.Path.GetTempPath(),
            ".stay.settings." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            System.IO.File.WriteAllText(temp, json);
            System.IO.File.Move(temp, Path, true);
        }
        finally
        {
            try { if (System.IO.File.Exists(temp)) System.IO.File.Delete(temp); } catch { }
        }
    }

    public static string? GetString(string key, string? fallback = null)
    {
        lock (_lock)
        {
            var data = ReadAllLocked();
            return data.TryGetValue(key, out var v) && v is string s ? s : fallback;
        }
    }

    public static bool GetBool(string key, bool fallback = false)
    {
        lock (_lock)
        {
            var data = ReadAllLocked();
            if (!data.TryGetValue(key, out var v)) return fallback;
            if (v is bool b) return b;
            if (v is long l) return l != 0;
            return fallback;
        }
    }

    /// <summary>写入/更新若干字段，保留文件中其它模块的设置。</summary>
    public static void Set(params (string Key, object? Value)[] items)
    {
        if (items.Length == 0) return;
        lock (_lock)
        {
            var data = ReadAllLocked();
            foreach (var (key, value) in items) data[key] = value;
            WriteAllLocked(data);
        }
    }
}
