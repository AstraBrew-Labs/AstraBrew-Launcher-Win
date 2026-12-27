using Microsoft.Win32;

namespace AstraBrewUpdater;

/// <summary>窗口配色。值都是 0xRRGGBB，画之前再转 GDI 的 COLORREF。</summary>
internal readonly record struct ThemeColors(
    uint WindowBg,
    uint TextPrimary,
    uint TextSecondary,
    uint Accent,
    uint Track,
    uint Danger,
    uint Separator)
{
    public bool Dark { get; init; }

    public double Scale { get; init; }
}

/// <summary>
/// 与启动器一致的取色与缩放。
///
/// 数据来源只有两处：<c>settings.toml</c> 的 <c>[ui]</c> 段，以及系统的
/// <c>AppsUseLightTheme</c>（只有 <c>theme = "system"</c> 时才需要问）。
/// 启动器自己是交给 WinUI 的 <c>ElementTheme.Default</c> 去解析的，这里没法复用，
/// 所以直接读注册表——这也是「纯系统 API」的一部分。
/// </summary>
internal static class Theme
{
    public static ThemeColors Load(string? root)
    {
        MiniToml toml = MiniToml.LoadDefault(root);

        string theme = (toml.String("ui", "theme") ?? "system").ToLowerInvariant();

        bool dark = theme switch
        {
            "dark" => true,
            "light" => false,
            _ => IsSystemDark(),
        };

        double scale = Math.Clamp(toml.Number("ui", "scale") ?? 1.0, 0.9, 1.4);

        return dark
            ? new ThemeColors(
                WindowBg: 0x202020,
                TextPrimary: 0xFFFFFF,

                // WinUI 的次文字是 #C5FFFFFF（带 alpha，叠在深色底上≈#C8C8C8）；
                // 这里存的是不含 alpha 的 RGB，所以先算成实色
                TextSecondary: 0xC8C8C8,
                Accent: 0x4CC2FF,
                Track: 0x2E2E33,
                Danger: 0xFF99A4,
                Separator: 0x2E2E33)
            {
                Dark = true,
                Scale = scale,
            }
            : new ThemeColors(
                WindowBg: 0xF3F3F3,
                TextPrimary: 0x1F2328,
                TextSecondary: 0x57606A,
                Accent: 0x2B88D8,
                Track: 0xEBEFF3,
                Danger: 0xD13438,
                Separator: 0xE1E5EA)
            {
                Dark = false,
                Scale = scale,
            };
    }

    private static bool IsSystemDark()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");

            // 0 = 深色；读不到按浅色处理（Win10 默认）
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>0xRRGGBB → GDI 的 COLORREF（0x00BBGGRR）。</summary>
    public static uint ToColorRef(uint rgb) =>
        (uint)(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF));
}
