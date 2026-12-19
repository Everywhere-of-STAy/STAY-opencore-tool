using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace OCAT.WinUI.Services;

/// <summary>
/// 应用主题服务（借鉴家族项目 STAY-hackintosh 的 14 套主题体系）。
/// 界面保持原生 WinUI 3：只切换 Light/Dark 与强调色画刷，不覆盖控件模板。
/// </summary>
public static class AppThemeService
{
    public sealed record ThemeInfo(
        string Key, string Label, string Description,
        string Window, string Sidebar, string Accent, string AccentText, bool Dark)
    {
        /// <summary>强调色的 Windows.UI.Color，供设置页主题色块绑定。</summary>
        public Windows.UI.Color AccentColor => Parse(Accent);
        /// <summary>主题侧栏色的画刷，供设置页预览。</summary>
        public SolidColorBrush SidebarBrush => new(Parse(Sidebar));
    }

    // Window/Sidebar 是半透明云母底色与侧栏色的来源，Accent 决定强调色与光晕。
    public static readonly IReadOnlyList<ThemeInfo> Themes = new[]
    {
        new ThemeInfo("system", "跟随系统", "明暗跟随 Windows，强调色用系统蓝", "#FFF3F3F3", "#FFE9E9E9", "#FF2563EB", "#FFFFFFFF", false),
        new ThemeInfo("light", "浅色", "原生浅色 + 经典蓝", "#FFF3F3F3", "#FFE9E9E9", "#FF2563EB", "#FFFFFFFF", false),
        new ThemeInfo("dark", "深色", "原生深色 + 柔和蓝", "#FF202020", "#FF2B2B2B", "#FF5B8CFF", "#FFFFFFFF", true),
        new ThemeInfo("mist", "晨雾蓝", "清爽浅蓝", "#FFF2F6FC", "#FFE6EEFA", "#FF2563EB", "#FFFFFFFF", false),
        new ThemeInfo("sakura", "樱色", "浅粉 + 品红强调", "#FFFDF2F6", "#FFF9E4ED", "#FFC2185B", "#FFFFFFFF", false),
        new ThemeInfo("matcha", "抹茶绿", "米白 + 森绿，护眼", "#FFF3F7EE", "#FFE4EEDD", "#FF357A43", "#FFFFFFFF", false),
        new ThemeInfo("cream", "奶油黄", "暖白 + 琥珀金", "#FFFFF8E9", "#FFF4E6C4", "#FFB45309", "#FFFFFFFF", false),
        new ThemeInfo("mint", "薄荷青", "浅青 + 青绿", "#FFEFFAF8", "#FFDFF4F0", "#FF0F766E", "#FFFFFFFF", false),
        new ThemeInfo("violet", "紫罗兰", "淡紫 + 深紫", "#FFF5F1FF", "#FFEAE2FA", "#FF6D28D9", "#FFFFFFFF", false),
        new ThemeInfo("coral", "珊瑚橙", "暖白 + 活力橙", "#FFFFF5F0", "#FFFBE9DF", "#FFEA580C", "#FFFFFFFF", false),
        new ThemeInfo("ocean", "深海蓝", "深蓝灰 + 亮蓝", "#FF111827", "#FF1B2433", "#FF3B82F6", "#FFFFFFFF", true),
        new ThemeInfo("nebula", "星云紫", "紫黑 + 淡紫", "#FF17122B", "#FF221A3D", "#FFA78BFA", "#FFFFFFFF", true),
        new ThemeInfo("forest", "松林绿", "墨绿 + 鲜绿", "#FF0F1B16", "#FF17271F", "#FF34D399", "#FFFFFFFF", true),
        new ThemeInfo("graphite", "石墨灰", "中性深灰 + 银蓝", "#FF18191C", "#FF222327", "#FF94A3B8", "#FFFFFFFF", true),
    };

    private static readonly ThemeInfo SystemLight = Themes[1];
    private static readonly ThemeInfo SystemDark = Themes[2];

    public static string CurrentKey { get; private set; } = "system";

    public static ThemeInfo GetEffectiveTheme()
    {
        var selected = Themes.FirstOrDefault(t => t.Key == CurrentKey) ?? Themes[0];
        return selected.Key == "system" ? (SystemUsesLightTheme() ? SystemLight : SystemDark) : selected;
    }

    /// <summary>应用主题到窗口根节点与强调色画刷。</summary>
    public static void Apply(string key, FrameworkElement? root)
    {
        var selected = Themes.FirstOrDefault(t => t.Key == key) ?? Themes[0];
        CurrentKey = selected.Key;
        var effective = selected.Key == "system"
            ? (SystemUsesLightTheme() ? SystemLight : SystemDark)
            : selected;

        // unpackaged 应用里 Application.RequestedTheme 会抛 COMException，设在窗口根节点。
        if (root is not null)
        {
            try { root.RequestedTheme = effective.Dark ? ElementTheme.Dark : ElementTheme.Light; }
            catch { /* 忽略 */ }
        }

        ApplyAccent(effective);
        ApplyBackdrop(effective);

        // 同步原生标题栏明暗：浅色主题必须让 DWM 切回浅色，
        // 否则窗口系统区仍是深色，看起来"亮色主题变黑"。
        (App.MainWindowInstance as MainWindow)?.ApplyWindowBorderColor(effective);
    }

