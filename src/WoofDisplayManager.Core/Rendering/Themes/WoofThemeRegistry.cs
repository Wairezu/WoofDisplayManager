using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// Centralized registry for the 7 WOOF Display Hub themes.
/// Clean and Cyberpunk remain unchanged; S.P.Q.R., Western, Comics, Pompompurin, and 8-Bit each define
/// distinct palettes, typography, card framing, custom icons, weather icons, gauges, spectrum bars, and subtle animations.
/// </summary>
public static class WoofThemeRegistry
{
    private static readonly ThemeTypography SansModern = new("Segoe UI", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: false);
    private static readonly ThemeTypography TechCaps = new("Segoe UI", "Consolas", IsMonospace: false, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography MonoTerminal = new("Consolas", "Courier New", IsMonospace: true, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography ClassicalSerif = new("Georgia", "Times New Roman", IsMonospace: false, IsSerif: true, UppercaseLabels: true);
    private static readonly ThemeTypography BoldDisplay = new("Impact", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography SoftCozy = new("Trebuchet MS", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: false);

    private static readonly Dictionary<LcdThemeStyle, ThemeDesignTokens> Registry = new()
    {
        // 1. Clean — Minimal & crisp Lemon & Violet (UNTOUCHED)
        [LcdThemeStyle.CleanModern] = new ThemeDesignTokens(
            Style: LcdThemeStyle.CleanModern,
            DisplayNameIt: "Clean",
            DisplayNameEn: "Clean",
            Background: new SKColor(0x12, 0x0E, 0x1B),
            BackgroundAlt: new SKColor(0x18, 0x12, 0x26),
            CardBackground: new SKColor(0x1C, 0x15, 0x2B),
            CardBorder: new SKColor(0x3A, 0x2C, 0x59),
            TrackColor: new SKColor(0x2B, 0x1F, 0x44),
            PrimaryAccent: new SKColor(0xF4, 0xF7, 0x38),
            SecondaryAccent: new SKColor(0xB5, 0x6B, 0xFF),
            TextPrimary: new SKColor(0xF7, 0xF5, 0xFF),
            TextMuted: new SKColor(0xB6, 0xAC, 0xD0),
            BadgeForeground: new SKColor(0x12, 0x0E, 0x1B),
            EqStart: new SKColor(0xB5, 0x6B, 0xFF),
            EqEnd: new SKColor(0xF4, 0xF7, 0x38),
            GlowColor: new SKColor(0xF4, 0xF7, 0x38),
            CornerRadius: 10f,
            BorderWidth: 1.2f,
            Typography: SansModern,
            FrameStyle: LcdCardFrameStyle.Rounded,
            BackdropMotif: LcdBackdropMotif.Clean,
            GaugeStyle: ThemeGaugeStyle.CleanSmoothArc,
            SpectrumStyle: ThemeSpectrumStyle.SmoothRoundedBars,
            WeatherStyle: ThemeWeatherStyle.MinimalClean,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "CLEAN"),

        // 2. Cyberpunk — High-tech chamfered neon HUD + synthwave grid (UNTOUCHED)
        [LcdThemeStyle.CyberpunkSynthwave] = new ThemeDesignTokens(
            Style: LcdThemeStyle.CyberpunkSynthwave,
            DisplayNameIt: "Cyberpunk",
            DisplayNameEn: "Cyberpunk",
            Background: new SKColor(0x0D, 0x06, 0x1F),
            BackgroundAlt: new SKColor(0x26, 0x09, 0x45),
            CardBackground: new SKColor(0x16, 0x0A, 0x2E),
            CardBorder: new SKColor(0x00, 0xF0, 0xFF),
            TrackColor: new SKColor(0x2D, 0x16, 0x52),
            PrimaryAccent: new SKColor(0xF4, 0xF7, 0x38),
            SecondaryAccent: new SKColor(0xFF, 0x2A, 0x85),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0xC8, 0xB8, 0xE8),
            BadgeForeground: new SKColor(0x12, 0x08, 0x26),
            EqStart: new SKColor(0xFF, 0x2A, 0x85),
            EqEnd: new SKColor(0x00, 0xF0, 0xFF),
            GlowColor: new SKColor(0x00, 0xF0, 0xFF),
            CornerRadius: 2f,
            BorderWidth: 1.5f,
            Typography: TechCaps,
            FrameStyle: LcdCardFrameStyle.Chamfered,
            BackdropMotif: LcdBackdropMotif.OutrunSynthwave,
            GaugeStyle: ThemeGaugeStyle.CyberpunkSegmentedNeon,
            SpectrumStyle: ThemeSpectrumStyle.CyberNeonSegmented,
            WeatherStyle: ThemeWeatherStyle.OutrunSynthwave,
            SegmentedArcs: true,
            UseGlow: true,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "CYBERPUNK"),

        // 3. S.P.Q.R. — Hercules-inspired Greek-Roman amphora terracotta, obsidian black-figure panels, Olympic gold & Ionic volutes
        [LcdThemeStyle.AncientRome] = new ThemeDesignTokens(
            Style: LcdThemeStyle.AncientRome,
            DisplayNameIt: "S.P.Q.R.",
            DisplayNameEn: "S.P.Q.R.",
            Background: new SKColor(0x9C, 0x47, 0x20),
            BackgroundAlt: new SKColor(0x6D, 0x2E, 0x13),
            CardBackground: new SKColor(0x1B, 0x12, 0x0E),
            CardBorder: new SKColor(0xF2, 0xC4, 0x46),
            TrackColor: new SKColor(0x47, 0x24, 0x16),
            PrimaryAccent: new SKColor(0xF6, 0xCC, 0x4C),
            SecondaryAccent: new SKColor(0xE8, 0x6F, 0x2C),
            TextPrimary: new SKColor(0xFF, 0xF6, 0xDF),
            TextMuted: new SKColor(0xDB, 0xB5, 0x82),
            BadgeForeground: new SKColor(0x1B, 0x12, 0x0E),
            EqStart: new SKColor(0xD9, 0x57, 0x20),
            EqEnd: new SKColor(0xFF, 0xDF, 0x66),
            GlowColor: new SKColor(0xF6, 0xCC, 0x4C),
            CornerRadius: 2f,
            BorderWidth: 1.8f,
            Typography: ClassicalSerif,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.AncientRome,
            GaugeStyle: ThemeGaugeStyle.SpqrLaurelArch,
            SpectrumStyle: ThemeSpectrumStyle.RomanFlutedPillars,
            WeatherStyle: ThemeWeatherStyle.ClassicalMarble,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "S.P.Q.R."),

        // 4. Western — Inspired by classic Outlaws (1997): embossed antique brass filigree, ivory playing cards, crimson mercury tube & desert wood
        [LcdThemeStyle.Western] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Western,
            DisplayNameIt: "Western",
            DisplayNameEn: "Western",
            Background: new SKColor(0x5A, 0x38, 0x1D),
            BackgroundAlt: new SKColor(0x3B, 0x23, 0x10),
            CardBackground: new SKColor(0xF1, 0xE2, 0xC2),
            CardBorder: new SKColor(0xC4, 0x98, 0x3A),
            TrackColor: new SKColor(0xC9, 0xB1, 0x86),
            PrimaryAccent: new SKColor(0xB3, 0x29, 0x1C),
            SecondaryAccent: new SKColor(0x7A, 0x4B, 0x18),
            TextPrimary: new SKColor(0x24, 0x13, 0x08),
            TextMuted: new SKColor(0x63, 0x3E, 0x1C),
            BadgeForeground: new SKColor(0xFF, 0xF7, 0xE6),
            EqStart: new SKColor(0xB3, 0x29, 0x1C),
            EqEnd: new SKColor(0xE0, 0xB0, 0x46),
            GlowColor: new SKColor(0xE0, 0xB0, 0x46),
            CornerRadius: 2f,
            BorderWidth: 2.2f,
            Typography: ClassicalSerif,
            FrameStyle: LcdCardFrameStyle.Notched,
            BackdropMotif: LcdBackdropMotif.WesternSaloon,
            GaugeStyle: ThemeGaugeStyle.WesternDialCompass,
            SpectrumStyle: ThemeSpectrumStyle.WesternNotchedBars,
            WeatherStyle: ThemeWeatherStyle.WesternSkyline,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "OUTLAWS"),

        // 5. Comics — Authentic vintage American comic book: warm newsprint paper, CMYK Ben-Day dots, yellow caption boxes & heavy black ink
        [LcdThemeStyle.ComicBook] = new ThemeDesignTokens(
            Style: LcdThemeStyle.ComicBook,
            DisplayNameIt: "Comics",
            DisplayNameEn: "Comics",
            Background: new SKColor(0xF6, 0xE7, 0xBE),
            BackgroundAlt: new SKColor(0xEC, 0xD3, 0x95),
            CardBackground: new SKColor(0xFF, 0xFD, 0xF4),
            CardBorder: new SKColor(0x0A, 0x0A, 0x0E),
            TrackColor: new SKColor(0xDF, 0xD2, 0xB4),
            PrimaryAccent: new SKColor(0xEE, 0x2A, 0x35),
            SecondaryAccent: new SKColor(0x00, 0x7A, 0xE5),
            TextPrimary: new SKColor(0x0B, 0x0B, 0x10),
            TextMuted: new SKColor(0x3D, 0x39, 0x4A),
            BadgeForeground: new SKColor(0xFF, 0xFF, 0xFF),
            EqStart: new SKColor(0x00, 0x90, 0xFF),
            EqEnd: new SKColor(0xFF, 0x2E, 0x3B),
            GlowColor: new SKColor(0xFF, 0xE0, 0x2E),
            CornerRadius: 0f,
            BorderWidth: 3.2f,
            Typography: BoldDisplay,
            FrameStyle: LcdCardFrameStyle.ComicBold,
            BackdropMotif: LcdBackdropMotif.ComicHalftone,
            GaugeStyle: ThemeGaugeStyle.ComicHalftoneBurst,
            SpectrumStyle: ThemeSpectrumStyle.ComicBoldStripes,
            WeatherStyle: ThemeWeatherStyle.ComicHalftoneSky,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "COMICS!"),

        // 6. Pompompurin — Butter-yellow & milk-white stripes, cocoa beret outline, chubby golden puppy mascot & rosy blush accents
        [LcdThemeStyle.Pompompurin] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Pompompurin,
            DisplayNameIt: "Pompompurin",
            DisplayNameEn: "Pompompurin",
            Background: new SKColor(0xFF, 0xF2, 0xA6),
            BackgroundAlt: new SKColor(0xFF, 0xFC, 0xE8),
            CardBackground: new SKColor(0xFF, 0xFE, 0xF8),
            CardBorder: new SKColor(0x6E, 0x42, 0x26),
            TrackColor: new SKColor(0xF7, 0xE6, 0xAE),
            PrimaryAccent: new SKColor(0xDF, 0x86, 0x22),
            SecondaryAccent: new SKColor(0xF0, 0x82, 0xA2),
            TextPrimary: new SKColor(0x59, 0x33, 0x1B),
            TextMuted: new SKColor(0x8C, 0x5E, 0x3C),
            BadgeForeground: new SKColor(0xFF, 0xFE, 0xF8),
            EqStart: new SKColor(0xF5, 0x98, 0xB4),
            EqEnd: new SKColor(0xF5, 0xC4, 0x42),
            GlowColor: new SKColor(0xFF, 0xEA, 0x7A),
            CornerRadius: 16f,
            BorderWidth: 2.2f,
            Typography: SoftCozy,
            FrameStyle: LcdCardFrameStyle.KawaiiPill,
            BackdropMotif: LcdBackdropMotif.PompompurinKawaii,
            GaugeStyle: ThemeGaugeStyle.PastelPawsBubbleRing,
            SpectrumStyle: ThemeSpectrumStyle.PastelDotCapsules,
            WeatherStyle: ThemeWeatherStyle.PastelCozySky,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "PURIN"),

        // 7. 8-Bit — Authentic crisp pixel art (zero antialiasing, stepped RPG windows, pixel sprites & LED bricks)
        [LcdThemeStyle.Retro8Bit] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Retro8Bit,
            DisplayNameIt: "8-Bit",
            DisplayNameEn: "8-Bit",
            Background: new SKColor(0x0E, 0x0B, 0x24),
            BackgroundAlt: new SKColor(0x18, 0x12, 0x3D),
            CardBackground: new SKColor(0x16, 0x11, 0x36),
            CardBorder: new SKColor(0x00, 0xF5, 0xD4),
            TrackColor: new SKColor(0x2B, 0x21, 0x5E),
            PrimaryAccent: new SKColor(0xFF, 0xE6, 0x00),
            SecondaryAccent: new SKColor(0xFF, 0x2E, 0x7E),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0x9E, 0xF0, 0xFF),
            BadgeForeground: new SKColor(0x0E, 0x0B, 0x24),
            EqStart: new SKColor(0x00, 0xF5, 0xD4),
            EqEnd: new SKColor(0xFF, 0x2E, 0x7E),
            GlowColor: new SKColor(0x00, 0xF5, 0xD4),
            CornerRadius: 0f,
            BorderWidth: 2f,
            Typography: MonoTerminal,
            FrameStyle: LcdCardFrameStyle.PixelStep,
            BackdropMotif: LcdBackdropMotif.Retro8BitGrid,
            GaugeStyle: ThemeGaugeStyle.Retro8BitPixelBlocks,
            SpectrumStyle: ThemeSpectrumStyle.Retro8BitLedBlocks,
            WeatherStyle: ThemeWeatherStyle.Retro8BitPixelSky,
            SegmentedArcs: true,
            UseGlow: false,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "8-BIT")
    };

    public static IReadOnlyList<ThemeDesignTokens> All { get; } =
    [
        Registry[LcdThemeStyle.CleanModern],
        Registry[LcdThemeStyle.CyberpunkSynthwave],
        Registry[LcdThemeStyle.AncientRome],
        Registry[LcdThemeStyle.Western],
        Registry[LcdThemeStyle.ComicBook],
        Registry[LcdThemeStyle.Pompompurin],
        Registry[LcdThemeStyle.Retro8Bit]
    ];

    public static ThemeDesignTokens Get(LcdThemeStyle style) =>
        Registry.TryGetValue(style, out var tokens) ? tokens : Registry[LcdThemeStyle.CleanModern];

    public static ThemeDesignTokens Resolve(LcdThemeStyle style, string? userAccentHex)
    {
        var baseTokens = Get(style);
        if (style == LcdThemeStyle.CleanModern && !string.IsNullOrWhiteSpace(userAccentHex)
            && TryParseHex(userAccentHex, out var customAccent))
        {
            return baseTokens with
            {
                PrimaryAccent = customAccent,
                EqEnd = customAccent,
                GlowColor = customAccent
            };
        }

        return baseTokens;
    }

    public static string GetLocalizedName(LcdThemeStyle style, string languageCode)
    {
        var tokens = Get(style);
        return string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase)
            ? tokens.DisplayNameEn
            : tokens.DisplayNameIt;
    }

    public static bool TryParseHex(string? hex, out SKColor color)
    {
        color = SKColors.Transparent;
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        string cleaned = hex.Trim().TrimStart('#');
        if (cleaned.Length == 6 && uint.TryParse(cleaned, System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
        {
            color = new SKColor((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
            return true;
        }

        return false;
    }
}
