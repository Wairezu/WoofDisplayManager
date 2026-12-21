using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering.Themes;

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
    Retro8BitGrid = 11
}

/// <summary>
/// Compatibility descriptor facade over <see cref="ThemeDesignTokens"/> for the 12 themes in
/// WOOF Visual Theme Engine 2.0.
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
    public static string ToHex(SKColor c) => $"#{c.Red:X2}{c.Green:X2}{c.Blue:X2}";

    public string BackgroundHex => ToHex(Background);
    public string CardBackgroundHex => ToHex(CardBackground);
    public string CardBorderHex => ToHex(CardBorder);
    public string TrackColorHex => ToHex(TrackColor);
    public string PrimaryAccentHex => ToHex(PrimaryAccent);
    public string SecondaryAccentHex => ToHex(SecondaryAccent);
    public string TextPrimaryHex => ToHex(TextPrimary);
    public string TextMutedHex => ToHex(TextMuted);
    public string BadgeForegroundHex => ToHex(BadgeForeground);
}

/// <summary>
/// Compatibility facade delegating to <see cref="WoofThemeRegistry"/> (single source of truth for all 12 themes).
/// </summary>
public static class LcdThemeRegistry
{
    public static IReadOnlyList<LcdThemeDescriptor> All { get; } =
        WoofThemeRegistry.All.Select(t => t.ToDescriptor()).ToArray();

    public static LcdThemeDescriptor Get(LcdThemeStyle style) =>
        WoofThemeRegistry.Get(style).ToDescriptor();

    public static LcdThemeDescriptor Resolve(LcdThemeStyle style, string? userAccentHex) =>
        WoofThemeRegistry.Resolve(style, userAccentHex).ToDescriptor();

    public static string GetLocalizedName(LcdThemeStyle style, string languageCode) =>
        WoofThemeRegistry.GetLocalizedName(style, languageCode);

    public static bool TryParseHex(string? hex, out SKColor color) =>
        WoofThemeRegistry.TryParseHex(hex, out color);
}
