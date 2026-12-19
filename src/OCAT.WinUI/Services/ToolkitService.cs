using System.Text;
using OCAT.WinUI.Models;

namespace OCAT.WinUI.Services;

/// <summary>ASCII ↔ HEX 转换器（原 dlgmisc）。</summary>
public static class HexConverter
{
    public static string AsciiToHex(string input, bool uppercase = true)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        var hex = Convert.ToHexString(bytes);
        return uppercase ? hex : hex.ToLowerInvariant();
    }

    /// <summary>剔除分隔符与 0x 前缀，只保留十六进制数字。</summary>
    private static string CleanHex(string input)
    {
        // 先去掉每个 0x/0X 前缀，否则 "0xFF" 的 "0" 会被当成有效数字，变成 "0FF"→补零→"00FF"。
        var withoutPrefix = System.Text.RegularExpressions.Regex.Replace(input, @"0[xX]", "");
        return new string(withoutPrefix.Where(Uri.IsHexDigit).ToArray());
    }

    /// <summary>把 HEX 字符串（可含空格/逗号/0x）转成可读 ASCII，不可打印显示为点。</summary>
    public static string HexToAscii(string input)
    {
        var cleaned = CleanHex(input);
        if (cleaned.Length == 0) return string.Empty;
        if (cleaned.Length % 2 != 0) cleaned = "0" + cleaned;
        var sb = new StringBuilder();
        for (int i = 0; i < cleaned.Length; i += 2)
        {
            byte b = Convert.ToByte(cleaned.Substring(i, 2), 16);
            sb.Append(b >= 32 && b <= 126 ? (char)b : '.');
        }
        return sb.ToString();
    }

    public static string HexToBytes(string input)
    {
        var cleaned = CleanHex(input);
        if (cleaned.Length % 2 != 0) cleaned = "0" + cleaned;
        var bytes = new byte[cleaned.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = Convert.ToByte(cleaned.Substring(i * 2, 2), 16);
        return string.Join(" ", bytes.Select(b => b.ToString("X2")));
    }
}

/// <summary>DisplayLevel / ScanPolicy 位标志定义。</summary>
public sealed class BitFlag
{
    public string Name { get; init; } = string.Empty;
    public uint Bit { get; init; }
    public string Description { get; init; } = string.Empty;
}

/// <summary>参数编辑服务（原 dlgParameters）。</summary>
public static class ParameterService
{
    public static readonly BitFlag[] DisplayLevels =
    {
        new() { Name = "DEBUG_INIT", Bit = 0x00000001, Description = "初始阶段" },
        new() { Name = "DEBUG_PAGE", Bit = 0x00000002, Description = "分页" },
        new() { Name = "DEBUG_BLKIO", Bit = 0x00000004, Description = "块设备 I/O" },
        new() { Name = "DEBUG_WARN", Bit = 0x00000008, Description = "警告" },
        new() { Name = "DEBUG_INFO", Bit = 0x00000010, Description = "信息" },
        new() { Name = "DEBUG_NET", Bit = 0x00000020, Description = "网络" },
        new() { Name = "DEBUG_LOAD", Bit = 0x00000040, Description = "加载" },
        new() { Name = "DEBUG_DISPATCH", Bit = 0x00000080, Description = "调度" },
        new() { Name = "DEBUG_UNDI", Bit = 0x00000100, Description = "UNDI" },
        new() { Name = "DEBUG_FS", Bit = 0x00000200, Description = "文件系统" },
        new() { Name = "DEBUG_VARIABLE", Bit = 0x00000400, Description = "变量" },
        new() { Name = "DEBUG_LOADFILE", Bit = 0x00000800, Description = "加载文件" },
        new() { Name = "DEBUG_POOL", Bit = 0x00001000, Description = "内存池" },
        new() { Name = "DEBUG_BM", Bit = 0x00002000, Description = "启动管理器" },
        new() { Name = "DEBUG_EVENT", Bit = 0x00004000, Description = "事件" },
        new() { Name = "DEBUG_ERROR", Bit = 0x00008000, Description = "错误" },
        new() { Name = "DEBUG_VERBOSE", Bit = 0x00400000, Description = "详细" },
        new() { Name = "DEBUG_CACHE", Bit = 0x00800000, Description = "缓存" },
        new() { Name = "DEBUG_GCD", Bit = 0x01000000, Description = "GCD" },
    };

    public static readonly BitFlag[] ScanPolicy =
    {
        new() { Name = "OC_SCAN_FILE_SYSTEM_LOCK", Bit = 0x00000001, Description = "仅扫描支持的文件系统" },
        new() { Name = "OC_SCAN_DEVICE_LOCK", Bit = 0x00000002, Description = "仅扫描支持总线的设备" },
        new() { Name = "OC_SCAN_ALLOW_FS_APFS", Bit = 0x00000100, Description = "允许 APFS" },
        new() { Name = "OC_SCAN_ALLOW_FS_HFS", Bit = 0x00000200, Description = "允许 HFS+" },
        new() { Name = "OC_SCAN_ALLOW_FS_ESP", Bit = 0x00000400, Description = "允许 ESP" },
        new() { Name = "OC_SCAN_ALLOW_DEVICE_SATA", Bit = 0x00010000, Description = "允许 SATA" },
        new() { Name = "OC_SCAN_ALLOW_DEVICE_SASEX", Bit = 0x00020000, Description = "允许 SAS/Express" },
        new() { Name = "OC_SCAN_ALLOW_DEVICE_NVME", Bit = 0x00080000, Description = "允许 NVMe" },
        new() { Name = "OC_SCAN_ALLOW_DEVICE_USB", Bit = 0x00400000, Description = "允许 USB" },
    };

    public static uint ParseValue(string? scalar)
    {
        if (string.IsNullOrWhiteSpace(scalar)) return 0;
        var s = scalar.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(s[2..], System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : 0;
        return uint.TryParse(s, out var d) ? d : 0;
    }

    public static string ToHex(uint value) => $"0x{value:X8}";
}

/// <summary>新键字段定义（原 dlgnewkeyfield）。</summary>
public sealed class NewKeyRequest
{
    public string KeyName { get; set; } = string.Empty;
    public string KeyType { get; set; } = "string";
    public string Value { get; set; } = string.Empty;
}

/// <summary>把新键请求转为 PlistNode。</summary>
public static class NewKeyService
{
    public static PlistNode Create(NewKeyRequest req)
    {
        var kind = req.KeyType.ToLowerInvariant() switch
        {
            "integer" => PlistValueKind.Integer,
            "data" => PlistValueKind.Data,
            "bool" or "boolean" or "true" or "false" => PlistValueKind.Boolean,
            "real" => PlistValueKind.Real,
            "date" => PlistValueKind.Date,
            "array" => PlistValueKind.Array,
            "dict" or "dictionary" => PlistValueKind.Dictionary,
            _ => PlistValueKind.String
        };
        var scalar = req.Value;
        if (kind == PlistValueKind.Boolean)
            scalar = req.KeyType.Equals("true", StringComparison.OrdinalIgnoreCase) || req.Value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
        return new PlistNode { Key = req.KeyName, Kind = kind, Scalar = scalar };
    }
}
