using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public sealed record ThemePalette(
    AppTheme ResolvedTheme,
    bool IsLight,
    string SurfaceHex,
    string SidebarHex,
    string CardHex,
    string InnerCardHex,
    string BorderHex,
    string AccentHex,
    string AccentHoverHex,
    string AccentForegroundHex,
    string SecondaryAccentHex,
    string TextHex,
    string MutedTextHex,
    string BannerBgHex,
    string GraphBgHex,
    string GraphGridHex,
    string GraphAreaHex,
    string GraphTooltipBgHex
);

/// <summary>
/// Pure, unit-testable theme palette catalog for all 7 WoofDisplayHub themes:
/// Lemon &amp; Violet (default), Dark, Light, System (resolved via Windows AppsUseLightTheme),
/// AMOLED, Midnight, and Woof Cyber.
/// </summary>
public static class ThemePaletteResolver
{
    public static AppTheme ResolveEffectiveTheme(AppTheme requested, bool systemUsesLightTheme) =>
        requested == AppTheme.System
            ? (systemUsesLightTheme ? AppTheme.Light : AppTheme.Dark)
            : requested;

    public static ThemePalette GetPalette(AppTheme requested, bool systemUsesLightTheme = false)
    {
        var effective = ResolveEffectiveTheme(requested, systemUsesLightTheme);
        return effective switch
        {
            AppTheme.LemonViolet => new ThemePalette(
                ResolvedTheme: AppTheme.LemonViolet,
                IsLight: false,
                SurfaceHex: "#120E1B",
                SidebarHex: "#161022",
                CardHex: "#1C152B",
                InnerCardHex: "#241B38",
                BorderHex: "#3A2C59",
                AccentHex: "#F4F738",
                AccentHoverHex: "#FFE838",
                AccentForegroundHex: "#120E1B",
                SecondaryAccentHex: "#9D4EDD",
                TextHex: "#F7F5FF",
                MutedTextHex: "#B6ACD0",
                BannerBgHex: "#241B38",
                GraphBgHex: "#120E1B",
                GraphGridHex: "#3D9D4EDD",
                GraphAreaHex: "#2E9D4EDD",
                GraphTooltipBgHex: "#EE1C152B"),

            AppTheme.Light => new ThemePalette(
                ResolvedTheme: AppTheme.Light,
                IsLight: true,
                SurfaceHex: "#F4F6FA",
                SidebarHex: "#EAEFF6",
                CardHex: "#FFFFFF",
                InnerCardHex: "#F1F5F9",
                BorderHex: "#CBD5E1",
                AccentHex: "#0284C7",
                AccentHoverHex: "#0369A1",
                AccentForegroundHex: "#FFFFFF",
                SecondaryAccentHex: "#7C3AED",
                TextHex: "#0F172A",
                MutedTextHex: "#475569",
                BannerBgHex: "#E0F2FE",
                GraphBgHex: "#F8FAFC",
                GraphGridHex: "#330F172A",
                GraphAreaHex: "#330284C7",
                GraphTooltipBgHex: "#EEFFFFFF"),

            AppTheme.Amoled => new ThemePalette(
                ResolvedTheme: AppTheme.Amoled,
                IsLight: false,
                SurfaceHex: "#000000",
                SidebarHex: "#050505",
                CardHex: "#0A0A0A",
                InnerCardHex: "#121212",
                BorderHex: "#242424",
                AccentHex: "#00E5FF",
                AccentHoverHex: "#38ECFF",
                AccentForegroundHex: "#081018",
                SecondaryAccentHex: "#A855F7",
                TextHex: "#FFFFFF",
                MutedTextHex: "#9CA3AF",
                BannerBgHex: "#071E26",
                GraphBgHex: "#000000",
                GraphGridHex: "#2AFFFFFF",
                GraphAreaHex: "#3300E5FF",
                GraphTooltipBgHex: "#E60A0A0A"),

            AppTheme.Midnight => new ThemePalette(
                ResolvedTheme: AppTheme.Midnight,
                IsLight: false,
                SurfaceHex: "#0E1628",
                SidebarHex: "#0A101E",
                CardHex: "#15213B",
                InnerCardHex: "#1C2B4B",
                BorderHex: "#2C3E63",
                AccentHex: "#58A6FF",
                AccentHoverHex: "#79B8FF",
                AccentForegroundHex: "#0A101E",
                SecondaryAccentHex: "#88C0D0",
                TextHex: "#ECEFF4",
                MutedTextHex: "#94A7C7",
                BannerBgHex: "#13294B",
                GraphBgHex: "#0B1221",
                GraphGridHex: "#2B88C0D0",
                GraphAreaHex: "#3658A6FF",
                GraphTooltipBgHex: "#E615213B"),

            AppTheme.WoofCyber => new ThemePalette(
                ResolvedTheme: AppTheme.WoofCyber,
                IsLight: false,
                SurfaceHex: "#0B0A14",
                SidebarHex: "#080710",
                CardHex: "#141225",
                InnerCardHex: "#1B1833",
                BorderHex: "#3A2358",
                AccentHex: "#00E5FF",
                AccentHoverHex: "#42EEFF",
                AccentForegroundHex: "#0B0A14",
                SecondaryAccentHex: "#FF2E97",
                TextHex: "#F8FAFC",
                MutedTextHex: "#A8A2C6",
                BannerBgHex: "#231036",
                GraphBgHex: "#090812",
                GraphGridHex: "#2E00E5FF",
                GraphAreaHex: "#36FF2E97",
                GraphTooltipBgHex: "#EA19132E"),

            _ => new ThemePalette(
                ResolvedTheme: AppTheme.Dark,
                IsLight: false,
                SurfaceHex: "#141821",
                SidebarHex: "#10141D",
                CardHex: "#1B212E",
                InnerCardHex: "#131823",
                BorderHex: "#2A3347",
                AccentHex: "#00D4FF",
                AccentHoverHex: "#38DFFF",
                AccentForegroundHex: "#0B111A",
                SecondaryAccentHex: "#7C3AED",
                TextHex: "#FFFFFF",
                MutedTextHex: "#8E9BAE",
                BannerBgHex: "#0E293D",
                GraphBgHex: "#0E131C",
                GraphGridHex: "#23FFFFFF",
                GraphAreaHex: "#2D00D4FF",
                GraphTooltipBgHex: "#DC151D2B")
        };
    }

