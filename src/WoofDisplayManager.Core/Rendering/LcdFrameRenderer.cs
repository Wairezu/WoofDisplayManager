using System.Globalization;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Full zero-allocation-per-frame SkiaSharp LCD renderer implementing 3 Display Modes x 2 Visual Presets
/// (Clean &amp; Modern, Gaming / Cyberpunk) with customizable accent color, animated GIF backgrounds,
/// cached Gaussian-blurred album art, marquee scrolling, and custom vector weather icons.
/// </summary>
public sealed class LcdFrameRenderer : IFrameRenderer
{
    private static readonly CultureInfo ItalianCulture = CultureInfo.GetCultureInfo("it-IT");

    private readonly Func<HardwareSnapshot> _hardwareProvider;
    private readonly Func<FpsSnapshot> _fpsProvider;
    private readonly Func<MediaSnapshot> _mediaProvider;
    private readonly Func<WeatherSnapshot> _weatherProvider;

    private readonly GifFramePlayer _gamingBgPlayer = new();
    private readonly GifFramePlayer _ambientBgPlayer = new();

    // Cached album art bitmaps (regenerated when track OR delayed ThumbnailBytes changes)
    private string _cachedTrackKey = string.Empty;
    private byte[]? _cachedThumbnailRef;
    private int _cachedArtW;
    private int _cachedArtH;
    private SKBitmap? _cachedCoverThumb;
    private SKBitmap? _cachedBlurredBg;
    private double _marqueeStartSeconds;

    // Reusable SkiaSharp resources (zero per-frame allocations)
    private readonly SKTypeface _regularTypeface;
    private readonly SKTypeface _boldTypeface;

    private readonly SKFont _fontHero;
    private readonly SKFont _fontGaugeTemp;
    private readonly SKFont _fontBig;
    private readonly SKFont _fontMetric;
    private readonly SKFont _fontClockCompact;
    private readonly SKFont _fontTitle;
    private readonly SKFont _fontBody;
    private readonly SKFont _fontSmall;
    private readonly SKFont _fontTiny;
    private readonly SKFont _fontMicro;

    private readonly SKPaint _fillPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _strokePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPaint _textPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPath _scratchPath = new();

    private static readonly SKColor LemonVioletBg = new(0x12, 0x0E, 0x1B);
    private static readonly SKColor LemonVioletCard = new(0x1C, 0x15, 0x2B);
    private static readonly SKColor LemonVioletBorder = new(0x3A, 0x2C, 0x59);
    private static readonly SKColor LemonVioletTrack = new(0x2B, 0x1F, 0x44);
    private static readonly SKColor LemonVioletSecondary = new(0xB5, 0x6B, 0xFF);
    private static readonly SKColor LemonVioletText = new(0xF7, 0xF5, 0xFF);
    private static readonly SKColor LemonVioletMuted = new(0xB6, 0xAC, 0xD0);

    private bool _disposed;

    public LcdFrameRenderer(
        HardwareMonitorService hardwareService,
        FpsMonitorService fpsService,
        MediaSmtcService mediaService,
        WeatherService weatherService)
        : this(
            () => hardwareService.Current,
            () => fpsService.Current,
            () => mediaService.Current,
            () => weatherService.Current)
    {
    }

    public LcdFrameRenderer(
        Func<HardwareSnapshot> hardwareProvider,
        Func<FpsSnapshot> fpsProvider,
        Func<MediaSnapshot> mediaProvider,
        Func<WeatherSnapshot> weatherProvider)
    {
        _hardwareProvider = hardwareProvider;
        _fpsProvider = fpsProvider;
        _mediaProvider = mediaProvider;
        _weatherProvider = weatherProvider;

        _regularTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal) ?? SKTypeface.Default;
        _boldTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

