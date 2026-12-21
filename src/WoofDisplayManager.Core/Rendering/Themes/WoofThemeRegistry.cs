using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// Centralized registry for the 12 WOOF Visual Theme Engine 2.0 themes.
/// Every theme defines distinct typography, card framing, gauge geometry, spectrum geometry,
/// and weather styling using 100% original procedural vector art and standard Windows system fonts.
/// </summary>
public static class WoofThemeRegistry
{
    private static readonly ThemeTypography SansModern = new("Segoe UI", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: false);
    private static readonly ThemeTypography TechCaps = new("Segoe UI", "Consolas", IsMonospace: false, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography MonoTerminal = new("Consolas", "Courier New", IsMonospace: true, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography ClassicalSerif = new("Georgia", "Times New Roman", IsMonospace: false, IsSerif: true, UppercaseLabels: true);
    private static readonly ThemeTypography BoldDisplay = new("Impact", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography HudGeometric = new("Trebuchet MS", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: true);
    private static readonly ThemeTypography SoftCozy = new("Trebuchet MS", "Segoe UI", IsMonospace: false, IsSerif: false, UppercaseLabels: false);

    private static readonly Dictionary<LcdThemeStyle, ThemeDesignTokens> Registry = new()
    {
        // 1. Clean — Minimal & crisp Lemon & Violet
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

        // 2. Cyberpunk — High-tech chamfered neon HUD + synthwave grid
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

        // 3. Digital Rain — Phosphor terminal monospace + vertical code rain
        [LcdThemeStyle.Matrix] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Matrix,
            DisplayNameIt: "Digital Rain",
            DisplayNameEn: "Digital Rain",
            Background: new SKColor(0x02, 0x07, 0x03),
            BackgroundAlt: new SKColor(0x04, 0x14, 0x08),
            CardBackground: new SKColor(0x05, 0x12, 0x08),
            CardBorder: new SKColor(0x00, 0xFF, 0x41),
            TrackColor: new SKColor(0x0B, 0x2D, 0x14),
            PrimaryAccent: new SKColor(0x00, 0xFF, 0x41),
            SecondaryAccent: new SKColor(0x78, 0xFF, 0x9C),
            TextPrimary: new SKColor(0xDA, 0xFF, 0xE2),
            TextMuted: new SKColor(0x52, 0xC4, 0x72),
            BadgeForeground: new SKColor(0x02, 0x0A, 0x04),
            EqStart: new SKColor(0x00, 0x99, 0x28),
            EqEnd: new SKColor(0x88, 0xFF, 0xA8),
            GlowColor: new SKColor(0x00, 0xFF, 0x41),
            CornerRadius: 2f,
            BorderWidth: 1.2f,
            Typography: MonoTerminal,
            FrameStyle: LcdCardFrameStyle.BracketTech,
            BackdropMotif: LcdBackdropMotif.MatrixRain,
            GaugeStyle: ThemeGaugeStyle.DigitalRainMatrixBar,
            SpectrumStyle: ThemeSpectrumStyle.MatrixAsciiColumns,
            WeatherStyle: ThemeWeatherStyle.MatrixTerminal,
            SegmentedArcs: true,
            UseGlow: true,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "SIGNAL"),

        // 4. S.P.Q.R. — Classical marble, imperial gold, Roman columns & laurel arches
        [LcdThemeStyle.AncientRome] = new ThemeDesignTokens(
            Style: LcdThemeStyle.AncientRome,
            DisplayNameIt: "S.P.Q.R.",
            DisplayNameEn: "S.P.Q.R.",
            Background: new SKColor(0x1A, 0x14, 0x12),
            BackgroundAlt: new SKColor(0x28, 0x1B, 0x18),
            CardBackground: new SKColor(0x24, 0x1A, 0x17),
            CardBorder: new SKColor(0xD4, 0xAF, 0x37),
            TrackColor: new SKColor(0x45, 0x25, 0x22),
            PrimaryAccent: new SKColor(0xD4, 0xAF, 0x37),
            SecondaryAccent: new SKColor(0xB8, 0x29, 0x32),
            TextPrimary: new SKColor(0xF8, 0xF0, 0xDE),
            TextMuted: new SKColor(0xC9, 0xB4, 0x8F),
            BadgeForeground: new SKColor(0x1A, 0x12, 0x0E),
            EqStart: new SKColor(0x9C, 0x20, 0x28),
            EqEnd: new SKColor(0xE8, 0xC4, 0x52),
            GlowColor: new SKColor(0xD4, 0xAF, 0x37),
            CornerRadius: 3f,
            BorderWidth: 1.6f,
            Typography: ClassicalSerif,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.AncientRome,
            GaugeStyle: ThemeGaugeStyle.SpqrLaurelArch,
            SpectrumStyle: ThemeSpectrumStyle.RomanFlutedPillars,
            WeatherStyle: ThemeWeatherStyle.ClassicalMarble,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "S.P.Q.R."),

        // 5. Western — Frontier leather, brass compass dial, notched saloon placards
        [LcdThemeStyle.Western] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Western,
            DisplayNameIt: "Western",
            DisplayNameEn: "Western",
            Background: new SKColor(0x1E, 0x14, 0x0D),
            BackgroundAlt: new SKColor(0x2D, 0x1C, 0x11),
            CardBackground: new SKColor(0x29, 0x1B, 0x12),
            CardBorder: new SKColor(0xD9, 0x8A, 0x36),
            TrackColor: new SKColor(0x46, 0x2F, 0x1E),
            PrimaryAccent: new SKColor(0xEB, 0xA2, 0x48),
            SecondaryAccent: new SKColor(0xF4, 0xE2, 0xC1),
            TextPrimary: new SKColor(0xFA, 0xEF, 0xDC),
            TextMuted: new SKColor(0xC8, 0xA8, 0x82),
            BadgeForeground: new SKColor(0x1E, 0x14, 0x0D),
            EqStart: new SKColor(0xA8, 0x55, 0x1E),
            EqEnd: new SKColor(0xF4, 0xCE, 0x7A),
            GlowColor: new SKColor(0xD9, 0x8A, 0x36),
            CornerRadius: 2f,
            BorderWidth: 1.6f,
            Typography: ClassicalSerif,
            FrameStyle: LcdCardFrameStyle.Notched,
            BackdropMotif: LcdBackdropMotif.WesternSaloon,
            GaugeStyle: ThemeGaugeStyle.WesternDialCompass,
            SpectrumStyle: ThemeSpectrumStyle.WesternNotchedBars,
            WeatherStyle: ThemeWeatherStyle.WesternSkyline,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "FRONTIER"),

        // 6. Eldritch — Abyssal teal, runic twin rings & cosmic mist
        [LcdThemeStyle.Lovecraftian] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Lovecraftian,
            DisplayNameIt: "Eldritch",
            DisplayNameEn: "Eldritch",
            Background: new SKColor(0x07, 0x1A, 0x19),
            BackgroundAlt: new SKColor(0x13, 0x18, 0x2E),
            CardBackground: new SKColor(0x0B, 0x22, 0x23),
            CardBorder: new SKColor(0x2C, 0xEA, 0xA3),
            TrackColor: new SKColor(0x19, 0x3A, 0x3C),
            PrimaryAccent: new SKColor(0x2C, 0xEA, 0xA3),
            SecondaryAccent: new SKColor(0x9D, 0x72, 0xD6),
            TextPrimary: new SKColor(0xE2, 0xFA, 0xF2),
            TextMuted: new SKColor(0x7E, 0xB8, 0xB0),
            BadgeForeground: new SKColor(0x07, 0x1A, 0x19),
            EqStart: new SKColor(0x5C, 0x3B, 0x7A),
            EqEnd: new SKColor(0x2C, 0xEA, 0xA3),
            GlowColor: new SKColor(0x2C, 0xEA, 0xA3),
            CornerRadius: 6f,
            BorderWidth: 1.4f,
            Typography: ClassicalSerif,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.LovecraftAbyss,
            GaugeStyle: ThemeGaugeStyle.EldritchRuneRing,
            SpectrumStyle: ThemeSpectrumStyle.EldritchWaveSpikes,
            WeatherStyle: ThemeWeatherStyle.EldritchMist,
            SegmentedArcs: false,
            UseGlow: true,
            SupportsDecorativeAnimation: true,
            HeaderPrefix: "ABYSS"),

        // 7. Comic Book — Bold inked panel frames, halftone dots & pop starbursts
        [LcdThemeStyle.ComicBook] = new ThemeDesignTokens(
            Style: LcdThemeStyle.ComicBook,
            DisplayNameIt: "Comic Book",
            DisplayNameEn: "Comic Book",
            Background: new SKColor(0x12, 0x24, 0x4A),
            BackgroundAlt: new SKColor(0x1E, 0x35, 0x6B),
            CardBackground: new SKColor(0x1A, 0x2F, 0x5E),
            CardBorder: new SKColor(0x08, 0x0A, 0x12),
            TrackColor: new SKColor(0x0E, 0x1A, 0x36),
            PrimaryAccent: new SKColor(0xFF, 0xE1, 0x2E),
            SecondaryAccent: new SKColor(0xFF, 0x3B, 0x5C),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0x98, 0xE6, 0xFF),
            BadgeForeground: new SKColor(0x0B, 0x0C, 0x12),
            EqStart: new SKColor(0x00, 0xE5, 0xFF),
            EqEnd: new SKColor(0xFF, 0xE1, 0x2E),
            GlowColor: new SKColor(0xFF, 0xE1, 0x2E),
            CornerRadius: 2f,
            BorderWidth: 2.8f,
            Typography: BoldDisplay,
            FrameStyle: LcdCardFrameStyle.ComicBold,
            BackdropMotif: LcdBackdropMotif.ComicHalftone,
            GaugeStyle: ThemeGaugeStyle.ComicHalftoneBurst,
            SpectrumStyle: ThemeSpectrumStyle.ComicBoldStripes,
            WeatherStyle: ThemeWeatherStyle.ComicHalftoneSky,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "COMIC"),

