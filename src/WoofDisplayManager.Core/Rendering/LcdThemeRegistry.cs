using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering;

public enum LcdCardFrameStyle
{
    Rounded = 0,
    Chamfered = 1,
    Notched = 2,
    DoubleRule = 3,
    PixelStep = 4,
    ComicBold = 5,
    BracketTech = 6,
    KawaiiPill = 7,
    ArcHud = 8
}

public enum LcdBackdropMotif
{
    Clean = 0,
    OutrunSynthwave = 1,
    MatrixRain = 2,
    AncientRome = 3,
    WesternSaloon = 4,
    LovecraftAbyss = 5,
    ComicHalftone = 6,
    GothamNoir = 7,
    MarvelHud = 8,
    PompompurinKawaii = 9,
    ZeldaHyrule = 10,
    Retro8BitGrid = 11,
    CybersecuritySoc = 12
}

/// <summary>
/// Single source of truth describing the visual identity of each of the 13 unified Theme &amp; Style presets.
/// Consumed consistently by Gaming Stats, Music, Ambient Weather, Screen Cast status cards,
/// and the Wireless Low-Battery Alert popup.
/// </summary>
public sealed record LcdThemeDescriptor(
    LcdThemeStyle Style,
    string DisplayNameIt,
    string DisplayNameEn,
    SKColor Background,
    SKColor BackgroundAlt,
    SKColor CardBackground,
    SKColor CardBorder,
    SKColor TrackColor,
    SKColor PrimaryAccent,
    SKColor SecondaryAccent,
    SKColor TextPrimary,
    SKColor TextMuted,
    SKColor BadgeForeground,
    SKColor EqStart,
    SKColor EqEnd,
    SKColor GlowColor,
    float CornerRadius,
    float BorderWidth,
    LcdCardFrameStyle FrameStyle,
    LcdBackdropMotif BackdropMotif,
    bool SegmentedArcs,
    bool UseGlow,
    bool UseMonospace,
    string HeaderPrefix)
{
    public string BackgroundHex => ToHex(Background);
    public string CardBackgroundHex => ToHex(CardBackground);
    public string CardBorderHex => ToHex(CardBorder);
    public string PrimaryAccentHex => ToHex(PrimaryAccent);
    public string SecondaryAccentHex => ToHex(SecondaryAccent);
    public string TextPrimaryHex => ToHex(TextPrimary);
    public string TextMutedHex => ToHex(TextMuted);
    public string TrackColorHex => ToHex(TrackColor);
    public string BadgeForegroundHex => ToHex(BadgeForeground);

    public static string ToHex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
}

public static class LcdThemeRegistry
{
    private static readonly Dictionary<LcdThemeStyle, LcdThemeDescriptor> Registry = new()
    {
        // 1. Clean & Modern — Minimalista & nitido (Lemon & Violet)
        [LcdThemeStyle.CleanModern] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.CleanModern,
            DisplayNameIt: "Clean & Modern",
            DisplayNameEn: "Clean & Modern",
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
            FrameStyle: LcdCardFrameStyle.Rounded,
            BackdropMotif: LcdBackdropMotif.Clean,
            SegmentedArcs: false,
            UseGlow: false,
            UseMonospace: false,
            HeaderPrefix: "WOOF"),

