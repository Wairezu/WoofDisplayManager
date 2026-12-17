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
}