        // 8. Noir Vigilante — Dramatic angular dark slate, spotlight beams & signal gold
        [LcdThemeStyle.DcStyle] = new ThemeDesignTokens(
            Style: LcdThemeStyle.DcStyle,
            DisplayNameIt: "Noir Vigilante",
            DisplayNameEn: "Noir Vigilante",
            Background: new SKColor(0x0D, 0x11, 0x1A),
            BackgroundAlt: new SKColor(0x15, 0x1C, 0x29),
            CardBackground: new SKColor(0x12, 0x17, 0x24),
            CardBorder: new SKColor(0x47, 0x55, 0x69),
            TrackColor: new SKColor(0x22, 0x2B, 0x3E),
            PrimaryAccent: new SKColor(0xFF, 0xD4, 0x00),
            SecondaryAccent: new SKColor(0x94, 0xA3, 0xB8),
            TextPrimary: new SKColor(0xF1, 0xF5, 0xF9),
            TextMuted: new SKColor(0x94, 0xA3, 0xB8),
            BadgeForeground: new SKColor(0x0D, 0x11, 0x1A),
            EqStart: new SKColor(0x64, 0x74, 0x8B),
            EqEnd: new SKColor(0xFF, 0xD4, 0x00),
            GlowColor: new SKColor(0xFF, 0xD4, 0x00),
            CornerRadius: 1f,
            BorderWidth: 1.5f,
            Typography: BoldDisplay,
            FrameStyle: LcdCardFrameStyle.Chamfered,
            BackdropMotif: LcdBackdropMotif.GothamNoir,
            GaugeStyle: ThemeGaugeStyle.NoirSpotlightArc,
            SpectrumStyle: ThemeSpectrumStyle.NoirAngledSlats,
            WeatherStyle: ThemeWeatherStyle.GothamNoirSky,
            SegmentedArcs: true,
            UseGlow: true,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "NOIR"),