        // 2. Cyberpunk Synthwave — Outrun Sunset (griglia neon, sole/meteo reattivo, fucsia/ciano/lemon)
        [LcdThemeStyle.CyberpunkSynthwave] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.CyberpunkSynthwave,
            DisplayNameIt: "Cyberpunk Synthwave",
            DisplayNameEn: "Cyberpunk Synthwave",
            Background: new SKColor(0x0E, 0x06, 0x22),
            BackgroundAlt: new SKColor(0x29, 0x0F, 0x4D),
            CardBackground: new SKColor(0x17, 0x0B, 0x2E),
            CardBorder: new SKColor(0xFF, 0x2A, 0x85),
            TrackColor: new SKColor(0x2B, 0x14, 0x4B),
            PrimaryAccent: new SKColor(0xF4, 0xF7, 0x38),
            SecondaryAccent: new SKColor(0x00, 0xF0, 0xFF),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0xD8, 0xB4, 0xFE),
            BadgeForeground: new SKColor(0x0E, 0x06, 0x22),
            EqStart: new SKColor(0xFF, 0x2A, 0x85),
            EqEnd: new SKColor(0x00, 0xF0, 0xFF),
            GlowColor: new SKColor(0x00, 0xF0, 0xFF),
            CornerRadius: 4f,
            BorderWidth: 1.4f,
            FrameStyle: LcdCardFrameStyle.Chamfered,
            BackdropMotif: LcdBackdropMotif.OutrunSynthwave,
            SegmentedArcs: true,
            UseGlow: true,
            UseMonospace: false,
            HeaderPrefix: "OUTRUN"),

        // 3. Matrix — Nero puro, pioggia verde fosforo CRT
        [LcdThemeStyle.Matrix] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Matrix,
            DisplayNameIt: "Matrix",
            DisplayNameEn: "Matrix",
            Background: new SKColor(0x00, 0x00, 0x00),
            BackgroundAlt: new SKColor(0x02, 0x12, 0x06),
            CardBackground: new SKColor(0x04, 0x14, 0x08),
            CardBorder: new SKColor(0x00, 0x99, 0x29),
            TrackColor: new SKColor(0x0A, 0x2B, 0x12),
            PrimaryAccent: new SKColor(0x00, 0xFF, 0x41),
            SecondaryAccent: new SKColor(0x39, 0xD9, 0x6B),
            TextPrimary: new SKColor(0xC8, 0xFF, 0xD4),
            TextMuted: new SKColor(0x4E, 0xB8, 0x67),
            BadgeForeground: new SKColor(0x00, 0x00, 0x00),
            EqStart: new SKColor(0x00, 0x8F, 0x26),
            EqEnd: new SKColor(0x00, 0xFF, 0x41),
            GlowColor: new SKColor(0x00, 0xFF, 0x41),
            CornerRadius: 2f,
            BorderWidth: 1.2f,
            FrameStyle: LcdCardFrameStyle.BracketTech,
            BackdropMotif: LcdBackdropMotif.MatrixRain,
            SegmentedArcs: true,
            UseGlow: true,
            UseMonospace: true,
            HeaderPrefix: "MATRIX"),

        // 4. Antica Roma — Marmo scuro/bronzo, oro imperiale, rosso porpora
        [LcdThemeStyle.AncientRome] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.AncientRome,
            DisplayNameIt: "Antica Roma",
            DisplayNameEn: "Ancient Rome",
            Background: new SKColor(0x1A, 0x14, 0x12),
            BackgroundAlt: new SKColor(0x28, 0x1B, 0x18),
            CardBackground: new SKColor(0x25, 0x1B, 0x17),
            CardBorder: new SKColor(0xD4, 0xAF, 0x37),
            TrackColor: new SKColor(0x3E, 0x29, 0x23),
            PrimaryAccent: new SKColor(0xD4, 0xAF, 0x37),
            SecondaryAccent: new SKColor(0xC0, 0x30, 0x38),
            TextPrimary: new SKColor(0xF8, 0xEE, 0xDC),
            TextMuted: new SKColor(0xC7, 0xB3, 0x95),
            BadgeForeground: new SKColor(0x1A, 0x14, 0x12),
            EqStart: new SKColor(0x8B, 0x1E, 0x24),
            EqEnd: new SKColor(0xD4, 0xAF, 0x37),
            GlowColor: new SKColor(0xD4, 0xAF, 0x37),
            CornerRadius: 2f,
            BorderWidth: 1.5f,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.AncientRome,
            SegmentedArcs: false,
            UseGlow: false,
            UseMonospace: false,
            HeaderPrefix: "SPQR"),

        // 5. Western — Legno/cuoio scuro, ambra/ocra, crema pergamena
        [LcdThemeStyle.Western] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Western,
            DisplayNameIt: "Western",
            DisplayNameEn: "Western",
            Background: new SKColor(0x1E, 0x14, 0x0D),
            BackgroundAlt: new SKColor(0x2C, 0x1D, 0x12),
            CardBackground: new SKColor(0x2A, 0x1C, 0x12),
            CardBorder: new SKColor(0xD9, 0x8A, 0x36),
            TrackColor: new SKColor(0x42, 0x2C, 0x1C),
            PrimaryAccent: new SKColor(0xD9, 0x8A, 0x36),
            SecondaryAccent: new SKColor(0xF4, 0xE2, 0xC1),
            TextPrimary: new SKColor(0xF4, 0xE2, 0xC1),
            TextMuted: new SKColor(0xC6, 0xA6, 0x82),
            BadgeForeground: new SKColor(0x1E, 0x14, 0x0D),
            EqStart: new SKColor(0xA4, 0x4E, 0x22),
            EqEnd: new SKColor(0xE8, 0xA8, 0x4B),
            GlowColor: new SKColor(0xD9, 0x8A, 0x36),
            CornerRadius: 3f,
            BorderWidth: 1.6f,
            FrameStyle: LcdCardFrameStyle.Notched,
            BackdropMotif: LcdBackdropMotif.WesternSaloon,
            SegmentedArcs: false,
            UseGlow: false,
            UseMonospace: false,
            HeaderPrefix: "SALOON"),

        // 6. Lovecraftiano — Verde abissale, teal fosforescente, viola cosmico
        [LcdThemeStyle.Lovecraftian] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Lovecraftian,
            DisplayNameIt: "Lovecraftiano",
            DisplayNameEn: "Lovecraftian",
            Background: new SKColor(0x07, 0x1A, 0x19),
            BackgroundAlt: new SKColor(0x13, 0x16, 0x28),
            CardBackground: new SKColor(0x0C, 0x26, 0x25),
            CardBorder: new SKColor(0x5C, 0x3B, 0x7A),
            TrackColor: new SKColor(0x17, 0x3B, 0x3A),
            PrimaryAccent: new SKColor(0x2C, 0xEA, 0xA3),
            SecondaryAccent: new SKColor(0x9A, 0x6B, 0xCC),
            TextPrimary: new SKColor(0xDC, 0xFA, 0xF0),
            TextMuted: new SKColor(0x88, 0xB8, 0xB0),
            BadgeForeground: new SKColor(0x07, 0x1A, 0x19),
            EqStart: new SKColor(0x5C, 0x3B, 0x7A),
            EqEnd: new SKColor(0x2C, 0xEA, 0xA3),
            GlowColor: new SKColor(0x2C, 0xEA, 0xA3),
            CornerRadius: 7f,
            BorderWidth: 1.4f,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.LovecraftAbyss,
            SegmentedArcs: false,
            UseGlow: true,
            UseMonospace: false,
            HeaderPrefix: "ABYSS"),

        // 7. Fumetto — Pop comic, bordi spessi scuri, retino mezzatinta, colori saturi
        [LcdThemeStyle.ComicBook] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.ComicBook,
            DisplayNameIt: "Fumetto",
            DisplayNameEn: "Comic Book",
            Background: new SKColor(0x13, 0x1B, 0x33),
            BackgroundAlt: new SKColor(0x1D, 0x2A, 0x52),
            CardBackground: new SKColor(0x1B, 0x24, 0x42),
            CardBorder: new SKColor(0x06, 0x06, 0x0A),
            TrackColor: new SKColor(0x2C, 0x39, 0x66),
            PrimaryAccent: new SKColor(0xFF, 0xE1, 0x35),
            SecondaryAccent: new SKColor(0xFF, 0x33, 0x55),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0x8C, 0xDC, 0xFF),
            BadgeForeground: new SKColor(0x0A, 0x0A, 0x0E),
            EqStart: new SKColor(0x00, 0xD4, 0xFF),
            EqEnd: new SKColor(0xFF, 0xE1, 0x35),
            GlowColor: new SKColor(0xFF, 0xE1, 0x35),
            CornerRadius: 2f,
            BorderWidth: 2.6f,
            FrameStyle: LcdCardFrameStyle.ComicBold,
            BackdropMotif: LcdBackdropMotif.ComicHalftone,
            SegmentedArcs: false,
            UseGlow: false,
            UseMonospace: false,
            HeaderPrefix: "POW!"),

        // 8. DC Style — Gotham noir: blu notte/ardesia, giallo segnale, grigio acciaio
        [LcdThemeStyle.DcStyle] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.DcStyle,
            DisplayNameIt: "DC Style",
            DisplayNameEn: "DC Style",
            Background: new SKColor(0x0D, 0x11, 0x1A),
            BackgroundAlt: new SKColor(0x18, 0x20, 0x30),
            CardBackground: new SKColor(0x15, 0x1C, 0x2A),
            CardBorder: new SKColor(0x47, 0x55, 0x69),
            TrackColor: new SKColor(0x26, 0x30, 0x44),
            PrimaryAccent: new SKColor(0xFF, 0xD4, 0x00),
            SecondaryAccent: new SKColor(0x94, 0xA3, 0xB8),
            TextPrimary: new SKColor(0xF1, 0xF5, 0xF9),
            TextMuted: new SKColor(0x94, 0xA3, 0xB8),
            BadgeForeground: new SKColor(0x0D, 0x11, 0x1A),
            EqStart: new SKColor(0x64, 0x74, 0x8B),
            EqEnd: new SKColor(0xFF, 0xD4, 0x00),
            GlowColor: new SKColor(0xFF, 0xD4, 0x00),
            CornerRadius: 3f,
            BorderWidth: 1.5f,
            FrameStyle: LcdCardFrameStyle.Chamfered,
            BackdropMotif: LcdBackdropMotif.GothamNoir,
            SegmentedArcs: true,
            UseGlow: true,
            UseMonospace: false,
            HeaderPrefix: "GOTHAM"),

        // 9. Marvel Style — HUD high-tech rosso armatura, oro, ciano olografico
        [LcdThemeStyle.MarvelStyle] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.MarvelStyle,
            DisplayNameIt: "Marvel Style",
            DisplayNameEn: "Marvel Style",
            Background: new SKColor(0x15, 0x09, 0x0D),
            BackgroundAlt: new SKColor(0x28, 0x0F, 0x16),
            CardBackground: new SKColor(0x21, 0x0E, 0x14),
            CardBorder: new SKColor(0xE2, 0x36, 0x36),
            TrackColor: new SKColor(0x3B, 0x19, 0x22),
            PrimaryAccent: new SKColor(0x00, 0xD8, 0xFF),
            SecondaryAccent: new SKColor(0xF5, 0xB7, 0x00),
            TextPrimary: new SKColor(0xFF, 0xFA, 0xF5),
            TextMuted: new SKColor(0xF5, 0xB7, 0x00),
            BadgeForeground: new SKColor(0x15, 0x09, 0x0D),
            EqStart: new SKColor(0xE2, 0x36, 0x36),
            EqEnd: new SKColor(0x00, 0xD8, 0xFF),
            GlowColor: new SKColor(0x00, 0xD8, 0xFF),
            CornerRadius: 5f,
            BorderWidth: 1.4f,
            FrameStyle: LcdCardFrameStyle.ArcHud,
            BackdropMotif: LcdBackdropMotif.MarvelHud,
            SegmentedArcs: true,
            UseGlow: true,
            UseMonospace: false,
            HeaderPrefix: "MK-HUD"),

        // 10. Pompompurin — Giallo burro/crema, cioccolato/caramello, panna scuro caldo, kawaii
        [LcdThemeStyle.Pompompurin] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Pompompurin,
            DisplayNameIt: "Pompompurin",
            DisplayNameEn: "Pompompurin",
            Background: new SKColor(0x2A, 0x21, 0x18),
            BackgroundAlt: new SKColor(0x38, 0x2B, 0x1E),
            CardBackground: new SKColor(0x3A, 0x2D, 0x20),
            CardBorder: new SKColor(0x8A, 0x56, 0x36),
            TrackColor: new SKColor(0x52, 0x3C, 0x29),
            PrimaryAccent: new SKColor(0xFF, 0xE8, 0x7C),
            SecondaryAccent: new SKColor(0xD4, 0x91, 0x5B),
            TextPrimary: new SKColor(0xFF, 0xF8, 0xE8),
            TextMuted: new SKColor(0xE6, 0xCC, 0xA8),
            BadgeForeground: new SKColor(0x4A, 0x29, 0x16),
            EqStart: new SKColor(0xB8, 0x71, 0x3E),
            EqEnd: new SKColor(0xFF, 0xE8, 0x7C),
            GlowColor: new SKColor(0xFF, 0xE8, 0x7C),
            CornerRadius: 14f,
            BorderWidth: 1.8f,
            FrameStyle: LcdCardFrameStyle.KawaiiPill,
            BackdropMotif: LcdBackdropMotif.PompompurinKawaii,
            SegmentedArcs: false,
            UseGlow: false,
            UseMonospace: false,
            HeaderPrefix: "PURIN"),

        // 11. Zelda — Verde smeraldo/foresta profondo, oro antico, azzurro runico
        [LcdThemeStyle.Zelda] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Zelda,
            DisplayNameIt: "Zelda",
            DisplayNameEn: "Zelda",
            Background: new SKColor(0x0F, 0x26, 0x1B),
            BackgroundAlt: new SKColor(0x16, 0x38, 0x28),
            CardBackground: new SKColor(0x15, 0x35, 0x26),
            CardBorder: new SKColor(0xE5, 0xC1, 0x58),
            TrackColor: new SKColor(0x21, 0x4D, 0x38),
            PrimaryAccent: new SKColor(0xE5, 0xC1, 0x58),
            SecondaryAccent: new SKColor(0x38, 0xD9, 0xF5),
            TextPrimary: new SKColor(0xF5, 0xF7, 0xEC),
            TextMuted: new SKColor(0xA7, 0xD4, 0xBE),
            BadgeForeground: new SKColor(0x0F, 0x26, 0x1B),
            EqStart: new SKColor(0x38, 0xD9, 0xF5),
            EqEnd: new SKColor(0xE5, 0xC1, 0x58),
            GlowColor: new SKColor(0x38, 0xD9, 0xF5),
            CornerRadius: 3f,
            BorderWidth: 1.5f,
            FrameStyle: LcdCardFrameStyle.DoubleRule,
            BackdropMotif: LcdBackdropMotif.ZeldaHyrule,
            SegmentedArcs: false,
            UseGlow: true,
            UseMonospace: false,
            HeaderPrefix: "HYRULE"),

        // 12. 8-Bit Retro — Pixel art console anni '80, bordi a scalini squadrati, monospace
        [LcdThemeStyle.Retro8Bit] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Retro8Bit,
            DisplayNameIt: "8-Bit Retro",
            DisplayNameEn: "8-Bit Retro",
            Background: new SKColor(0x0B, 0x0B, 0x1E),
            BackgroundAlt: new SKColor(0x14, 0x14, 0x36),
            CardBackground: new SKColor(0x16, 0x16, 0x33),
            CardBorder: new SKColor(0x52, 0xFF, 0x6F),
            TrackColor: new SKColor(0x28, 0x28, 0x56),
            PrimaryAccent: new SKColor(0xFF, 0xDF, 0x38),
            SecondaryAccent: new SKColor(0xFF, 0x4D, 0x8D),
            TextPrimary: new SKColor(0xFF, 0xFF, 0xFF),
            TextMuted: new SKColor(0x7B, 0xE3, 0xFF),
            BadgeForeground: new SKColor(0x0B, 0x0B, 0x1E),
            EqStart: new SKColor(0x52, 0xFF, 0x6F),
            EqEnd: new SKColor(0xFF, 0x4D, 0x8D),
            GlowColor: new SKColor(0xFF, 0xDF, 0x38),
            CornerRadius: 0f,
            BorderWidth: 2.0f,
            FrameStyle: LcdCardFrameStyle.PixelStep,
            BackdropMotif: LcdBackdropMotif.Retro8BitGrid,
            SegmentedArcs: true,
            UseGlow: false,
            UseMonospace: true,
            HeaderPrefix: "8-BIT"),

        // 13. Cybersecurity — Nero/blu SOC, verde/ciano radar, griglia esagonale
        [LcdThemeStyle.Cybersecurity] = new LcdThemeDescriptor(
            Style: LcdThemeStyle.Cybersecurity,
            DisplayNameIt: "Cybersecurity",
            DisplayNameEn: "Cybersecurity",
            Background: new SKColor(0x07, 0x11, 0x1A),
            BackgroundAlt: new SKColor(0x0C, 0x1D, 0x2C),
            CardBackground: new SKColor(0x0C, 0x1C, 0x2A),
            CardBorder: new SKColor(0x00, 0xB8, 0xD4),
            TrackColor: new SKColor(0x14, 0x31, 0x47),
            PrimaryAccent: new SKColor(0x00, 0xE6, 0x76),
            SecondaryAccent: new SKColor(0x00, 0xB8, 0xD4),
            TextPrimary: new SKColor(0xE6, 0xF7, 0xFF),
            TextMuted: new SKColor(0x7C, 0xB8, 0xCC),
            BadgeForeground: new SKColor(0x07, 0x11, 0x1A),
            EqStart: new SKColor(0x00, 0xB8, 0xD4),
            EqEnd: new SKColor(0x00, 0xE6, 0x76),
            GlowColor: new SKColor(0x00, 0xE6, 0x76),
            CornerRadius: 3f,
            BorderWidth: 1.3f,
            FrameStyle: LcdCardFrameStyle.BracketTech,
            BackdropMotif: LcdBackdropMotif.CybersecuritySoc,
            SegmentedArcs: true,
            UseGlow: true,
            UseMonospace: true,
            HeaderPrefix: "SYS_SEC // OK")
    };

    public static IReadOnlyList<LcdThemeDescriptor> All { get; } =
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
        Registry[LcdThemeStyle.Retro8Bit],
        Registry[LcdThemeStyle.Cybersecurity]
    ];

    public static LcdThemeDescriptor Get(LcdThemeStyle style) =>
        Registry.TryGetValue(style, out var desc) ? desc : Registry[LcdThemeStyle.CleanModern];

    /// <summary>
    /// Resolves the active theme descriptor. For CleanModern, honors the user's custom AccentColorHex directly;
    /// for all themed presets, preserves each theme's authentic palette while allowing optional override if explicitly customized.
    /// </summary>
    public static LcdThemeDescriptor Resolve(LcdThemeStyle style, string? userAccentHex = null)
    {
        var desc = Get(style);
        if (style == LcdThemeStyle.CleanModern
            && !string.IsNullOrWhiteSpace(userAccentHex)
            && SKColor.TryParse(userAccentHex.Trim(), out var customAccent))
        {
            return desc with
            {
                PrimaryAccent = customAccent,
                EqEnd = customAccent,
                GlowColor = customAccent
            };
        }

        return desc;
    }

    public static string GetLocalizedName(LcdThemeStyle style, string languageCode)
    {
        var desc = Get(style);
        return string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase)
            ? desc.DisplayNameEn
            : desc.DisplayNameIt;
    }
}