    private static void ApplyAccent(ThemeInfo theme)
    {
        var res = Application.Current.Resources;
        var accent = Parse(theme.Accent);
        var onAccent = Parse(theme.AccentText);

        SetColor(res, "SystemAccentColor", accent);
        SetColor(res, "SystemAccentColorLight1", Shift(theme.Accent, 0.20f));
        SetColor(res, "SystemAccentColorLight2", Shift(theme.Accent, 0.40f));
        SetColor(res, "SystemAccentColorLight3", Shift(theme.Accent, 0.60f));
        SetColor(res, "SystemAccentColorDark1", Shift(theme.Accent, -0.12f));
        SetColor(res, "SystemAccentColorDark2", Shift(theme.Accent, -0.24f));
        SetColor(res, "SystemAccentColorDark3", Shift(theme.Accent, -0.36f));

        SetBrush(res, "AccentFillColorDefaultBrush", accent);
        SetBrush(res, "AccentFillColorSecondaryBrush", Shift(theme.Accent, -0.12f));
        SetBrush(res, "AccentFillColorTertiaryBrush", Shift(theme.Accent, -0.24f));
        SetBrush(res, "AccentFillColorSelectedTextBackgroundBrush", accent);
        SetBrush(res, "AccentStrokeColorDefaultBrush", accent);
        SetBrush(res, "TextOnAccentFillColorPrimaryBrush", onAccent);
        SetBrush(res, "TextOnAccentFillColorSelectedTextBrush", onAccent);
    }

    /// <summary>更新云母底色、侧栏色与两团光晕，让主题色相真正透出（STAY 家族视觉）。</summary>
    private static void ApplyBackdrop(ThemeInfo theme)
    {
        var res = Application.Current.Resources;
        var window = Parse(theme.Window);
        var sidebar = Parse(theme.Sidebar);
        var accent = Parse(theme.Accent);

        var backdrop = Windows.UI.Color.FromArgb(theme.Dark ? (byte)0x30 : (byte)0x18,
            window.R, window.G, window.B);
        var side = Windows.UI.Color.FromArgb(theme.Dark ? (byte)0x70 : (byte)0x66,
            sidebar.R, sidebar.G, sidebar.B);
        var topOpacity = theme.Dark ? (byte)0x70 : (byte)0x50;
        var bottomOpacity = theme.Dark ? (byte)0x52 : (byte)0x3C;
        var top = Windows.UI.Color.FromArgb(topOpacity, accent.R, accent.G, accent.B);
        var bottom = Windows.UI.Color.FromArgb(bottomOpacity, accent.R, accent.G, accent.B);

        SetBrush(res, "StayBackdropBrush", backdrop);
        SetBrush(res, "StaySidebarBrush", side);
        SetGradientStart(res, "StayGlowTopBrush", top);
        SetGradientStart(res, "StayGlowBottomBrush", bottom);
    }

    private static void SetGradientStart(ResourceDictionary res, string key, Windows.UI.Color color)
    {
        try
        {
            if (res.TryGetValue(key, out var value) && value is RadialGradientBrush grad
                && grad.GradientStops.Count > 0)
            {
                grad.GradientStops[0].Color = color;
                var last = grad.GradientStops[grad.GradientStops.Count - 1];
                last.Color = Windows.UI.Color.FromArgb(0, color.R, color.G, color.B);
                return;
            }
        }
        catch { }
    }

    /// <summary>启动时从设置文件读取主题并应用（不依赖 UI 页注册 provider）。</summary>
    public static void ApplySavedTheme(FrameworkElement? root)
    {
        var key = SettingsStore.GetString("ThemeKey") ?? "system";
        Apply(key, root);
    }

    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return true; }
    }

    private static void SetColor(ResourceDictionary res, string key, Windows.UI.Color color)
    {
        try { res[key] = color; } catch { /* 忽略 */ }
    }

    private static void SetBrush(ResourceDictionary res, string key, Windows.UI.Color color)
    {
        try
        {
            if (res.TryGetValue(key, out var value) && value is SolidColorBrush existing)
            {
                existing.Color = color;
                return;
            }
            res[key] = new SolidColorBrush(color);
        }
        catch { /* 忽略 */ }
    }

    private static Windows.UI.Color Shift(string hex, float amount)
    {
        var c = Parse(hex);
        byte Mix(byte ch)
        {
            var v = amount >= 0 ? ch + (255 - ch) * amount : ch * (1 + amount);
            return (byte)Math.Clamp((int)Math.Round(v), 0, 255);
        }
        return Windows.UI.Color.FromArgb(c.A, Mix(c.R), Mix(c.G), Mix(c.B));
    }

    private static Windows.UI.Color Parse(string hex)
    {
        try
        {
            hex = hex.Trim().TrimStart('#');
            if (hex.Length == 6) hex = "FF" + hex;
            if (hex.Length != 8) return Windows.UI.Color.FromArgb(255, 37, 99, 235);
            return Windows.UI.Color.FromArgb(
                Convert.ToByte(hex[0..2], 16), Convert.ToByte(hex[2..4], 16),
                Convert.ToByte(hex[4..6], 16), Convert.ToByte(hex[6..8], 16));
        }
        catch { return Windows.UI.Color.FromArgb(255, 37, 99, 235); }
    }
}