        // 9. Heroic Pulse — High-tech armored HUD, concentric visor reactor & mirrored spectrum
        [LcdThemeStyle.MarvelStyle] = new ThemeDesignTokens(
            Style: LcdThemeStyle.MarvelStyle,
            DisplayNameIt: "Heroic Pulse",
            DisplayNameEn: "Heroic Pulse",
            Background: new SKColor(0x18, 0x09, 0x0D),
            BackgroundAlt: new SKColor(0x28, 0x0E, 0x16),
            CardBackground: new SKColor(0x22, 0x0D, 0x14),
            CardBorder: new SKColor(0x00, 0xD8, 0xFF),
            TrackColor: new SKColor(0x3D, 0x17, 0x20),
            PrimaryAccent: new SKColor(0x00, 0xD8, 0xFF),
            SecondaryAccent: new SKColor(0xF5, 0xB7, 0x00),
            TextPrimary: new SKColor(0xFF, 0xF8, 0xF2),
            TextMuted: new SKColor(0xE8, 0xB0, 0xB0),
            BadgeForeground: new SKColor(0x12, 0x08, 0x0A),
            EqStart: new SKColor(0xE2, 0x36, 0x36),
            EqEnd: new SKColor(0x00, 0xD8, 0xFF),
            GlowColor: new SKColor(0x00, 0xD8, 0xFF),
            CornerRadius: 4f,
            BorderWidth: 1.5f,
            Typography: HudGeometric,
            FrameStyle: LcdCardFrameStyle.ArcHud,
            BackdropMotif: LcdBackdropMotif.MarvelHud,
            GaugeStyle: ThemeGaugeStyle.HeroicConcentricReactor,
            SpectrumStyle: ThemeSpectrumStyle.HeroicMirroredHud,
            WeatherStyle: ThemeWeatherStyle.HeroicOrbitalHud,
            SegmentedArcs: true,
            UseGlow: true,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "PULSE"),

