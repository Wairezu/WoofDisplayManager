using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// WOOF Visual Theme Engine 2.0: composes ThemeDesignTokens with modular zero-allocation painters
/// (Background, CardFrame, Gauge, Spectrum, WeatherScene) and cached system font typefaces.
/// </summary>
public sealed class WoofVisualThemeEngine : IDisposable
{
    private readonly LcdThemePainter _backdropAndCardCore = new();
    private readonly WoofThemeIconPainter _iconPainter = new();
    private readonly WoofGaugePainter _gaugePainter;
    private readonly WoofSpectrumPainter _spectrumPainter = new();
    private readonly Dictionary<(string Family, bool Bold), SKTypeface> _typefaceCache = new();
    private readonly SKPaint _weatherFill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _weatherStroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };

    public WoofVisualThemeEngine()
    {
        _gaugePainter = new WoofGaugePainter(_iconPainter);
    }

    public IReadOnlyList<ThemeDesignTokens> All => WoofThemeRegistry.All;

    public IGaugePainter GaugePainter => _gaugePainter;
    public ISpectrumPainter SpectrumPainter => _spectrumPainter;
    public WoofThemeIconPainter IconPainter => _iconPainter;

    public ThemeDesignTokens Resolve(LcdThemeStyle style, string? userAccentHex) =>
        WoofThemeRegistry.Resolve(style, userAccentHex);

    public SKTypeface GetTypeface(ThemeTypography typography, bool bold)
    {
        var key = (typography.PrimaryFontFamily, bold);
        if (_typefaceCache.TryGetValue(key, out var cached))
            return cached;

        var fontStyle = bold ? SKFontStyle.Bold : SKFontStyle.Normal;
        var tf = SKTypeface.FromFamilyName(typography.PrimaryFontFamily, fontStyle)
            ?? SKTypeface.FromFamilyName(typography.SecondaryFontFamily, fontStyle)
            ?? SKTypeface.Default;

        _typefaceCache[key] = tf;
        return tf;
    }

    /// <summary>
    /// Draws the procedural theme background. When <paramref name="allowDecorativeAnimation"/> is false
    /// (e.g., Gaming performance mode), freezes elapsed time to zero and returns false so no extra
    /// animation frames are requested.
    /// </summary>
    public bool DrawBackground(
        SKCanvas canvas,
        int width,
        int height,
        ThemeDesignTokens tokens,
        TimeSpan elapsed,
        bool allowDecorativeAnimation)
    {
        TimeSpan effectiveElapsed = allowDecorativeAnimation ? elapsed : TimeSpan.Zero;
        bool animated = _backdropAndCardCore.DrawBackdrop(canvas, width, height, tokens.ToDescriptor(), effectiveElapsed);
        return allowDecorativeAnimation && animated;
    }

    public void DrawCard(
        SKCanvas canvas,
        SKRect rect,
        ThemeDesignTokens tokens,
        byte fillAlpha = 232,
        SKColor? borderOverride = null)
    {
        _backdropAndCardCore.DrawThemedCard(canvas, rect, tokens.ToDescriptor(), fillAlpha, borderOverride);
    }

    /// <summary>
    /// Draws a theme-styled decorative weather atmosphere overlay on top of the theme backdrop
    /// for non-Outrun themes when no custom user wallpaper is active.
    /// </summary>
    public bool DrawWeatherAtmosphere(
        SKCanvas canvas,
        int width,
        int height,
        WeatherSnapshot weather,
        ThemeDesignTokens tokens,
        TimeSpan elapsed,
        bool allowDecorativeAnimation)
    {
        if (!weather.HasData)
            return false;

        int code = weather.WeatherCode;
        bool isRain = code is (>= 51 and <= 67) or (>= 80 and <= 82) or (>= 95 and <= 99);
        bool isSnow = code is (>= 71 and <= 77) or 85 or 86;
        bool isFog = code is 45 or 48;
        bool isPixel = tokens.WeatherStyle == ThemeWeatherStyle.Retro8BitPixelSky;

        float phase = allowDecorativeAnimation ? (float)elapsed.TotalSeconds : 0f;

        if (isRain)
        {
            _weatherStroke.IsAntialias = !isPixel;
            _weatherStroke.Color = tokens.SecondaryAccent.WithAlpha(85);
            _weatherStroke.StrokeWidth = isPixel ? 2f : 1.2f;
            for (int i = 0; i < 16; i++)
            {
                float rx = (i * 23f + phase * 38f) % (width + 20f) - 10f;
                float ry = (i * 37f + phase * 110f) % (height + 20f) - 10f;
                canvas.DrawLine(rx, ry, rx - (isPixel ? 0f : 4f), ry + 11f, _weatherStroke);
            }
            _weatherStroke.IsAntialias = true;
            return allowDecorativeAnimation;
        }

        if (isSnow)
        {
            _weatherFill.IsAntialias = !isPixel;
            _weatherFill.Color = tokens.TextPrimary.WithAlpha(115);
            for (int i = 0; i < 18; i++)
            {
                float sx = (i * 29f + MathF.Sin(phase + i) * 7f + width) % width;
                float sy = (i * 41f + phase * 26f) % height;
                if (isPixel)
                    canvas.DrawRect(MathF.Round(sx), MathF.Round(sy), 3f, 3f, _weatherFill);
                else
                    canvas.DrawCircle(sx, sy, (i % 2) + 1.5f, _weatherFill);
            }
            _weatherFill.IsAntialias = true;
            return allowDecorativeAnimation;
        }

        if (isFog)
        {
            _weatherFill.Color = tokens.TextMuted.WithAlpha(24);
            canvas.DrawRect(0, height * 0.42f, width, 16f, _weatherFill);
            canvas.DrawRect(0, height * 0.56f, width, 14f, _weatherFill);
            return false;
        }

        return false;
    }

    public void Dispose()
    {
        _backdropAndCardCore.Dispose();
        _iconPainter.Dispose();
        _gaugePainter.Dispose();
        _spectrumPainter.Dispose();
        _weatherFill.Dispose();
        _weatherStroke.Dispose();
        foreach (var tf in _typefaceCache.Values)
            tf.Dispose();
        _typefaceCache.Clear();
    }
}
