using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Lightweight baseline renderer used in Milestone 1 before the full 3-mode renderer is attached.
/// </summary>
public sealed class PreviewTestRenderer : IFrameRenderer
{
    private readonly SKPaint _bgPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _accentPaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 2f };
    private readonly SKPaint _textPaint = new() { IsAntialias = true, Color = SKColors.White };
    private readonly SKPaint _mutedPaint = new() { IsAntialias = true, Color = new SKColor(0xA0, 0xAC, 0xC0) };
    private readonly SKFont _titleFont = new(SKTypeface.Default, 18f) { Edging = SKFontEdging.Antialias };
    private readonly SKFont _clockFont = new(SKTypeface.Default, 42f) { Edging = SKFontEdging.Antialias };
    private readonly SKFont _subFont = new(SKTypeface.Default, 13f) { Edging = SKFontEdging.Antialias };

    public bool RenderFrame(SKCanvas canvas, int logicalWidth, int logicalHeight, AppConfig config, DisplayMode effectiveMode, TimeSpan elapsed)
    {
        var accent = SKColor.TryParse(config.Display.AccentColorHex, out var parsed)
            ? parsed
            : new SKColor(0x00, 0xD4, 0xFF);

        _bgPaint.Color = new SKColor(0x0D, 0x11, 0x17);
        canvas.DrawRect(0, 0, logicalWidth, logicalHeight, _bgPaint);

        _accentPaint.Color = accent;
        canvas.DrawRoundRect(new SKRoundRect(new SKRect(8, 8, logicalWidth - 8, logicalHeight - 8), 10, 10), _accentPaint);

        _textPaint.Color = accent;
        canvas.DrawText("WoofDisplayManager", logicalWidth / 2f, 38, SKTextAlign.Center, _titleFont, _textPaint);

        _textPaint.Color = SKColors.White;
        var now = DateTime.Now;
        canvas.DrawText(now.ToString("HH:mm:ss"), logicalWidth / 2f, logicalHeight / 2f + 12, SKTextAlign.Center, _clockFont, _textPaint);

        var modeLabel = $"{effectiveMode} • {config.Display.ThemeStyle}";
        canvas.DrawText(modeLabel, logicalWidth / 2f, logicalHeight - 36, SKTextAlign.Center, _subFont, _mutedPaint);
        canvas.DrawText("Thermalright 0402:3922 • 320×240", logicalWidth / 2f, logicalHeight - 18, SKTextAlign.Center, _subFont, _mutedPaint);

        return false;
    }

    public void Dispose()
    {
        _bgPaint.Dispose();
        _accentPaint.Dispose();
        _textPaint.Dispose();
        _mutedPaint.Dispose();
        _titleFont.Dispose();
        _clockFont.Dispose();
        _subFont.Dispose();
    }
}