        _fontHero = new SKFont(_boldTypeface, 52f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontGaugeTemp = new SKFont(_boldTypeface, 34f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontBig = new SKFont(_boldTypeface, 30f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontMetric = new SKFont(_boldTypeface, 24f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontClockCompact = new SKFont(_boldTypeface, 22f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontTitle = new SKFont(_boldTypeface, 16f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontBody = new SKFont(_regularTypeface, 13f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontSmall = new SKFont(_boldTypeface, 11.5f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontTiny = new SKFont(_boldTypeface, 10f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontMicro = new SKFont(_boldTypeface, 8.5f) { Edging = SKFontEdging.Antialias, Subpixel = true };
    }

    public bool RenderFrame(SKCanvas canvas, int w, int h, AppConfig config, DisplayMode effectiveMode, TimeSpan elapsed)
    {
        canvas.ResetMatrix();
        _fillPaint.BlendMode = SKBlendMode.Src;
        _fillPaint.Color = SKColors.Black;
        canvas.DrawRect(0, 0, w, h, _fillPaint);
        _fillPaint.BlendMode = SKBlendMode.SrcOver;

        var accent = ParseColor(config.Display.AccentColorHex, new SKColor(0xF4, 0xF7, 0x38));
        bool cyberpunk = config.Display.Style == VisualStyle.GamingCyberpunk;

        return effectiveMode switch
        {
            DisplayMode.GamingResources => RenderGamingMode(canvas, w, h, config, accent, cyberpunk, elapsed),
            DisplayMode.MusicNowPlaying => RenderMusicMode(canvas, w, h, config, accent, cyberpunk, elapsed),
            DisplayMode.AmbientWeather => RenderAmbientMode(canvas, w, h, config, accent, cyberpunk, elapsed),
            _ => RenderGamingMode(canvas, w, h, config, accent, cyberpunk, elapsed)
        };
    }

    // =========================================================================
    // MODE 1: GAMING & RESOURCES — EDGE-TO-EDGE SYSTEM HUD (320×240 & 240×320)
    // =========================================================================
    private bool RenderGamingMode(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor accent, bool cyberpunk, TimeSpan elapsed)
    {
        bool hasCustomBg = !string.IsNullOrWhiteSpace(config.Display.GamingBackgroundPath);
        bool animated = DrawBackground(
            canvas, w, h,
            _gamingBgPlayer,
            config.Display.GamingBackgroundPath,
            config.Display.GamingBackgroundColorHex,
            config.Display.BackgroundOverlayOpacity,
            elapsed);

        var hw = _hardwareProvider();
        var fps = _fpsProvider();
        var weather = _weatherProvider();
        var now = DateTime.Now;
        byte cardAlpha = hasCustomBg ? (byte)205 : (byte)245;

        bool isPortrait = h > w;

        if (!isPortrait)
        {
            // Exact edge-to-edge 320x240 layout: outer pad 4px, inter-card gap 4px
            // Row 1 (y: 4, h: 140): GPU (left 154x140) + CPU (right 154x140)
            const float pad = 4f;
            const float gap = 4f;
            float topH = 140f;
            float halfW = (w - pad * 2f - gap) / 2f; // 154px at w=320

            var gpuRect = new SKRect(pad, pad, pad + halfW, pad + topH);
            var cpuRect = new SKRect(gpuRect.Right + gap, pad, w - pad, pad + topH);

            DrawSemicircleGaugeCard(
                canvas, gpuRect, "GPU", hw.GpuTempC, hw.GpuLoadPercent,
                accent, LemonVioletSecondary, cardAlpha, cyberpunk, radius: 52f, strokeWidth: 11f);

            DrawSemicircleGaugeCard(
                canvas, cpuRect, "CPU", hw.CpuTempC, hw.CpuLoadPercent,
                accent, LemonVioletSecondary, cardAlpha, cyberpunk, radius: 52f, strokeWidth: 11f);

            // Row 2 (y: 148, h: 88): FPS (82px) + RAM (134px) + Clock/Weather/Date (88px)
            float bottomTop = pad + topH + gap; // 148
            float bottomBottom = h - pad;       // 236 (h=88 at h=240)
            float fpsW = 82f;
            float ramW = 134f;
            float fpsRight = pad + fpsW;                     // 86
            float ramLeft = fpsRight + gap;                  // 90
            float ramRight = ramLeft + ramW;                 // 224
            float clockLeft = ramRight + gap;                // 228
            float clockRight = w - pad;                      // 316 (w=88 at w=320)

            DrawHudFpsCard(canvas, new SKRect(pad, bottomTop, fpsRight, bottomBottom), fps, accent, cardAlpha, cyberpunk);
            DrawHudRamCard(canvas, new SKRect(ramLeft, bottomTop, ramRight, bottomBottom), hw, accent, cardAlpha, cyberpunk);
            DrawHudClockWeatherDateCard(canvas, new SKRect(clockLeft, bottomTop, clockRight, bottomBottom), now, weather, config.Weather.UseFahrenheit, accent, cardAlpha, cyberpunk);
        }
        else
        {
            // Portrait 240x320 adaptation of the same edge-to-edge semicircle HUD
            const float pad = 4f;
            const float gap = 4f;
            float halfW = (w - pad * 2f - gap) / 2f; // 114px
            float row1H = 122f;
            float row2Top = pad + row1H + gap;
            float row2H = 86f;
            float row3Top = row2Top + row2H + gap;

            DrawSemicircleGaugeCard(
                canvas, new SKRect(pad, pad, pad + halfW, pad + row1H),
                "GPU", hw.GpuTempC, hw.GpuLoadPercent,
                accent, LemonVioletSecondary, cardAlpha, cyberpunk, radius: 40f, strokeWidth: 9.5f);

            DrawSemicircleGaugeCard(
                canvas, new SKRect(pad + halfW + gap, pad, w - pad, pad + row1H),
                "CPU", hw.CpuTempC, hw.CpuLoadPercent,
                accent, LemonVioletSecondary, cardAlpha, cyberpunk, radius: 40f, strokeWidth: 9.5f);

            DrawHudRamCard(canvas, new SKRect(pad, row2Top, w - pad, row2Top + row2H), hw, accent, cardAlpha, cyberpunk);

            float fpsW = 104f;
            DrawHudFpsCard(canvas, new SKRect(pad, row3Top, pad + fpsW, h - pad), fps, accent, cardAlpha, cyberpunk);
            DrawHudClockWeatherDateCard(canvas, new SKRect(pad + fpsW + gap, row3Top, w - pad, h - pad), now, weather, config.Weather.UseFahrenheit, accent, cardAlpha, cyberpunk);
        }

        return animated;
    }

    private void DrawSemicircleGaugeCard(
        SKCanvas canvas,
        SKRect rect,
        string label,
        float tempC,
        float loadPercent,
        SKColor accent,
        SKColor secondary,
        byte cardAlpha,
        bool cyberpunk,
        float radius,
        float strokeWidth)
    {
        DrawHudCardBackground(canvas, rect, accent, secondary, cardAlpha, cyberpunk);

        // Header: Label top-left, Usage % top-right
        _textPaint.Color = secondary;
        canvas.DrawText(label, rect.Left + 10f, rect.Top + 17f, SKTextAlign.Left, _fontSmall, _textPaint);

        _textPaint.Color = accent;
        canvas.DrawText($"{Math.Clamp(loadPercent, 0f, 100f):0}%", rect.Right - 10f, rect.Top + 17f, SKTextAlign.Right, _fontSmall, _textPaint);

        // Large semicircle gauge: 165° to 375° (210° sweep across top)
        float cx = rect.MidX;
        float cy = rect.Top + rect.Height * 0.625f;
        float clampedRadius = Math.Min(radius, Math.Min(rect.Width * 0.5f - strokeWidth - 5f, cy - rect.Top - 22f));
        var arcRect = new SKRect(cx - clampedRadius, cy - clampedRadius, cx + clampedRadius, cy + clampedRadius);

        const float startAngle = 165f;
        const float totalSweep = 210f;
        float fraction = Math.Clamp(loadPercent / 100f, 0f, 1f);
        SKColor fillColor = GetHudArcColor(tempC, accent);

        if (cyberpunk)
        {
            // Segmented arc gauge with neon glow
            const int segments = 18;
            const float segGapDeg = 3.2f;
            float segSpan = (totalSweep - segGapDeg * (segments - 1)) / segments;
            int activeSegments = (int)Math.Round(fraction * segments);

            _strokePaint.StrokeCap = SKStrokeCap.Butt;

            for (int i = 0; i < segments; i++)
            {
                float a0 = startAngle + i * (segSpan + segGapDeg);
                bool lit = i < activeSegments;

                if (lit)
                {
                    _strokePaint.Color = fillColor.WithAlpha(65);
                    _strokePaint.StrokeWidth = strokeWidth + 4f;
                    canvas.DrawArc(arcRect, a0, segSpan, false, _strokePaint);

                    _strokePaint.Color = fillColor;
                    _strokePaint.StrokeWidth = strokeWidth;
                    canvas.DrawArc(arcRect, a0, segSpan, false, _strokePaint);
                }
                else
                {
                    _strokePaint.Color = LemonVioletTrack;
                    _strokePaint.StrokeWidth = strokeWidth;
                    canvas.DrawArc(arcRect, a0, segSpan, false, _strokePaint);
                }
            }

            _strokePaint.StrokeCap = SKStrokeCap.Round;
        }
        else
        {
            // Clean & Modern: thick smooth semicircle arc with rounded caps
            _strokePaint.StrokeCap = SKStrokeCap.Round;
            _strokePaint.StrokeWidth = strokeWidth;
            _strokePaint.Color = LemonVioletTrack;
            canvas.DrawArc(arcRect, startAngle, totalSweep, false, _strokePaint);

            float activeSweep = totalSweep * fraction;
            if (activeSweep > 0.5f)
            {
                // Soft violet/accent underglow
                _strokePaint.Color = secondary.WithAlpha(48);
                _strokePaint.StrokeWidth = strokeWidth + 3.5f;
                canvas.DrawArc(arcRect, startAngle, activeSweep, false, _strokePaint);

                _strokePaint.Color = fillColor;
                _strokePaint.StrokeWidth = strokeWidth;
                canvas.DrawArc(arcRect, startAngle, activeSweep, false, _strokePaint);
            }
        }

        // Large bold temperature centered inside semicircle + "CELSIUS" sub-label
        string tempText = tempC > 0 ? $"{tempC:0}°" : "--°";
        var tempFont = clampedRadius >= 46f ? _fontGaugeTemp : _fontMetric;
        _textPaint.Color = LemonVioletText;
        canvas.DrawText(tempText, cx + 2f, cy + (clampedRadius >= 46f ? 8f : 6f), SKTextAlign.Center, tempFont, _textPaint);

        _textPaint.Color = LemonVioletMuted;
        canvas.DrawText("CELSIUS", cx, cy + (clampedRadius >= 46f ? 22f : 18f), SKTextAlign.Center, _fontMicro, _textPaint);
    }

    private void DrawHudFpsCard(
        SKCanvas canvas, SKRect rect, FpsSnapshot fps, SKColor accent, byte cardAlpha, bool cyberpunk)
    {
        bool active = fps.IsGameActive && fps.CurrentFps > 0;
        DrawHudCardBackground(canvas, rect, active ? accent : LemonVioletBorder, LemonVioletSecondary, cardAlpha, cyberpunk);

        _textPaint.Color = active ? accent : LemonVioletSecondary;
        canvas.DrawText("FPS", rect.MidX, rect.Top + 17f, SKTextAlign.Center, _fontSmall, _textPaint);

        string fpsVal = active ? $"{fps.CurrentFps}" : "--";
        var numFont = fpsVal.Length >= 4 ? _fontMetric : _fontBig;
        _textPaint.Color = active ? accent : LemonVioletMuted.WithAlpha(150);
        canvas.DrawText(fpsVal, rect.MidX, rect.MidY + 11f, SKTextAlign.Center, numFont, _textPaint);

        _textPaint.Color = active ? LemonVioletText.WithAlpha(180) : LemonVioletMuted.WithAlpha(125);
        canvas.DrawText(active ? fps.Source.ToUpperInvariant() : "IDLE", rect.MidX, rect.Bottom - 9f, SKTextAlign.Center, _fontMicro, _textPaint);
    }

    private void DrawHudRamCard(
        SKCanvas canvas, SKRect rect, HardwareSnapshot hw, SKColor accent, byte cardAlpha, bool cyberpunk)
    {
        DrawHudCardBackground(canvas, rect, accent, LemonVioletSecondary, cardAlpha, cyberpunk);

        // Top-left: RAM, Top-right: GB used / total
        _textPaint.Color = LemonVioletSecondary;
        canvas.DrawText("RAM", rect.Left + 9f, rect.Top + 17f, SKTextAlign.Left, _fontSmall, _textPaint);

        string gbText = hw.RamTotalGb > 0.1f
            ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0} GB", hw.RamUsedGb, hw.RamTotalGb)
            : "-- GB";
        _textPaint.Color = LemonVioletText;
        canvas.DrawText(gbText, rect.Right - 9f, rect.Top + 17f, SKTextAlign.Right, _fontTiny, _textPaint);

        // Center: thick horizontal rounded (Clean) or segmented (Cyberpunk) progress bar
        float barTop = rect.Top + 32f;
        float barH = 12f;
        var trackRect = new SKRect(rect.Left + 9f, barTop, rect.Right - 9f, barTop + barH);
        float ramFrac = Math.Clamp(hw.RamLoadPercent / 100f, 0f, 1f);

        if (cyberpunk)
        {
            const int blocks = 12;
            const float blockGap = 2.5f;
            float blockW = (trackRect.Width - blockGap * (blocks - 1)) / blocks;
            int litBlocks = (int)Math.Round(ramFrac * blocks);

            for (int i = 0; i < blocks; i++)
            {
                float bx = trackRect.Left + i * (blockW + blockGap);
                var bRect = new SKRect(bx, trackRect.Top, bx + blockW, trackRect.Bottom);
                if (i < litBlocks)
                {
                    _fillPaint.Color = accent.WithAlpha(55);
                    canvas.DrawRect(new SKRect(bRect.Left - 1, bRect.Top - 1, bRect.Right + 1, bRect.Bottom + 1), _fillPaint);
                    _fillPaint.Color = i >= blocks - 2 ? LemonVioletSecondary : accent;
                }
                else
                {
                    _fillPaint.Color = LemonVioletTrack;
                }
                canvas.DrawRect(bRect, _fillPaint);
            }
        }
        else
        {
            _fillPaint.Color = LemonVioletTrack;
            canvas.DrawRoundRect(trackRect, 6f, 6f, _fillPaint);

            float fillW = trackRect.Width * ramFrac;
            if (fillW >= 2f)
            {
                float clampedFillW = Math.Max(10f, fillW);
                var fillRect = new SKRect(trackRect.Left, trackRect.Top, Math.Min(trackRect.Right, trackRect.Left + clampedFillW), trackRect.Bottom);
                _fillPaint.Color = accent;
                canvas.DrawRoundRect(fillRect, 6f, 6f, _fillPaint);
            }
        }

        // Bottom-left: large bold % usage
        _textPaint.Color = LemonVioletText;
        canvas.DrawText($"{Math.Clamp(hw.RamLoadPercent, 0f, 100f):0}%", rect.Left + 9f, rect.Bottom - 11f, SKTextAlign.Left, _fontMetric, _textPaint);

        _textPaint.Color = LemonVioletMuted;
        canvas.DrawText("MEM", rect.Right - 9f, rect.Bottom - 12f, SKTextAlign.Right, _fontMicro, _textPaint);
    }

    private void DrawHudClockWeatherDateCard(
        SKCanvas canvas,
        SKRect rect,
        DateTime now,
        WeatherSnapshot weather,
        bool useFahrenheit,
        SKColor accent,
        byte cardAlpha,
        bool cyberpunk)
    {
        DrawHudCardBackground(canvas, rect, accent, LemonVioletSecondary, cardAlpha, cyberpunk);

        // Top: Large readable Clock (HH:mm)
        _textPaint.Color = LemonVioletText;
        canvas.DrawText(now.ToString("HH:mm", CultureInfo.InvariantCulture), rect.MidX, rect.Top + 26f, SKTextAlign.Center, _fontClockCompact, _textPaint);

        // Middle: Compact vector weather icon + temperature
        double tempVal = useFahrenheit ? weather.TemperatureC * 9.0 / 5.0 + 32.0 : weather.TemperatureC;
        string unit = useFahrenheit ? "°F" : "°C";
        string weatherText = weather.HasData ? $"{tempVal:0}{unit}" : "--°C";

        float rowCy = rect.Top + 50f;
        float textW = _fontSmall.MeasureText(weatherText);
        float iconW = 18f;
        float totalW = iconW + 4f + textW;
        float startX = rect.MidX - totalW * 0.5f;

        canvas.Save();
        canvas.Translate(startX + iconW * 0.5f, rowCy);
        canvas.Scale(0.46f, 0.46f);
        DrawWeatherIcon(canvas, 0f, 0f, weather.WeatherCode, weather.IsDay, accent);
        canvas.Restore();

        _textPaint.Color = accent;
        canvas.DrawText(weatherText, startX + iconW + 4f, rowCy + 4.5f, SKTextAlign.Left, _fontSmall, _textPaint);

        // Bottom: Date strictly in DD/MM/YY format (e.g. 17/12/26)
        string dateText = now.ToString("dd/MM/yy", CultureInfo.InvariantCulture);
        _textPaint.Color = LemonVioletMuted;
        canvas.DrawText(dateText, rect.MidX, rect.Bottom - 10f, SKTextAlign.Center, _fontSmall, _textPaint);
    }

    private void DrawHudCardBackground(
        SKCanvas canvas, SKRect rect, SKColor accent, SKColor secondary, byte alpha, bool cyberpunk)
    {
        if (cyberpunk)
        {
            const float cut = 7f;
            _scratchPath.Reset();
            _scratchPath.MoveTo(rect.Left + cut, rect.Top);
            _scratchPath.LineTo(rect.Right, rect.Top);
            _scratchPath.LineTo(rect.Right, rect.Bottom - cut);
            _scratchPath.LineTo(rect.Right - cut, rect.Bottom);
            _scratchPath.LineTo(rect.Left, rect.Bottom);
            _scratchPath.LineTo(rect.Left, rect.Top + cut);
            _scratchPath.Close();

            _fillPaint.Color = LemonVioletCard.WithAlpha(alpha);
            canvas.DrawPath(_scratchPath, _fillPaint);

            _strokePaint.StrokeCap = SKStrokeCap.Square;
            _strokePaint.Color = secondary.WithAlpha(155);
            _strokePaint.StrokeWidth = 1.1f;
            canvas.DrawPath(_scratchPath, _strokePaint);

            // Glowing corner ticks
            const float tick = 9f;
            _strokePaint.Color = accent.WithAlpha(220);
            _strokePaint.StrokeWidth = 1.8f;
            canvas.DrawLine(rect.Left + cut, rect.Top, rect.Left + cut + tick, rect.Top, _strokePaint);
            canvas.DrawLine(rect.Right - cut - tick, rect.Bottom, rect.Right - cut, rect.Bottom, _strokePaint);
            _strokePaint.StrokeCap = SKStrokeCap.Round;
        }
        else
        {
            _fillPaint.Color = LemonVioletCard.WithAlpha(alpha);
            canvas.DrawRoundRect(rect, 10f, 10f, _fillPaint);

            _strokePaint.Color = LemonVioletBorder;
            _strokePaint.StrokeWidth = 1f;
            canvas.DrawRoundRect(rect, 10f, 10f, _strokePaint);
        }
    }

    private static SKColor GetHudArcColor(float tempC, SKColor accent) => tempC switch
    {
        >= 84f => new SKColor(0xEF, 0x44, 0x44), // Red hot alert
        >= 75f => new SKColor(0xF5, 0x9E, 0x0B), // Warm amber alert
        _ => accent
    };

    // =========================================================================
    // MODE 2: MUSIC (NOW PLAYING)
    // =========================================================================
    private bool RenderMusicMode(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor userAccent, bool cyberpunk, TimeSpan elapsed)
    {
        var media = _mediaProvider();
        EnsureAlbumArtCached(media, w, h, elapsed);

        var accent = ParseColor(media.DominantColorHex, userAccent);

        // Background: blurred darkened album cover (cached per track!) or dark gradient fallback
        if (_cachedBlurredBg is not null)
        {
            canvas.DrawBitmap(_cachedBlurredBg, 0, 0);
        }
        else
        {
            _fillPaint.Color = new SKColor(0x0F, 0x13, 0x1D);
            canvas.DrawRect(0, 0, w, h, _fillPaint);
        }

        if (cyberpunk)
        {
            DrawCyberpunkFrame(canvas, w, h, accent);
        }

        bool isPortrait = h > w;
        bool needsAnimation = false;

        if (!isPortrait)
        {
            // Landscape 320x240: Cover art on left (124x124), title/artist/status on right
            float artSize = 124f;
            float artX = 16f;
            float artY = (h - artSize) * 0.5f;
            var artRect = new SKRect(artX, artY, artX + artSize, artY + artSize);
            DrawAlbumArtBox(canvas, artRect, accent, cyberpunk);

            float textX = artRect.Right + 16f;
            float textMaxW = w - textX - 14f;

            // Play / Pause pill + time
            DrawPlaybackIndicator(canvas, textX, artY + 4, media.IsPlaying, accent);
            _textPaint.Color = new SKColor(255, 255, 255, 175);
            canvas.DrawText(DateTime.Now.ToString("HH:mm"), w - 14, artY + 16, SKTextAlign.Right, _fontSmall, _textPaint);

            // Title (marquee if overflows)
            needsAnimation = DrawMarqueeText(canvas, media.Title, textX, artY + 56, textMaxW, _fontTitle, SKColors.White, elapsed);

            // Artist
            _textPaint.Color = new SKColor(0xCB, 0xD5, 0xE1);
            DrawEllipsizedText(canvas, media.Artist, textX, artY + 78, textMaxW, _fontBody, _textPaint);

            // Album
            if (!string.IsNullOrWhiteSpace(media.AlbumTitle))
            {
                _textPaint.Color = new SKColor(0x94, 0xA3, 0xB8);
                DrawEllipsizedText(canvas, media.AlbumTitle, textX, artY + 98, textMaxW, _fontTiny, _textPaint);
            }

            // Bottom subtle equalizer / accent bar
            DrawMusicAccentBar(canvas, textX, artRect.Bottom - 8, textMaxW, media.IsPlaying, accent, elapsed);
            if (media.IsPlaying && cyberpunk)
                needsAnimation = true;
        }
        else
        {
            // Portrait 240x320: Centered cover art top, title/artist below
            float artSize = 148f;
            var artRect = new SKRect((w - artSize) / 2f, 22, (w + artSize) / 2f, 22 + artSize);
            DrawAlbumArtBox(canvas, artRect, accent, cyberpunk);

            float textX = 16f;
            float textMaxW = w - 32f;
            needsAnimation = DrawMarqueeText(canvas, media.Title, textX, artRect.Bottom + 34, textMaxW, _fontTitle, SKColors.White, elapsed);

            _textPaint.Color = new SKColor(0xCB, 0xD5, 0xE1);
            DrawEllipsizedText(canvas, media.Artist, textX, artRect.Bottom + 56, textMaxW, _fontBody, _textPaint);

            DrawPlaybackIndicator(canvas, textX, h - 34, media.IsPlaying, accent);
            _textPaint.Color = new SKColor(255, 255, 255, 180);
            canvas.DrawText(DateTime.Now.ToString("HH:mm"), w - 16, h - 22, SKTextAlign.Right, _fontSmall, _textPaint);
        }

        return needsAnimation;
    }

    private void EnsureAlbumArtCached(MediaSnapshot media, int w, int h, TimeSpan elapsed)
    {
        bool sameTrack = string.Equals(_cachedTrackKey, media.TrackKey, StringComparison.Ordinal);
        if (sameTrack
            && _cachedArtW == w && _cachedArtH == h
            && ReferenceEquals(_cachedThumbnailRef, media.ThumbnailBytes))
        {
            return;
        }

        _cachedTrackKey = media.TrackKey;
        _cachedThumbnailRef = media.ThumbnailBytes;
        _cachedArtW = w;
        _cachedArtH = h;
        if (!sameTrack)
            _marqueeStartSeconds = elapsed.TotalSeconds;

        _cachedCoverThumb?.Dispose();
        _cachedCoverThumb = null;
        _cachedBlurredBg?.Dispose();
        _cachedBlurredBg = null;

        if (media.ThumbnailBytes is not { Length: > 0 })
            return;

        try
        {
            using var decoded = SKBitmap.Decode(media.ThumbnailBytes);
            if (decoded is null)
                return;

            // 1. Crisp 148x148 thumbnail
            _cachedCoverThumb = new SKBitmap(new SKImageInfo(148, 148, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(_cachedCoverThumb))
            using (var img = SKImage.FromBitmap(decoded))
            {
                c.DrawImage(img, new SKRect(0, 0, 148, 148), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            }

            // 2. Blurred + darkened w x h background (computed ONCE per track)
            _cachedBlurredBg = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
            using (var c = new SKCanvas(_cachedBlurredBg))
            using (var blurFilter = SKImageFilter.CreateBlur(14f, 14f))
            using (var blurPaint = new SKPaint { ImageFilter = blurFilter, IsAntialias = true })
            using (var img = SKImage.FromBitmap(decoded))
            {
                c.Clear(SKColors.Black);
                float scale = Math.Max((float)w / decoded.Width, (float)h / decoded.Height) * 1.15f;
                float dw = decoded.Width * scale;
                float dh = decoded.Height * scale;
                c.DrawImage(img, new SKRect((w - dw) / 2f, (h - dh) / 2f, (w + dw) / 2f, (h + dh) / 2f), blurPaint);

                _fillPaint.Color = new SKColor(0, 0, 0, 145);
                c.DrawRect(0, 0, w, h, _fillPaint);
            }
        }
        catch
        {
            _cachedCoverThumb?.Dispose();
            _cachedCoverThumb = null;
            _cachedBlurredBg?.Dispose();
            _cachedBlurredBg = null;
        }
    }

    private void DrawAlbumArtBox(SKCanvas canvas, SKRect rect, SKColor accent, bool cyberpunk)
    {
        float radius = cyberpunk ? 4f : 12f;
        canvas.Save();
        _scratchPath.Reset();
        _scratchPath.AddRoundRect(rect, radius, radius);
        canvas.ClipPath(_scratchPath, antialias: true);

        if (_cachedCoverThumb is not null)
        {
            using var img = SKImage.FromBitmap(_cachedCoverThumb);
            canvas.DrawImage(img, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        else
        {
            _fillPaint.Color = new SKColor(0x1E, 0x29, 0x3B);
            canvas.DrawRect(rect, _fillPaint);
            _textPaint.Color = accent;
            canvas.DrawText("♪", rect.MidX, rect.MidY + 16, SKTextAlign.Center, _fontHero, _textPaint);
        }

        canvas.Restore();

        _strokePaint.Color = cyberpunk ? accent : new SKColor(255, 255, 255, 55);
        _strokePaint.StrokeWidth = cyberpunk ? 2f : 1.2f;
        canvas.DrawRoundRect(rect, radius, radius, _strokePaint);
    }

    private void DrawPlaybackIndicator(SKCanvas canvas, float x, float y, bool isPlaying, SKColor accent)
    {
        _fillPaint.Color = accent;
        if (isPlaying)
        {
            // Play triangle
            _scratchPath.Reset();
            _scratchPath.MoveTo(x, y + 2);
            _scratchPath.LineTo(x, y + 14);
            _scratchPath.LineTo(x + 11, y + 8);
            _scratchPath.Close();
            canvas.DrawPath(_scratchPath, _fillPaint);

            _textPaint.Color = accent;
            canvas.DrawText("PLAYING", x + 16, y + 12, SKTextAlign.Left, _fontTiny, _textPaint);
        }
        else
        {
            // Pause bars
            canvas.DrawRect(x, y + 2, 3.5f, 12, _fillPaint);
            canvas.DrawRect(x + 6, y + 2, 3.5f, 12, _fillPaint);

            _textPaint.Color = new SKColor(0x94, 0xA3, 0xB8);
            canvas.DrawText("PAUSED", x + 15, y + 12, SKTextAlign.Left, _fontTiny, _textPaint);
        }
    }

    private bool DrawMarqueeText(
        SKCanvas canvas, string text, float x, float y, float maxWidth, SKFont font, SKColor color, TimeSpan elapsed)
    {
        float textW = font.MeasureText(text);
        _textPaint.Color = color;

        if (textW <= maxWidth)
        {
            canvas.DrawText(text, x, y, SKTextAlign.Left, font, _textPaint);
            return false;
        }

        const float gap = 42f;
        const float speedPxPerSec = 32f;
        double dt = Math.Max(0, elapsed.TotalSeconds - _marqueeStartSeconds);
        float cycle = textW + gap;
        float offset = (float)((dt * speedPxPerSec) % cycle);

        canvas.Save();
        canvas.ClipRect(new SKRect(x, y - font.Size - 4, x + maxWidth, y + 8));
        canvas.DrawText(text, x - offset, y, SKTextAlign.Left, font, _textPaint);
        canvas.DrawText(text, x - offset + cycle, y, SKTextAlign.Left, font, _textPaint);
        canvas.Restore();
        return true;
    }

    private void DrawMusicAccentBar(SKCanvas canvas, float x, float y, float width, bool isPlaying, SKColor accent, TimeSpan elapsed)
    {
        int bars = 12;
        float gap = 3f;
        float barW = (width - gap * (bars - 1)) / bars;

        for (int i = 0; i < bars; i++)
        {
            float level = isPlaying
                ? 0.25f + 0.75f * (float)Math.Abs(Math.Sin(elapsed.TotalSeconds * 3.8 + i * 0.65))
                : 0.2f;
            float bh = 14f * level;
            _fillPaint.Color = accent.WithAlpha((byte)(120 + (int)(135 * level)));
            canvas.DrawRoundRect(new SKRect(x + i * (barW + gap), y - bh, x + i * (barW + gap) + barW, y), 1.5f, 1.5f, _fillPaint);
        }
    }

    // =========================================================================
    // MODE 3: AMBIENT & WEATHER
    // =========================================================================
    private bool RenderAmbientMode(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor accent, bool cyberpunk, TimeSpan elapsed)
    {
        bool animated = DrawBackground(
            canvas, w, h,
            _ambientBgPlayer,
            config.Display.AmbientBackgroundPath,
            config.Display.AmbientBackgroundColorHex,
            config.Display.BackgroundOverlayOpacity,
            elapsed);

        if (cyberpunk)
        {
            DrawCyberpunkFrame(canvas, w, h, accent);
        }

        var now = DateTime.Now;
        var weather = _weatherProvider();
        string timeStr = now.ToString("HH:mm");
        string dateStr = ItalianCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMM", ItalianCulture));

        double temp = config.Weather.UseFahrenheit
            ? weather.TemperatureC * 9.0 / 5.0 + 32.0
            : weather.TemperatureC;
        string unit = config.Weather.UseFahrenheit ? "°F" : "°C";
        string tempText = weather.HasData ? $"{temp:0}{unit}" : "--";

        // Large Clock
        _textPaint.Color = SKColors.White;
        canvas.DrawText(timeStr, w / 2f, h * 0.36f, SKTextAlign.Center, _fontHero, _textPaint);

        // Date with accent highlight
        _textPaint.Color = accent;
        canvas.DrawText(dateStr, w / 2f, h * 0.48f, SKTextAlign.Center, _fontTitle, _textPaint);

        // Weather Card at bottom
        var cardRect = new SKRect(16, h * 0.57f, w - 16, h - 16);
        DrawPanelBackground(canvas, cardRect, accent, cyberpunk);

        // Weather Vector Icon
        float iconCx = cardRect.Left + 38f;
        float iconCy = cardRect.MidY;
        DrawWeatherIcon(canvas, iconCx, iconCy, weather.WeatherCode, weather.IsDay, accent);

        // Temperature & City
        _textPaint.Color = SKColors.White;
        canvas.DrawText(tempText, cardRect.Left + 74f, cardRect.MidY + 3, SKTextAlign.Left, _fontBig, _textPaint);

        _textPaint.Color = new SKColor(0xCB, 0xD5, 0xE1);
        DrawEllipsizedText(canvas, weather.Description, cardRect.Left + 74f, cardRect.Bottom - 14f, cardRect.Width - 88f, _fontBody, _textPaint);

        _textPaint.Color = new SKColor(0x94, 0xA3, 0xB8);
        DrawEllipsizedText(canvas, weather.CityName, cardRect.Right - 12f, cardRect.Top + 20f, 110f, _fontSmall, _textPaint, SKTextAlign.Right);

        return animated;
    }

    private void DrawWeatherIcon(SKCanvas canvas, float cx, float cy, int wmoCode, bool isDay, SKColor accent)
    {
        if (wmoCode is 0 or 1)
        {
            if (isDay)
            {
                // Sun
                _fillPaint.Color = new SKColor(0xFB, 0xBF, 0x24);
                canvas.DrawCircle(cx, cy, 11f, _fillPaint);
                _strokePaint.Color = new SKColor(0xFB, 0xBF, 0x24);
                _strokePaint.StrokeWidth = 2.2f;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    canvas.DrawLine(
                        cx + (float)(Math.Cos(a) * 14.5), cy + (float)(Math.Sin(a) * 14.5),
                        cx + (float)(Math.Cos(a) * 19.5), cy + (float)(Math.Sin(a) * 19.5),
                        _strokePaint);
                }
            }
            else
            {
                // Crescent moon
                _fillPaint.Color = new SKColor(0xE2, 0xE8, 0xF0);
                canvas.DrawCircle(cx, cy, 13f, _fillPaint);
                _fillPaint.Color = new SKColor(0x14, 0x1A, 0x26);
                canvas.DrawCircle(cx + 6f, cy - 4f, 11f, _fillPaint);
            }
            return;
        }

        // Cloud base
        if (wmoCode == 2 && isDay)
        {
            _fillPaint.Color = new SKColor(0xFB, 0xBF, 0x24);
            canvas.DrawCircle(cx - 8f, cy - 8f, 8f, _fillPaint);
        }

        _fillPaint.Color = new SKColor(0xCB, 0xD5, 0xE1);
        canvas.DrawCircle(cx - 7f, cy + 1f, 8.5f, _fillPaint);
        canvas.DrawCircle(cx + 2f, cy - 4f, 10.5f, _fillPaint);
        canvas.DrawCircle(cx + 11f, cy + 2f, 7.5f, _fillPaint);
        canvas.DrawRoundRect(new SKRect(cx - 14f, cy + 1f, cx + 17f, cy + 9.5f), 4, 4, _fillPaint);

        if (wmoCode is >= 51 and <= 67 or >= 80 and <= 82)
        {
            // Rain drops
            _strokePaint.Color = accent;
            _strokePaint.StrokeWidth = 2.2f;
            canvas.DrawLine(cx - 6f, cy + 12f, cx - 9f, cy + 18f, _strokePaint);
            canvas.DrawLine(cx + 2f, cy + 12f, cx - 1f, cy + 18f, _strokePaint);
            canvas.DrawLine(cx + 10f, cy + 12f, cx + 7f, cy + 18f, _strokePaint);
        }
        else if (wmoCode is >= 71 and <= 77 or 85 or 86)
        {
            // Snow dots
            _fillPaint.Color = SKColors.White;
            canvas.DrawCircle(cx - 6f, cy + 15f, 2.2f, _fillPaint);
            canvas.DrawCircle(cx + 2f, cy + 17f, 2.2f, _fillPaint);
            canvas.DrawCircle(cx + 10f, cy + 15f, 2.2f, _fillPaint);
        }
        else if (wmoCode >= 95)
        {
            // Lightning bolt
            _fillPaint.Color = new SKColor(0xFA, 0xCC, 0x15);
            _scratchPath.Reset();
            _scratchPath.MoveTo(cx + 2f, cy + 9f);
            _scratchPath.LineTo(cx - 4f, cy + 16f);
            _scratchPath.LineTo(cx + 1f, cy + 16f);
            _scratchPath.LineTo(cx - 2f, cy + 23f);
            _scratchPath.LineTo(cx + 7f, cy + 14f);
            _scratchPath.LineTo(cx + 2f, cy + 14f);
            _scratchPath.Close();
            canvas.DrawPath(_scratchPath, _fillPaint);
        }
    }

    // =========================================================================
    // SHARED VISUAL HELPERS
    // =========================================================================
    private bool DrawBackground(
        SKCanvas canvas, int w, int h, GifFramePlayer player, string? imagePath,
        string fallbackHex, int overlayOpacityPercent, TimeSpan elapsed)
    {
        player.EnsureLoaded(imagePath, w, h);
        var frame = player.GetFrameAt(elapsed);

        if (frame is not null)
        {
            canvas.DrawBitmap(frame, 0, 0);
            byte alpha = (byte)Math.Clamp(overlayOpacityPercent * 255 / 100, 0, 230);
            if (alpha > 0)
            {
                _fillPaint.Color = new SKColor(0, 0, 0, alpha);
                canvas.DrawRect(0, 0, w, h, _fillPaint);
            }
            return player.IsAnimated;
        }

        _fillPaint.Color = ParseColor(fallbackHex, LemonVioletBg);
        canvas.DrawRect(0, 0, w, h, _fillPaint);
        return false;
    }

    private void DrawPanelBackground(SKCanvas canvas, SKRect rect, SKColor accent, bool cyberpunk)
    {
        if (cyberpunk)
        {
            const float cut = 8f;
            _scratchPath.Reset();
            _scratchPath.MoveTo(rect.Left + cut, rect.Top);
            _scratchPath.LineTo(rect.Right, rect.Top);
            _scratchPath.LineTo(rect.Right, rect.Bottom - cut);
            _scratchPath.LineTo(rect.Right - cut, rect.Bottom);
            _scratchPath.LineTo(rect.Left, rect.Bottom);
            _scratchPath.LineTo(rect.Left, rect.Top + cut);
            _scratchPath.Close();

            _fillPaint.Color = LemonVioletCard.WithAlpha(210);
            canvas.DrawPath(_scratchPath, _fillPaint);

            _strokePaint.Color = accent.WithAlpha(165);
            _strokePaint.StrokeWidth = 1.4f;
            canvas.DrawPath(_scratchPath, _strokePaint);
        }
        else
        {
            _fillPaint.Color = LemonVioletCard.WithAlpha(210);
            canvas.DrawRoundRect(rect, 10, 10, _fillPaint);

            _strokePaint.Color = LemonVioletBorder;
            _strokePaint.StrokeWidth = 1f;
            canvas.DrawRoundRect(rect, 10, 10, _strokePaint);
        }
    }

    private void DrawCyberpunkFrame(SKCanvas canvas, int w, int h, SKColor accent)
    {
        _strokePaint.Color = accent.WithAlpha(200);
        _strokePaint.StrokeWidth = 2f;
        const float corner = 14f;

        // Top-left & bottom-right corner brackets
        canvas.DrawLine(4, 4, 4 + corner, 4, _strokePaint);
        canvas.DrawLine(4, 4, 4, 4 + corner, _strokePaint);
        canvas.DrawLine(w - 4, h - 4, w - 4 - corner, h - 4, _strokePaint);
        canvas.DrawLine(w - 4, h - 4, w - 4, h - 4 - corner, _strokePaint);
    }

    private static SKColor ParseColor(string? hex, SKColor fallback) =>
        !string.IsNullOrWhiteSpace(hex) && SKColor.TryParse(hex, out var c) ? c : fallback;

    private static void DrawEllipsizedText(
        SKCanvas canvas, string text, float x, float y, float maxWidth, SKFont font, SKPaint paint,
        SKTextAlign align = SKTextAlign.Left)
    {
        if (string.IsNullOrEmpty(text))
            return;

        if (font.MeasureText(text) <= maxWidth)
        {
            canvas.DrawText(text, x, y, align, font, paint);
            return;
        }

        string trimmed = text;
        while (trimmed.Length > 1 && font.MeasureText(trimmed + "…") > maxWidth)
        {
            trimmed = trimmed[..^1];
        }

        canvas.DrawText(trimmed + "…", x, y, align, font, paint);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _gamingBgPlayer.Dispose();
        _ambientBgPlayer.Dispose();
        _cachedCoverThumb?.Dispose();
        _cachedBlurredBg?.Dispose();

        _fontHero.Dispose();
        _fontGaugeTemp.Dispose();
        _fontBig.Dispose();
        _fontMetric.Dispose();
        _fontClockCompact.Dispose();
        _fontTitle.Dispose();
        _fontBody.Dispose();
        _fontSmall.Dispose();
        _fontTiny.Dispose();
        _fontMicro.Dispose();

        _fillPaint.Dispose();
        _strokePaint.Dispose();
        _textPaint.Dispose();
        _scratchPath.Dispose();
    }
}
