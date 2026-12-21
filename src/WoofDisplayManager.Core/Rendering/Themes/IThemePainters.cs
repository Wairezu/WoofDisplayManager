using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

public interface IBackgroundPainter
{
    /// <summary>
    /// Draws the procedural theme background. Returns true if the background actively animates
    /// (always false when <paramref name="allowDecorativeAnimation"/> is false, e.g. in Gaming performance mode).
    /// </summary>
    bool DrawBackground(
        SKCanvas canvas,
        int width,
        int height,
        ThemeDesignTokens tokens,
        TimeSpan elapsed,
        bool allowDecorativeAnimation);
}

public interface ICardFramePainter
{
    void DrawCard(
        SKCanvas canvas,
        SKRect rect,
        ThemeDesignTokens tokens,
        byte fillAlpha = 232,
        SKColor? borderOverride = null);
}

public interface IGaugePainter
{
    void DrawThermalGauge(
        SKCanvas canvas,
        SKRect cardRect,
        ThemeDesignTokens tokens,
        string label,
        float tempC,
        float loadPercent,
        SKColor fillColor,
        float radius,
        float strokeWidth,
        SKFont fontLabel,
        SKFont fontTemp,
        SKFont fontMicro,
        SKPaint textPaint,
        TimeSpan elapsed,
        bool allowDecorativeAnimation);
}

public interface ISpectrumPainter
{
    void DrawSpectrum(
        SKCanvas canvas,
        float x,
        float baselineY,
        float width,
        float maxHeight,
        int bars,
        ReadOnlySpan<float> spectrumBands,
        bool isPlaying,
        ThemeDesignTokens tokens,
        SKColor startColor,
        SKColor endColor,
        TimeSpan elapsed);
}

public interface IWeatherScenePainter
{
    /// <summary>
    /// Draws a theme-coherent weather scene backdrop (sun/moon/clouds/rain/snow/fog styled to the active theme).
    /// Returns true if decorative weather animation is active.
    /// </summary>
    bool DrawWeatherScene(
        SKCanvas canvas,
        int width,
        int height,
        WeatherSnapshot weather,
        ThemeDesignTokens tokens,
        TimeSpan elapsed,
        bool allowDecorativeAnimation);
}
