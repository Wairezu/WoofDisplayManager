using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// Font family specification using standard Windows system fonts (zero proprietary/copyrighted fonts).
/// </summary>
public sealed record ThemeTypography(
    string PrimaryFontFamily,
    string SecondaryFontFamily,
    bool IsMonospace,
    bool IsSerif,
    bool UppercaseLabels);

public enum ThemeGaugeStyle
{
    CleanSmoothArc = 0,
    CyberpunkSegmentedNeon = 1,
    DigitalRainMatrixBar = 2,
    SpqrLaurelArch = 3,
    WesternDialCompass = 4,
    EldritchRuneRing = 5,
    ComicHalftoneBurst = 6,
    NoirSpotlightArc = 7,
    HeroicConcentricReactor = 8,
    PastelPawsBubbleRing = 9,
    EnchantedTriforceCrest = 10,
    Retro8BitPixelBlocks = 11
}

public enum ThemeSpectrumStyle
{
    SmoothRoundedBars = 0,
    CyberNeonSegmented = 1,
    MatrixAsciiColumns = 2,
    RomanFlutedPillars = 3,
    WesternNotchedBars = 4,
    EldritchWaveSpikes = 5,
    ComicBoldStripes = 6,
    NoirAngledSlats = 7,
    HeroicMirroredHud = 8,
    PastelDotCapsules = 9,
    EnchantedRuneCrystals = 10,
    Retro8BitLedBlocks = 11
}

public enum ThemeWeatherStyle
{
    MinimalClean = 0,
    OutrunSynthwave = 1,
    MatrixTerminal = 2,
    ClassicalMarble = 3,
    WesternSkyline = 4,
    EldritchMist = 5,
    ComicHalftoneSky = 6,
    GothamNoirSky = 7,
    HeroicOrbitalHud = 8,
    PastelCozySky = 9,
    EnchantedRealmSky = 10,
    Retro8BitPixelSky = 11
}

/// <summary>
/// Complete structural + chromatic token definition for each of the 12 WOOF Visual Theme Engine 2.0 themes.
/// Ensures every theme has distinct geometry, typography, framing, gauges, spectrum bars, and weather scenes.
/// </summary>
public sealed record ThemeDesignTokens(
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
    ThemeTypography Typography,
    LcdCardFrameStyle FrameStyle,
    LcdBackdropMotif BackdropMotif,
    ThemeGaugeStyle GaugeStyle,
    ThemeSpectrumStyle SpectrumStyle,
    ThemeWeatherStyle WeatherStyle,
    bool SegmentedArcs,
    bool UseGlow,
    bool SupportsDecorativeAnimation,
    string HeaderPrefix)
{
    public LcdThemeDescriptor ToDescriptor() => new(
        Style,
        DisplayNameIt,
        DisplayNameEn,
        Background,
        BackgroundAlt,
        CardBackground,
        CardBorder,
        TrackColor,
        PrimaryAccent,
        SecondaryAccent,
        TextPrimary,
        TextMuted,
        BadgeForeground,
        EqStart,
        EqEnd,
        GlowColor,
        CornerRadius,
        BorderWidth,
        FrameStyle,
        BackdropMotif,
        SegmentedArcs,
        UseGlow,
        Typography.IsMonospace,
        HeaderPrefix);
}
