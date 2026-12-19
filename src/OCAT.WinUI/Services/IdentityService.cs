using System.Security.Cryptography;
using System.Text;

namespace OCAT.WinUI.Services;

/// <summary>
/// 身份信息生成服务（原版依赖 macserial / ocpasswordgen 外部工具）。
/// 纯 C# 重写：序列号、MLB、UUID、ROM、FileVault 密码哈希与盐。
/// </summary>
public static class IdentityService
{
    /// <summary>生成 UUID（对应 SystemUUID）。</summary>
    public static string GenerateUuid() => Guid.NewGuid().ToString("D").ToUpperInvariant();

    /// <summary>生成 ROM（6 字节 MAC 风格十六进制）。</summary>
    public static string GenerateRom()
    {
        var bytes = new byte[6];
        RandomNumberGenerator.Fill(bytes);
        // 设置本地管理位(bit1=1) 且 清除组播位(bit0=0) 以保证是合法单播地址。
        // 注意运算优先级：& 高于 |，必须加括号，否则变成 bytes[0] | (0x02 & 0xFE)=bytes[0]|0x02，
        // 约 50% 概率留下 bit0=1 的组播地址（非法 ROM）。
        bytes[0] = (byte)((bytes[0] | 0x02) & 0xFE);
        return Convert.ToHexString(bytes);
    }

    /// <summary>生成随机十六进制盐（默认 16 字节）。注意：FileVault 用 16 字节 salt + 32 字节 hash。</summary>
    public static string GenerateSalt(int bytes = 16)
    {
        var buf = new byte[bytes];
        RandomNumberGenerator.Fill(buf);
        return Convert.ToHexString(buf).ToLowerInvariant();
    }

    /// <summary>
    /// 生成 OpenCore FileVault 密码哈希。
    /// 原版调用 ocpasswordgen，算法为：salt(16B) + password UTF8 → SHA256 → 转 hex。
    /// 注意：不同 OC 版本算法可能不同，此处为常见实现，仅供生成参考。
    /// </summary>
    public static (string hash, string salt) GeneratePasswordHash(string password)
    {
        var saltBytes = new byte[16];
        RandomNumberGenerator.Fill(saltBytes);
        var passBytes = Encoding.UTF8.GetBytes(password);
        var combined = new byte[saltBytes.Length + passBytes.Length];
        Buffer.BlockCopy(saltBytes, 0, combined, 0, saltBytes.Length);
        Buffer.BlockCopy(passBytes, 0, combined, saltBytes.Length, passBytes.Length);
        var hash = SHA256.HashData(combined);
        return (Convert.ToHexString(hash).ToLowerInvariant(), Convert.ToHexString(saltBytes).ToLowerInvariant());
    }

    /// <summary>
    /// 生成 Mac 序列号（11 位或 13 位格式）。
    /// 注意：这是随机生成的占位序列号，不保证通过 Apple 官方验证，
    /// 仅用于测试/占位。生产环境请使用 macserial 或真实设备序列号。
    /// </summary>
    public static string GenerateSerial(int length = 11)
    {
        if (length != 11 && length != 13) length = 11;
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789";
        var sb = new StringBuilder(length);
        var buf = new byte[length];
        RandomNumberGenerator.Fill(buf);
        for (int i = 0; i < length; i++)
            sb.Append(chars[buf[i] % chars.Length]);
        return sb.ToString();
    }

    /// <summary>生成 MLB（主板序列号，17 位）。</summary>
    public static string GenerateMlb()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ0123456789";
        var sb = new StringBuilder(17);
        var buf = new byte[17];
        RandomNumberGenerator.Fill(buf);
        for (int i = 0; i < 17; i++)
            sb.Append(chars[buf[i] % chars.Length]);
        return sb.ToString();
    }
}