        // 10. Pastel Paws — Cozy buttercream & cocoa, beaded bubble ring, pill capsules & paw accents
        [LcdThemeStyle.Pompompurin] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Pompompurin,
            DisplayNameIt: "Pastel Paws",
            DisplayNameEn: "Pastel Paws",
            Background: new SKColor(0x2A, 0x21, 0x18),
            BackgroundAlt: new SKColor(0x38, 0x2B, 0x1E),
            CardBackground: new SKColor(0x34, 0x27, 0x1B),
            CardBorder: new SKColor(0xFF, 0xE8, 0x7C),
            TrackColor: new SKColor(0x52, 0x38, 0x26),
            PrimaryAccent: new SKColor(0xFF, 0xE8, 0x7C),
            SecondaryAccent: new SKColor(0xF2, 0xB8, 0x80),
            TextPrimary: new SKColor(0xFF, 0xFA, 0xEB),
            TextMuted: new SKColor(0xDF, 0xC6, 0xA4),
            BadgeForeground: new SKColor(0x4A, 0x29, 0x18),
            EqStart: new SKColor(0xC6, 0x7E, 0x4E),
            EqEnd: new SKColor(0xFF, 0xE8, 0x7C),
            GlowColor: new SKColor(0xFF, 0xE8, 0x7C),
            CornerRadius: 16f,
            BorderWidth: 1.8f,
            Typography: SoftCozy,
            FrameStyle: LcdCardFrameStyle.KawaiiPill,
            BackdropMotif: LcdBackdropMotif.PompompurinKawaii,
            GaugeStyle: ThemeGaugeStyle.PastelPawsBubbleRing,
            SpectrumStyle: ThemeSpectrumStyle.PastelDotCapsules,
            WeatherStyle: ThemeWeatherStyle.PastelCozySky,
            SegmentedArcs: false,
            UseGlow: false,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "COZY"),

        // 11. Enchanted Realms — Forest emerald, ancient gold & runic triangular crests
        [LcdThemeStyle.Zelda] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Zelda,
            DisplayNameIt: "Enchanted Realms",
            DisplayNameEn: "Enchanted Realms",
            Background: new SKColor(0x0F, 0x26, 0x1B),
            BackgroundAlt: new SKColor(0x16, 0x36, 0x27),
            CardBackground: new SKColor(0x14, 0x31, 0x23),
            CardBorder: new SKColor(0xE5, 0xC1, 0x58),
            TrackColor: new SKColor(0x1E, 0x4B, 0x37),
            PrimaryAccent: new SKColor(0xE5, 0xC1, 0x58),
            SecondaryAccent: new SKColor(0x38, 0xD9, 0xF5),
            TextPrimary: new SKColor(0xF6, 0xFA, 0xEC),
            TextMuted: new SKColor(0xA6, 0xCF, 0xB8),
            BadgeForeground: new SKColor(0x0F, 0x26, 0x1B),
            EqStart: new SKColor(0x38, 0xD9, 0xF5),
            EqEnd: new SKColor(0xE5, 0xC1, 0x58),
            GlowColor: new SKColor(0x38, 0xD9, 0xF5),
            CornerRadius: 4f,
            BorderWidth: 1.5f,
            Typography: ClassicalSerif,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.ZeldaHyrule,
            GaugeStyle: ThemeGaugeStyle.EnchantedTriforceCrest,
            SpectrumStyle: ThemeSpectrumStyle.EnchantedRuneCrystals,
            WeatherStyle: ThemeWeatherStyle.EnchantedRealmSky,
            SegmentedArcs: false,
            UseGlow: true,
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "REALMS"),

        // 12. 8-Bit Retro — Crisp stepped pixel borders, discrete LED brick blocks & arcade monospace
        [LcdThemeStyle.Retro8Bit] = new ThemeDesignTokens(
            Style: LcdThemeStyle.Retro8Bit,
            DisplayNameIt: "8-Bit Retro",
            DisplayNameEn: "8-Bit Retro",
            Background: new SKColor(0x11, 0x0D, 0x29),
            BackgroundAlt: new SKColor(0x1B, 0x14, 0x42),
            CardBackground: new SKColor(0x19, 0x13, 0x3B),
            CardBorder: new SKColor(0x00, 0xFF, 0xCC),
            TrackColor: new SKColor(0x2D, 0x23, 0x62),
            PrimaryAccent: new SKColor(0xFF, 0xE6, 0x00),
            SecondaryAccent: new SKColor(0xFF, 0x3D, 0x9A),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0x9E, 0xF0, 0xFF),
            BadgeForeground: new SKColor(0x11, 0x0D, 0x29),
            EqStart: new SKColor(0x00, 0xFF, 0xCC),
            EqEnd: new SKColor(0xFF, 0x3D, 0x9A),
            GlowColor: new SKColor(0x00, 0xFF, 0xCC),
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
            SupportsDecorativeAnimation: false,
            HeaderPrefix: "8-BIT")
    };

    public static IReadOnlyList<ThemeDesignTokens> All { get; } =
    [
        Registry[LcdThemeStyle.CleanModern],
        Registry[LcdThemeStyle.CyberpunkSynthwave],
        Registry[LcdThemeStyle.Matrix],
        Registry[LcdThemeStyle.AncientRome],
        Registry[LcdThemeStyle.Western],
        Registry[LcdThemeStyle.Lovecraftian],
        Registry[LcdThemeStyle.ComicBook],
        Registry[LcdThemeStyle.DcStyle],
        Registry[LcdThemeStyle.MarvelStyle],
        Registry[LcdThemeStyle.Pompompurin],
        Registry[LcdThemeStyle.Zelda],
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