    /// <summary>
    /// Resolves the Windows application chrome palette for the requested <see cref="AppColorMode"/>.
    /// <see cref="AppColorMode.WoofOriginal"/> always preserves the iconic WOOF purple/lemon design.
    /// <see cref="AppColorMode.FollowLcdTheme"/> adapts app panels, borders, buttons, and menus to the active LCD theme.
    /// </summary>
    public static ThemePalette GetPaletteForAppColorMode(
        AppColorMode colorMode,
        LcdThemeStyle lcdTheme,
        string? userAccentHex = null)
    {
        if (colorMode != AppColorMode.FollowLcdTheme)
            return GetPalette(AppTheme.LemonViolet);

        return lcdTheme switch
        {
            LcdThemeStyle.CleanModern => BuildCleanFollowPalette(userAccentHex),

            LcdThemeStyle.CyberpunkSynthwave => new ThemePalette(
                ResolvedTheme: AppTheme.WoofCyber,
                IsLight: false,
                SurfaceHex: "#0D071B",
                SidebarHex: "#110924",
                CardHex: "#190F30",
                InnerCardHex: "#241645",
                BorderHex: "#62257A",
                AccentHex: "#00F0FF",
                AccentHoverHex: "#4CF6FF",
                AccentForegroundHex: "#0B0617",
                SecondaryAccentHex: "#FF2A85",
                TextHex: "#F8F7FF",
                MutedTextHex: "#C7B6E8",
                BannerBgHex: "#291248",
                GraphBgHex: "#0B0616",
                GraphGridHex: "#3000F0FF",
                GraphAreaHex: "#38FF2A85",
                GraphTooltipBgHex: "#EE190F30"),

            LcdThemeStyle.AncientRome => new ThemePalette(
                ResolvedTheme: AppTheme.Dark,
                IsLight: false,
                SurfaceHex: "#171310",
                SidebarHex: "#1E1813",
                CardHex: "#27201A",
                InnerCardHex: "#342A21",
                BorderHex: "#8D7035",
                AccentHex: "#E6BD5A",
                AccentHoverHex: "#F2CE74",
                AccentForegroundHex: "#171310",
                SecondaryAccentHex: "#C93838",
                TextHex: "#FAF2DF",
                MutedTextHex: "#C7B99D",
                BannerBgHex: "#342419",
                GraphBgHex: "#14100D",
                GraphGridHex: "#33E6BD5A",
                GraphAreaHex: "#38C93838",
                GraphTooltipBgHex: "#EE27201A"),

            LcdThemeStyle.Western => new ThemePalette(
                ResolvedTheme: AppTheme.Dark,
                IsLight: false,
                SurfaceHex: "#1A120B",
                SidebarHex: "#22160D",
                CardHex: "#2C1D11",
                InnerCardHex: "#3A2717",
                BorderHex: "#8B5A2B",
                AccentHex: "#E8A84C",
                AccentHoverHex: "#F5BE6B",
                AccentForegroundHex: "#1A120B",
                SecondaryAccentHex: "#D95F38",
                TextHex: "#FBF0D9",
                MutedTextHex: "#CBB38E",
                BannerBgHex: "#3B2414",
                GraphBgHex: "#160F09",
                GraphGridHex: "#33E8A84C",
                GraphAreaHex: "#38D95F38",
                GraphTooltipBgHex: "#EE2C1D11"),

            LcdThemeStyle.ComicBook => new ThemePalette(
                ResolvedTheme: AppTheme.Dark,
                IsLight: false,
                SurfaceHex: "#141224",
                SidebarHex: "#100E1D",
                CardHex: "#1F1B36",
                InnerCardHex: "#2B254A",
                BorderHex: "#E63946",
                AccentHex: "#FFE500",
                AccentHoverHex: "#FFF04D",
                AccentForegroundHex: "#0B0B10",
                SecondaryAccentHex: "#00D4FF",
                TextHex: "#FFFFFF",
                MutedTextHex: "#C8C2E6",
                BannerBgHex: "#2F1938",
                GraphBgHex: "#110F1F",
                GraphGridHex: "#3300D4FF",
                GraphAreaHex: "#38FFE500",
                GraphTooltipBgHex: "#EE1F1B36"),

            LcdThemeStyle.Pompompurin => new ThemePalette(
                ResolvedTheme: AppTheme.Light,
                IsLight: true,
                SurfaceHex: "#FFF6DC",
                SidebarHex: "#FFEFBF",
                CardHex: "#FFFFFF",
                InnerCardHex: "#FFF9E8",
                BorderHex: "#E2BE82",
                AccentHex: "#F2B63D",
                AccentHoverHex: "#F7C863",
                AccentForegroundHex: "#3D240E",
                SecondaryAccentHex: "#F08AA8",
                TextHex: "#4A2E14",
                MutedTextHex: "#7E5B3A",
                BannerBgHex: "#FFEBC2",
                GraphBgHex: "#FFFDF5",
                GraphGridHex: "#388C5E35",
                GraphAreaHex: "#44F2B63D",
                GraphTooltipBgHex: "#F2FFFFFF"),

            LcdThemeStyle.Retro8Bit => new ThemePalette(
                ResolvedTheme: AppTheme.Dark,
                IsLight: false,
                SurfaceHex: "#0B0E1E",
                SidebarHex: "#080A16",
                CardHex: "#121730",
                InnerCardHex: "#1B2246",
                BorderHex: "#3E56A8",
                AccentHex: "#5DFC62",
                AccentHoverHex: "#87FF8B",
                AccentForegroundHex: "#0B0E1E",
                SecondaryAccentHex: "#FFDF3B",
                TextHex: "#F2F6FF",
                MutedTextHex: "#9BAAD6",
                BannerBgHex: "#16244A",
                GraphBgHex: "#080B18",
                GraphGridHex: "#335DFC62",
                GraphAreaHex: "#365DFC62",
                GraphTooltipBgHex: "#EE121730"),

            _ => GetPalette(AppTheme.LemonViolet)
        };
    }

    private static ThemePalette BuildCleanFollowPalette(string? userAccentHex)
    {
        var basePalette = GetPalette(AppTheme.LemonViolet);
        if (string.IsNullOrWhiteSpace(userAccentHex)
            || !SkiaSharp.SKColor.TryParse(userAccentHex.Trim(), out var accent))
        {
            return basePalette;
        }

        string accentHex = $"#{accent.Red:X2}{accent.Green:X2}{accent.Blue:X2}";
        var hover = new SkiaSharp.SKColor(
            (byte)Math.Min(255, accent.Red + 20),
            (byte)Math.Min(255, accent.Green + 20),
            (byte)Math.Min(255, accent.Blue + 20));
        string hoverHex = $"#{hover.Red:X2}{hover.Green:X2}{hover.Blue:X2}";

        double luminance = (0.299 * accent.Red + 0.587 * accent.Green + 0.114 * accent.Blue) / 255.0;
        string fgHex = luminance >= 0.55 ? "#120E1B" : "#FFFFFF";

        return basePalette with
        {
            AccentHex = accentHex,
            AccentHoverHex = hoverHex,
            AccentForegroundHex = fgHex
        };
    }
}
