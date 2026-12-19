using System.Globalization;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.Core.Rendering;

public delegate void SpectrumSampleProvider(Span<float> destination, bool isPlaying, float dtSeconds);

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
    private readonly SpectrumSampleProvider? _spectrumProvider;
    private readonly Func<DateTimeOffset> _utcNowProvider;
    private readonly IScreenCaptureService? _screenCaptureService;

    private readonly GifFramePlayer _gamingBgPlayer = new();
    private readonly GifFramePlayer _ambientBgPlayer = new();
    private readonly float[] _spectrumBands = new float[SpectrumAnalyzer.BandCount];
    private TimeSpan _lastSpectrumElapsed = TimeSpan.MinValue;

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

    private readonly SKFont _fontHuge;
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

    private static readonly SKColor LemonYellow = new(0xF4, 0xF7, 0x38);
    private static readonly SKColor SynthFuchsia = new(0xFF, 0x2A, 0x85);
    private static readonly SKColor SynthCyan = new(0x00, 0xF0, 0xFF);
    private static readonly SKColor SynthSunYellow = new(0xFF, 0xE8, 0x38);
    private static readonly SKColor SynthSunOrange = new(0xFF, 0x7A, 0x18);
    private static readonly SKColor SynthSkyTop = new(0x0E, 0x06, 0x22);
    private static readonly SKColor SynthSkyMid = new(0x29, 0x0F, 0x4D);
    private static readonly SKColor SynthFloorDark = new(0x11, 0x07, 0x21);

    private bool _disposed;

    public LcdFrameRenderer(
        HardwareMonitorService hardwareService,
        FpsMonitorService fpsService,
        MediaSmtcService mediaService,
        WeatherService weatherService,
        AudioSpectrumService? audioSpectrumService = null,
        IScreenCaptureService? screenCaptureService = null)
        : this(
            () => hardwareService.Current,
            () => fpsService.Current,
            () => mediaService.Current,
            () => weatherService.Current,
            audioSpectrumService is not null ? audioSpectrumService.GetSpectrumBands : null,
            null,
            screenCaptureService)
    {
    }

    public LcdFrameRenderer(
        Func<HardwareSnapshot> hardwareProvider,
        Func<FpsSnapshot> fpsProvider,
        Func<MediaSnapshot> mediaProvider,
        Func<WeatherSnapshot> weatherProvider,
        SpectrumSampleProvider? spectrumProvider = null,
        Func<DateTimeOffset>? utcNowProvider = null,
        IScreenCaptureService? screenCaptureService = null)
    {
        _hardwareProvider = hardwareProvider;
        _fpsProvider = fpsProvider;
        _mediaProvider = mediaProvider;
        _weatherProvider = weatherProvider;
        _spectrumProvider = spectrumProvider;
        _utcNowProvider = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        _screenCaptureService = screenCaptureService;

        _regularTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Normal) ?? SKTypeface.Default;
        _boldTypeface = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold) ?? SKTypeface.Default;

        _fontHuge = new SKFont(_boldTypeface, 58f) { Edging = SKFontEdging.Antialias, Subpixel = true };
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
            DisplayMode.ScreenCast => RenderScreenCastMode(canvas, w, h, config, accent),
            _ => RenderGamingMode(canvas, w, h, config, accent, cyberpunk, elapsed)
        };
    }

    private bool RenderScreenCastMode(SKCanvas canvas, int w, int h, AppConfig config, SKColor accent)
    {
        if (_screenCaptureService is not null)
        {
            var status = _screenCaptureService.CaptureToCanvas(canvas, w, h, config.ScreenCast);
            if (status == ScreenCaptureStatus.Ok)
                return true;

            string title = status switch
            {
                ScreenCaptureStatus.WindowUnavailable => "Finestra chiusa / minimizzata",
                ScreenCaptureStatus.RegionInvalid => "Area non selezionata",
                _ => "Screen Cast in attesa"
            };

            string subtitle = status switch
            {
                ScreenCaptureStatus.WindowUnavailable => "Ripristina o scegli un'altra finestra",
                ScreenCaptureStatus.RegionInvalid => "Usa 'Seleziona area sullo schermo'",
                _ => "Verifica la sorgente selezionata"
            };

            DrawScreenCastStatusCard(canvas, w, h, title, subtitle, accent);
            return false;
        }

        DrawScreenCastStatusCard(canvas, w, h, "Screen Cast", "Cattura disponibile su Windows", accent);
        return false;
    }

    private void DrawScreenCastStatusCard(SKCanvas canvas, int w, int h, string title, string subtitle, SKColor accent)
    {
        _fillPaint.Color = LemonVioletBg;
        canvas.DrawRect(0, 0, w, h, _fillPaint);

        var card = new SKRect(14f, h * 0.24f, w - 14f, h * 0.76f);
        _fillPaint.Color = LemonVioletCard;
        canvas.DrawRoundRect(card, 12f, 12f, _fillPaint);

        _strokePaint.Color = accent.WithAlpha(185);
        _strokePaint.StrokeWidth = 1.5f;
        canvas.DrawRoundRect(card, 12f, 12f, _strokePaint);

        // Top badge
        var badgeRect = new SKRect(card.MidX - 48f, card.Top + 14f, card.MidX + 48f, card.Top + 32f);
        _fillPaint.Color = accent;
        canvas.DrawRoundRect(badgeRect, 5f, 5f, _fillPaint);

        _textPaint.Color = LemonVioletBg;
        canvas.DrawText("SCREEN CAST", card.MidX, badgeRect.Bottom - 5f, SKTextAlign.Center, _fontTiny, _textPaint);

        _textPaint.Color = LemonVioletText;
        DrawEllipsizedText(canvas, title, card.MidX, card.MidY + 8f, card.Width - 20f, _fontTitle, _textPaint, SKTextAlign.Center);

        _textPaint.Color = LemonVioletMuted;
        DrawEllipsizedText(canvas, subtitle, card.MidX, card.Bottom - 16f, card.Width - 20f, _fontSmall, _textPaint, SKTextAlign.Center);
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
            // Edge-to-edge 320x240 layout with horizontal divider centered at y = 128 (53% top / 47% bottom)
            // Outer pad = 4px, gap = 4px -> Row 1: y = 4..126 (h = 122), Row 2: y = 130..236 (h = 106)
            const float pad = 4f;
            const float gap = 4f;
            float topH = 122f;
            float halfW = (w - pad * 2f - gap) / 2f; // 154px at w=320

            var gpuRect = new SKRect(pad, pad, pad + halfW, pad + topH);
            var cpuRect = new SKRect(gpuRect.Right + gap, pad, w - pad, pad + topH);

            DrawSemicircleGaugeCard(
                canvas, gpuRect, "GPU", hw.GpuTempC, hw.GpuLoadPercent,
                accent, LemonVioletSecondary, cardAlpha, cyberpunk, radius: 48f, strokeWidth: 10f);

            DrawSemicircleGaugeCard(
                canvas, cpuRect, "CPU", hw.CpuTempC, hw.CpuLoadPercent,
                accent, LemonVioletSecondary, cardAlpha, cyberpunk, radius: 48f, strokeWidth: 10f);

            // Row 2 (y: 130..236, h: 106): FPS (82px) + RAM (134px) + Clock/Weather/Date (88px)
            float bottomTop = pad + topH + gap; // 130 (gap 126..130 centered at y = 128)
            float bottomBottom = h - pad;       // 236 (h=106 at h=240)
            float fpsW = 82f;
            float ramW = 134f;
            float fpsRight = pad + fpsW;                     // 86
            float ramLeft = fpsRight + gap;                  // 90
            float ramRight = ramLeft + ramW;                 // 224
            float clockLeft = ramRight + gap;                // 228
            float clockRight = w - pad;                      // 316 (w=88 at w=320)

            DrawHudFpsCard(canvas, new SKRect(pad, bottomTop, fpsRight, bottomBottom), fps, accent, cardAlpha, cyberpunk);
            DrawHudRamCard(canvas, new SKRect(ramLeft, bottomTop, ramRight, bottomBottom), hw, config.Display.ShowRamInGb, accent, cardAlpha, cyberpunk);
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

            DrawHudRamCard(canvas, new SKRect(pad, row2Top, w - pad, row2Top + row2H), hw, config.Display.ShowRamInGb, accent, cardAlpha, cyberpunk);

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
        _textPaint.Color = cyberpunk ? secondary : LemonVioletMuted;
        canvas.DrawText(label, rect.Left + 10f, rect.Top + 16f, SKTextAlign.Left, _fontSmall, _textPaint);

        _textPaint.Color = accent;
        canvas.DrawText($"{Math.Clamp(loadPercent, 0f, 100f):0}%", rect.Right - 10f, rect.Top + 16f, SKTextAlign.Right, _fontSmall, _textPaint);

        // Large semicircle gauge: 165° to 375° (210° sweep across top)
        float cx = rect.MidX;
        float cy = rect.Top + rect.Height * 0.655f;
        float clampedRadius = Math.Min(radius, Math.Min(rect.Width * 0.5f - strokeWidth - 5f, cy - rect.Top - 21f));
        var arcRect = new SKRect(cx - clampedRadius, cy - clampedRadius, cx + clampedRadius, cy + clampedRadius);

        const float startAngle = 165f;
        const float totalSweep = 210f;
        float fraction = Math.Clamp(loadPercent / 100f, 0f, 1f);
        SKColor fillColor = GetHudArcColor(tempC, accent);

        if (cyberpunk)
        {
            // Gaming / Cyberpunk: segmented 18-block arc gauge with neon glow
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
                    _strokePaint.Color = fillColor.WithAlpha(72);
                    _strokePaint.StrokeWidth = strokeWidth + 4.5f;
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
            // Clean & Modern: continuous smooth rounded arc with NO glow and NO segments
            _strokePaint.StrokeCap = SKStrokeCap.Round;
            _strokePaint.StrokeWidth = strokeWidth - 1f;
            _strokePaint.Color = LemonVioletTrack;
            canvas.DrawArc(arcRect, startAngle, totalSweep, false, _strokePaint);

            float activeSweep = totalSweep * fraction;
            if (activeSweep > 0.5f)
            {
                _strokePaint.Color = fillColor;
                _strokePaint.StrokeWidth = strokeWidth - 1f;
                canvas.DrawArc(arcRect, startAngle, activeSweep, false, _strokePaint);
            }
        }

        // Large bold temperature centered inside semicircle + "CELSIUS" sub-label
        string tempText = tempC > 0 ? $"{tempC:0}°" : "--°";
        var tempFont = clampedRadius >= 44f ? _fontGaugeTemp : _fontMetric;
        _textPaint.Color = LemonVioletText;
        canvas.DrawText(tempText, cx + 2f, cy + (clampedRadius >= 44f ? 7f : 5f), SKTextAlign.Center, tempFont, _textPaint);

        _textPaint.Color = LemonVioletMuted;
        canvas.DrawText("CELSIUS", cx, cy + (clampedRadius >= 44f ? 21f : 17f), SKTextAlign.Center, _fontMicro, _textPaint);
    }

    private void DrawHudFpsCard(
        SKCanvas canvas, SKRect rect, FpsSnapshot fps, SKColor accent, byte cardAlpha, bool cyberpunk)
    {
        bool active = fps.IsGameActive && fps.CurrentFps > 0;
        DrawHudCardBackground(canvas, rect, active ? accent : LemonVioletBorder, LemonVioletSecondary, cardAlpha, cyberpunk);

        _textPaint.Color = active ? accent : (cyberpunk ? LemonVioletSecondary : LemonVioletMuted);
        canvas.DrawText("FPS", rect.MidX, rect.Top + 20f, SKTextAlign.Center, _fontSmall, _textPaint);

        string fpsVal = active ? $"{fps.CurrentFps}" : "--";
        var numFont = fpsVal.Length >= 4 ? _fontMetric : _fontBig;
        _textPaint.Color = active ? accent : LemonVioletMuted.WithAlpha(155);
        canvas.DrawText(fpsVal, rect.MidX, rect.MidY + 11f, SKTextAlign.Center, numFont, _textPaint);

        _textPaint.Color = active ? LemonVioletText.WithAlpha(180) : LemonVioletMuted.WithAlpha(135);
        canvas.DrawText(active ? fps.Source.ToUpperInvariant() : "IDLE", rect.MidX, rect.Bottom - 12f, SKTextAlign.Center, _fontMicro, _textPaint);
    }

    private void DrawHudRamCard(
        SKCanvas canvas, SKRect rect, HardwareSnapshot hw, bool showRamInGb, SKColor accent, byte cardAlpha, bool cyberpunk)
    {
        DrawHudCardBackground(canvas, rect, accent, LemonVioletSecondary, cardAlpha, cyberpunk);

        float ramPct = Math.Clamp(hw.RamLoadPercent, 0f, 100f);

        // Top-left: RAM, Top-right: secondary metric (% + total when showRamInGb, or used/total GB when %)
        _textPaint.Color = cyberpunk ? LemonVioletSecondary : LemonVioletMuted;
        canvas.DrawText("RAM", rect.Left + 9f, rect.Top + 20f, SKTextAlign.Left, _fontSmall, _textPaint);

        string topRightText = showRamInGb
            ? (hw.RamTotalGb > 0.1f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0}% • {1:0}GB", ramPct, hw.RamTotalGb)
                : string.Format(CultureInfo.InvariantCulture, "{0:0}%", ramPct))
            : (hw.RamTotalGb > 0.1f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0} GB", hw.RamUsedGb, hw.RamTotalGb)
                : "-- GB");
        _textPaint.Color = LemonVioletText;
        canvas.DrawText(topRightText, rect.Right - 9f, rect.Top + 20f, SKTextAlign.Right, _fontTiny, _textPaint);

        // Center: thick horizontal rounded (Clean) or segmented (Cyberpunk) progress bar
        float barH = 13f;
        float barTop = rect.MidY - barH * 0.5f - 3f;
        var trackRect = new SKRect(rect.Left + 9f, barTop, rect.Right - 9f, barTop + barH);
        float ramFrac = ramPct / 100f;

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
            canvas.DrawRoundRect(trackRect, 6.5f, 6.5f, _fillPaint);

            float fillW = trackRect.Width * ramFrac;
            if (fillW >= 2f)
            {
                float clampedFillW = Math.Max(10f, fillW);
                var fillRect = new SKRect(trackRect.Left, trackRect.Top, Math.Min(trackRect.Right, trackRect.Left + clampedFillW), trackRect.Bottom);
                _fillPaint.Color = accent;
                canvas.DrawRoundRect(fillRect, 6.5f, 6.5f, _fillPaint);
            }
        }

        // Bottom-left: large bold primary metric (GB when showRamInGb is true, % otherwise)
        _textPaint.Color = LemonVioletText;
        if (showRamInGb)
        {
            string primaryNum = hw.RamTotalGb > 0.1f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}", hw.RamUsedGb)
                : "--";
            var numFont = _fontMetric.MeasureText(primaryNum) <= rect.Width - 62f
                ? _fontMetric
                : _fontClockCompact;
            float numW = numFont.MeasureText(primaryNum);
            canvas.DrawText(primaryNum, rect.Left + 9f, rect.Bottom - 13f, SKTextAlign.Left, numFont, _textPaint);

            _textPaint.Color = LemonVioletMuted;
            canvas.DrawText("GB", rect.Left + 12f + numW, rect.Bottom - 14f, SKTextAlign.Left, _fontSmall, _textPaint);
        }
        else
        {
            canvas.DrawText($"{ramPct:0}%", rect.Left + 9f, rect.Bottom - 13f, SKTextAlign.Left, _fontMetric, _textPaint);
        }

        _textPaint.Color = LemonVioletMuted;
        canvas.DrawText("MEM", rect.Right - 9f, rect.Bottom - 14f, SKTextAlign.Right, _fontMicro, _textPaint);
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
        canvas.DrawText(now.ToString("HH:mm", CultureInfo.InvariantCulture), rect.MidX, rect.Top + 30f, SKTextAlign.Center, _fontClockCompact, _textPaint);

        // Middle: Compact vector weather icon + temperature
        double tempVal = useFahrenheit ? weather.TemperatureC * 9.0 / 5.0 + 32.0 : weather.TemperatureC;
        string unit = useFahrenheit ? "°F" : "°C";
        string weatherText = weather.HasData ? $"{tempVal:0}{unit}" : "--°C";

        float rowCy = rect.MidY + 5f;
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
        canvas.DrawText(dateText, rect.MidX, rect.Bottom - 12f, SKTextAlign.Center, _fontSmall, _textPaint);
    }

    private void DrawHudCardBackground(
        SKCanvas canvas, SKRect rect, SKColor accent, SKColor secondary, byte alpha, bool cyberpunk)
    {
        if (cyberpunk)
        {
            // Sharp chamfered Cyberpunk card with glowing corner ticks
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
            _strokePaint.Color = secondary.WithAlpha(165);
            _strokePaint.StrokeWidth = 1.2f;
            canvas.DrawPath(_scratchPath, _strokePaint);

            // Glowing corner ticks
            const float tick = 10f;
            _strokePaint.Color = accent.WithAlpha(235);
            _strokePaint.StrokeWidth = 2f;
            canvas.DrawLine(rect.Left + cut, rect.Top, rect.Left + cut + tick, rect.Top, _strokePaint);
            canvas.DrawLine(rect.Right - cut - tick, rect.Bottom, rect.Right - cut, rect.Bottom, _strokePaint);
            _strokePaint.StrokeCap = SKStrokeCap.Round;
        }
        else
        {
            // Clean & Modern: soft rounded card, subtle border, zero ticks/glow
            _fillPaint.Color = LemonVioletCard.WithAlpha(alpha);
            canvas.DrawRoundRect(rect, 12f, 12f, _fillPaint);

            _strokePaint.Color = LemonVioletBorder.WithAlpha(180);
            _strokePaint.StrokeWidth = 1f;
            canvas.DrawRoundRect(rect, 12f, 12f, _strokePaint);
        }
    }

    private static SKColor GetHudArcColor(float tempC, SKColor accent) => tempC switch
    {
        >= 84f => new SKColor(0xEF, 0x44, 0x44), // Red hot alert
        >= 75f => new SKColor(0xF5, 0x9E, 0x0B), // Warm amber alert
        _ => accent
    };

    // =========================================================================
    // MODE 2: MUSIC (NOW PLAYING) — 3 SYNTHWAVE PRESETS
    // =========================================================================
    private bool RenderMusicMode(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor userAccent, bool cyberpunk, TimeSpan elapsed)
    {
        var media = _mediaProvider();
        EnsureAlbumArtCached(media, w, h, elapsed);
        SampleAudioSpectrum(media.IsPlaying, elapsed);

        return config.Display.MusicAmbientStyle switch
        {
            MusicAmbientStyle.OutrunSunset => RenderMusicOutrunSunset(canvas, w, h, media, elapsed),
            MusicAmbientStyle.VaporNeon => RenderMusicVaporNeon(canvas, w, h, media, elapsed),
            _ => RenderMusicCyberTerminal(canvas, w, h, media, userAccent, elapsed)
        };
    }

    private void SampleAudioSpectrum(bool isPlaying, TimeSpan elapsed)
    {
        float dt = _lastSpectrumElapsed == TimeSpan.MinValue
            ? 0.055f
            : (float)Math.Clamp((elapsed - _lastSpectrumElapsed).TotalSeconds, 0.008, 0.25);
        _lastSpectrumElapsed = elapsed;

        if (_spectrumProvider is not null)
        {
            _spectrumProvider(_spectrumBands, isPlaying, dt);
        }
        else
        {
            Array.Clear(_spectrumBands);
        }
    }

    private bool RenderMusicCyberTerminal(SKCanvas canvas, int w, int h, MediaSnapshot media, SKColor userAccent, TimeSpan elapsed)
    {
        SKColor lemon = userAccent;
        var now = DateTime.Now;
        bool isPortrait = h > w;

        // 1. Dark Lemon & Violet backdrop + subtle blurred album art tint + violet floor grid
        _fillPaint.Color = LemonVioletBg;
        canvas.DrawRect(0, 0, w, h, _fillPaint);

        if (_cachedBlurredBg is not null)
        {
            _fillPaint.Color = new SKColor(255, 255, 255, 58);
            canvas.DrawBitmap(_cachedBlurredBg, 0, 0, _fillPaint);
            _fillPaint.Color = LemonVioletBg.WithAlpha(165);
            canvas.DrawRect(0, 0, w, h, _fillPaint);
        }

        DrawPerspectiveGrid(canvas, w, h, h * 0.66f, LemonVioletSecondary.WithAlpha(78), elapsed, animated: false);

        // 2. Top tech micro-header: AUDIO_LINK // SPOTIFY   DD/MM/YY
        string sourceLabel = FormatMediaSourceTag(media.SourceAppName);
        _textPaint.Color = LemonVioletSecondary;
        canvas.DrawText($"AUDIO_LINK // {sourceLabel}", 10f, 16f, SKTextAlign.Left, _fontMicro, _textPaint);
        _textPaint.Color = lemon;
        canvas.DrawText($"{now:dd/MM/yy}  {now:HH:mm}", w - 10f, 16f, SKTextAlign.Right, _fontMicro, _textPaint);

        bool needsAnimation = media.IsPlaying;

        if (!isPortrait)
        {
            // Main chamfered card (320x240)
            var mainCard = new SKRect(8f, 22f, w - 8f, 190f);
            DrawChamferedCard(canvas, mainCard, 10f, LemonVioletCard.WithAlpha(226), LemonVioletBorder, lemon);

            // Left album art with Lemon Yellow corner brackets
            const float artSize = 108f;
            var artRect = new SKRect(20f, 38f, 20f + artSize, 38f + artSize);
            DrawAlbumArtSquare(canvas, artRect, lemon, cornerRadius: 4f, drawBorder: false);
            DrawCornerBrackets(canvas, new SKRect(artRect.Left - 3f, artRect.Top - 3f, artRect.Right + 3f, artRect.Bottom + 3f), lemon, 12f, 2f);

            // Right metadata + violet->lemon real FFT EQ bars
            float textX = artRect.Right + 14f;
            float textMaxW = mainCard.Right - textX - 10f;

            if (DrawMarqueeText(canvas, media.Title, textX, 58f, textMaxW, _fontTitle, LemonVioletText, elapsed) && media.IsPlaying)
                needsAnimation = true;

            _textPaint.Color = LemonVioletMuted;
            DrawEllipsizedText(canvas, media.Artist, textX, 78f, textMaxW, _fontBody, _textPaint);

            if (!string.IsNullOrWhiteSpace(media.AlbumTitle))
            {
                _textPaint.Color = LemonVioletSecondary.WithAlpha(210);
                DrawEllipsizedText(canvas, media.AlbumTitle, textX, 95f, textMaxW, _fontTiny, _textPaint);
            }

            DrawGradientEqBars(canvas, textX, artRect.Bottom - 2f, textMaxW, 34f, SpectrumAnalyzer.BandCount, media.IsPlaying, LemonVioletSecondary, lemon);

            // Bottom real SMTC timeline chamfered bar
            var barCard = new SKRect(8f, 195f, w - 8f, h - 7f);
            DrawChamferedCard(canvas, barCard, 7f, LemonVioletCard.WithAlpha(232), LemonVioletBorder, LemonVioletSecondary);
            DrawCyberProgressFooter(canvas, barCard, media, LemonVioletSecondary, lemon);
        }
        else
        {
            // Portrait 240x320 adaptation
            var mainCard = new SKRect(8f, 22f, w - 8f, h - 50f);
            DrawChamferedCard(canvas, mainCard, 10f, LemonVioletCard.WithAlpha(226), LemonVioletBorder, lemon);

            const float artSize = 124f;
            var artRect = new SKRect((w - artSize) / 2f, 36f, (w + artSize) / 2f, 36f + artSize);
            DrawAlbumArtSquare(canvas, artRect, lemon, cornerRadius: 4f, drawBorder: false);
            DrawCornerBrackets(canvas, new SKRect(artRect.Left - 3f, artRect.Top - 3f, artRect.Right + 3f, artRect.Bottom + 3f), lemon, 12f, 2f);

            float textX = 18f;
            float textMaxW = w - 36f;
            if (DrawMarqueeText(canvas, media.Title, textX, artRect.Bottom + 26f, textMaxW, _fontTitle, LemonVioletText, elapsed) && media.IsPlaying)
                needsAnimation = true;

            _textPaint.Color = LemonVioletMuted;
            DrawEllipsizedText(canvas, media.Artist, textX, artRect.Bottom + 46f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, mainCard.Bottom - 10f, textMaxW, 28f, SpectrumAnalyzer.BandCount, media.IsPlaying, LemonVioletSecondary, lemon);

            var barCard = new SKRect(8f, h - 44f, w - 8f, h - 7f);
            DrawChamferedCard(canvas, barCard, 7f, LemonVioletCard.WithAlpha(232), LemonVioletBorder, LemonVioletSecondary);
            DrawCyberProgressFooter(canvas, barCard, media, LemonVioletSecondary, lemon);
        }

        // Ultra-light CRT scanlines
        DrawCrtScanlines(canvas, w, h, alpha: 14);
        return needsAnimation;
    }

    private bool RenderMusicOutrunSunset(SKCanvas canvas, int w, int h, MediaSnapshot media, TimeSpan elapsed)
    {
        bool isPortrait = h > w;
        float horizonY = isPortrait ? h * 0.64f : h * 0.65f;

        // 1. Classic 80s Outrun backdrop: dark violet sky, striped sun, cyan horizon, fuchsia grid (pauses when music is paused)
        DrawOutrunBackdrop(canvas, w, h, horizonY, sunCx: w * 0.56f, sunCy: horizonY - (isPortrait ? 58f : 38f), sunRadius: isPortrait ? 50f : 42f, media.IsPlaying ? elapsed : TimeSpan.Zero, drawSunAndSky: true);

        // Subtle dark scrim behind text area for crisp readability
        _fillPaint.Color = new SKColor(0x0E, 0x06, 0x22, 115);
        canvas.DrawRect(0, 0, w, horizonY, _fillPaint);

        bool needsAnimation = media.IsPlaying;

        if (!isPortrait)
        {
            // Album cover with neon cyan border on left
            const float artSize = 108f;
            var artRect = new SKRect(16f, 28f, 16f + artSize, 28f + artSize);
            DrawNeonBoxGlow(canvas, artRect, SynthCyan, 6f, 8f);
            DrawAlbumArtSquare(canvas, artRect, SynthCyan, cornerRadius: 6f, drawBorder: true, borderWidth: 2f);

            // Right: vector Play/Pause icon + NOW PLAYING, title, artist, fuchsia->cyan real FFT EQ bars
            float textX = artRect.Right + 16f;
            float textMaxW = w - textX - 14f;

            SKColor statusColor = media.IsPlaying ? SynthCyan : LemonVioletMuted;
            DrawMiniPlayPauseIcon(canvas, textX, 34.5f, 7.5f, media.IsPlaying, statusColor);
            _textPaint.Color = statusColor;
            canvas.DrawText(media.IsPlaying ? "NOW PLAYING" : "PAUSED", textX + 11f, 42f, SKTextAlign.Left, _fontTiny, _textPaint);

            _textPaint.Color = new SKColor(255, 255, 255, 195);
            canvas.DrawText(DateTime.Now.ToString("HH:mm"), w - 14f, 42f, SKTextAlign.Right, _fontTiny, _textPaint);

            DrawMarqueeText(canvas, media.Title, textX, 68f, textMaxW, _fontTitle, SKColors.White, elapsed);

            _textPaint.Color = new SKColor(0xE9, 0xD5, 0xFF);
            DrawEllipsizedText(canvas, media.Artist, textX, 88f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, artRect.Bottom - 2f, textMaxW, 34f, SpectrumAnalyzer.BandCount, media.IsPlaying, SynthFuchsia, SynthCyan);

            // Translucent real SMTC timeline bar over the floor grid
            var barRect = new SKRect(14f, 186f, w - 14f, 224f);
            DrawGlassBar(canvas, barRect, 8f, new SKColor(0x14, 0x07, 0x26, 188), SynthCyan.WithAlpha(155));
            DrawOutrunProgressContent(canvas, barRect, media);
        }
        else
        {
            const float artSize = 130f;
            var artRect = new SKRect((w - artSize) / 2f, 20f, (w + artSize) / 2f, 20f + artSize);
            DrawNeonBoxGlow(canvas, artRect, SynthCyan, 6f, 8f);
            DrawAlbumArtSquare(canvas, artRect, SynthCyan, cornerRadius: 6f, drawBorder: true, borderWidth: 2f);

            float textX = 16f;
            float textMaxW = w - 32f;
            SKColor statusColor = media.IsPlaying ? SynthCyan : LemonVioletMuted;
            DrawMiniPlayPauseIcon(canvas, textX, artRect.Bottom + 12.5f, 7.5f, media.IsPlaying, statusColor);
            _textPaint.Color = statusColor;
            canvas.DrawText(media.IsPlaying ? "NOW PLAYING" : "PAUSED", textX + 11f, artRect.Bottom + 20f, SKTextAlign.Left, _fontTiny, _textPaint);
            _textPaint.Color = new SKColor(255, 255, 255, 195);
            canvas.DrawText(DateTime.Now.ToString("HH:mm"), w - 16f, artRect.Bottom + 20f, SKTextAlign.Right, _fontTiny, _textPaint);

            DrawMarqueeText(canvas, media.Title, textX, artRect.Bottom + 44f, textMaxW, _fontTitle, SKColors.White, elapsed);
            _textPaint.Color = new SKColor(0xE9, 0xD5, 0xFF);
            DrawEllipsizedText(canvas, media.Artist, textX, artRect.Bottom + 64f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, h - 54f, textMaxW, 28f, SpectrumAnalyzer.BandCount, media.IsPlaying, SynthFuchsia, SynthCyan);

            var barRect = new SKRect(14f, h - 44f, w - 14f, h - 10f);
            DrawGlassBar(canvas, barRect, 8f, new SKColor(0x14, 0x07, 0x26, 188), SynthCyan.WithAlpha(155));
            DrawOutrunProgressContent(canvas, barRect, media);
        }

        return needsAnimation;
    }

    private bool RenderMusicVaporNeon(SKCanvas canvas, int w, int h, MediaSnapshot media, TimeSpan elapsed)
    {
        bool isPortrait = h > w;

        // 1. Clean modern dark violet/magenta radial gradient backdrop
        DrawVaporRadialBackdrop(canvas, w, h);

        if (_cachedBlurredBg is not null)
        {
            _fillPaint.Color = new SKColor(255, 255, 255, 42);
            canvas.DrawBitmap(_cachedBlurredBg, 0, 0, _fillPaint);
        }

        bool needsAnimation = media.IsPlaying;
        float spinAngle = media.IsPlaying ? (float)((elapsed.TotalSeconds * 42.0) % 360.0) : 0f;

        if (!isPortrait)
        {
            // Spinning circular vinyl cover art on left with glowing neon fuchsia ring & spindle hole
            float cx = 74f;
            float cy = 104f;
            float radius = 56f;
            DrawSpinningVinylCover(canvas, cx, cy, radius, spinAngle, SynthFuchsia);

            // Right: clean title, artist, cyan->fuchsia real FFT EQ bars
            float textX = 144f;
            float textMaxW = w - textX - 14f;

            SKColor statusColor = media.IsPlaying ? SynthCyan : LemonVioletMuted;
            DrawMiniPlayPauseIcon(canvas, textX, 38.5f, 7.5f, media.IsPlaying, statusColor);
            _textPaint.Color = statusColor;
            canvas.DrawText(media.IsPlaying ? "NOW PLAYING" : "PAUSED", textX + 11f, 46f, SKTextAlign.Left, _fontTiny, _textPaint);
            _textPaint.Color = LemonVioletMuted;
            canvas.DrawText(DateTime.Now.ToString("HH:mm"), w - 14f, 46f, SKTextAlign.Right, _fontTiny, _textPaint);

            if (DrawMarqueeText(canvas, media.Title, textX, 74f, textMaxW, _fontTitle, SKColors.White, elapsed) && media.IsPlaying)
                needsAnimation = true;

            _textPaint.Color = new SKColor(0xD8, 0xB4, 0xFE);
            DrawEllipsizedText(canvas, media.Artist, textX, 95f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, 154f, textMaxW, 38f, SpectrumAnalyzer.BandCount, media.IsPlaying, SynthCyan, SynthFuchsia);

            // Thin neon real SMTC timeline bar at bottom
            DrawVaporProgressBar(canvas, 18f, 196f, w - 36f, media);
        }
        else
        {
            float cx = w * 0.5f;
            float cy = 90f;
            float radius = 64f;
            DrawSpinningVinylCover(canvas, cx, cy, radius, spinAngle, SynthFuchsia);

            float textX = 18f;
            float textMaxW = w - 36f;

            if (DrawMarqueeText(canvas, media.Title, textX, 184f, textMaxW, _fontTitle, SKColors.White, elapsed) && media.IsPlaying)
                needsAnimation = true;

            _textPaint.Color = new SKColor(0xD8, 0xB4, 0xFE);
            DrawEllipsizedText(canvas, media.Artist, textX, 206f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, 260f, textMaxW, 32f, SpectrumAnalyzer.BandCount, media.IsPlaying, SynthCyan, SynthFuchsia);
            DrawVaporProgressBar(canvas, 18f, 280f, w - 36f, media);
        }

        return needsAnimation;
    }

    // =========================================================================
    // MODE 3: AMBIENT & WEATHER — 3 SYNTHWAVE PRESETS
    // =========================================================================
    private bool RenderAmbientMode(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor accent, bool cyberpunk, TimeSpan elapsed)
    {
        bool hasCustomBg = false;
        bool bgAnimated = false;

        if (!string.IsNullOrWhiteSpace(config.Display.AmbientBackgroundPath))
        {
            _ambientBgPlayer.EnsureLoaded(config.Display.AmbientBackgroundPath, w, h);
            hasCustomBg = _ambientBgPlayer.HasImage;
        }

        if (hasCustomBg)
        {
            bgAnimated = DrawBackground(
                canvas, w, h,
                _ambientBgPlayer,
                config.Display.AmbientBackgroundPath,
                config.Display.AmbientBackgroundColorHex,
                config.Display.BackgroundOverlayOpacity,
                elapsed);
        }

        bool styleAnimated = config.Display.MusicAmbientStyle switch
        {
            MusicAmbientStyle.OutrunSunset => RenderAmbientOutrunSunset(canvas, w, h, config, hasCustomBg, elapsed),
            MusicAmbientStyle.VaporNeon => RenderAmbientVaporNeon(canvas, w, h, config, hasCustomBg, elapsed),
            _ => RenderAmbientCyberTerminal(canvas, w, h, config, accent, hasCustomBg, elapsed)
        };

        return bgAnimated || styleAnimated;
    }

    private enum SynthWeatherScene
    {
        ClearDay,
        ClearNight,
        CloudyDay,
        CloudyNight,
        Rain,
        Thunderstorm,
        Snow,
        Fog
    }

    private static SynthWeatherScene ClassifyWeatherScene(WeatherSnapshot weather)
    {
        if (!weather.HasData)
            return weather.IsDay ? SynthWeatherScene.ClearDay : SynthWeatherScene.ClearNight;

        int code = weather.WeatherCode;
        if (code >= 95)
            return SynthWeatherScene.Thunderstorm;
        if (code is >= 71 and <= 77 or 85 or 86)
            return SynthWeatherScene.Snow;
        if (code is >= 51 and <= 67 or >= 80 and <= 82)
            return SynthWeatherScene.Rain;
        if (code is 45 or 48)
            return SynthWeatherScene.Fog;
        if (code is 2 or 3)
            return weather.IsDay ? SynthWeatherScene.CloudyDay : SynthWeatherScene.CloudyNight;

        return weather.IsDay ? SynthWeatherScene.ClearDay : SynthWeatherScene.ClearNight;
    }

    private bool RenderAmbientCyberTerminal(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor accent, bool hasCustomBg, TimeSpan elapsed)
    {
        var now = DateTime.Now;
        var weather = _weatherProvider();
        bool isPortrait = h > w;
        var scene = ClassifyWeatherScene(weather);
        bool weatherAnimated = false;

        if (!hasCustomBg)
        {
            weatherAnimated = DrawWeatherReactiveSynthBackdrop(
                canvas, w, h, h * 0.65f, scene, elapsed,
                isOutrunStyle: false,
                baseBgColor: ParseColor(config.Display.AmbientBackgroundColorHex, LemonVioletBg),
                gridColor: LemonVioletSecondary.WithAlpha(88),
                animateGrid: false);
        }

        // Top tech micro-header: ENV_HUD // CITY   DD/MM/YY
        string cityTag = string.IsNullOrWhiteSpace(weather.CityName) ? "LOCAL" : weather.CityName.ToUpperInvariant();
        _textPaint.Color = LemonVioletSecondary;
        DrawEllipsizedText(canvas, $"ENV_HUD // {cityTag}", 10f, 16f, w - 82f, _fontMicro, _textPaint);
        _textPaint.Color = accent;
        canvas.DrawText(now.ToString("dd/MM/yy"), w - 10f, 16f, SKTextAlign.Right, _fontMicro, _textPaint);

        string timeStr = now.ToString("HH:mm");
        string extendedDate = ItalianCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMMM", ItalianCulture));
        string tempText = FormatWeatherTemp(weather, config.Weather.UseFahrenheit);
        byte cardAlpha = hasCustomBg ? (byte)195 : (byte)188;

        if (!isPortrait)
        {
            // Upper chamfered card: large clock with subtle Lemon Yellow glow + extended date
            var topCard = new SKRect(8f, 22f, w - 8f, 130f);
            DrawChamferedCard(canvas, topCard, 10f, LemonVioletCard.WithAlpha(cardAlpha), LemonVioletBorder, accent);

            DrawGlowingText(canvas, timeStr, topCard.MidX, topCard.Top + 68f, SKTextAlign.Center, _fontHero, LemonVioletText, accent, glowRadius: 7f, glowAlpha: 135);

            _textPaint.Color = LemonVioletSecondary;
            DrawEllipsizedText(canvas, extendedDate, topCard.MidX, topCard.Bottom - 15f, topCard.Width - 24f, _fontTitle, _textPaint, SKTextAlign.Center);

            // Lower chamfered card: vector weather icon, large temp, description, humidity & wind details
            var botCard = new SKRect(8f, 138f, w - 8f, h - 8f);
            DrawChamferedCard(canvas, botCard, 10f, LemonVioletCard.WithAlpha(cardAlpha), LemonVioletBorder, LemonVioletSecondary);

            float iconCx = botCard.Left + 36f;
            float iconCy = botCard.MidY;
            DrawWeatherIcon(canvas, iconCx, iconCy, weather.WeatherCode, weather.IsDay, accent);

            _textPaint.Color = accent;
            canvas.DrawText(tempText, botCard.Left + 70f, botCard.MidY + 4f, SKTextAlign.Left, _fontBig, _textPaint);

            _textPaint.Color = LemonVioletText;
            DrawEllipsizedText(canvas, weather.Description, botCard.Left + 70f, botCard.Bottom - 14f, 128f, _fontSmall, _textPaint);

            // Humidity & Wind telemetry on right
            if (weather.HasData && (weather.HumidityPercent > 0 || weather.WindSpeedKmh > 0))
            {
                _textPaint.Color = LemonVioletMuted;
                canvas.DrawText($"HUM {weather.HumidityPercent}%", botCard.Right - 12f, botCard.Top + 34f, SKTextAlign.Right, _fontTiny, _textPaint);
                _textPaint.Color = LemonVioletSecondary;
                canvas.DrawText($"{weather.WindSpeedKmh:0} km/h", botCard.Right - 12f, botCard.Top + 54f, SKTextAlign.Right, _fontTiny, _textPaint);
            }
            else
            {
                _textPaint.Color = LemonVioletMuted;
                DrawEllipsizedText(canvas, weather.CityName, botCard.Right - 12f, botCard.Top + 36f, 95f, _fontTiny, _textPaint, SKTextAlign.Right);
            }
        }
        else
        {
            var topCard = new SKRect(8f, 22f, w - 8f, 162f);
            DrawChamferedCard(canvas, topCard, 10f, LemonVioletCard.WithAlpha(cardAlpha), LemonVioletBorder, accent);
            DrawGlowingText(canvas, timeStr, topCard.MidX, topCard.Top + 82f, SKTextAlign.Center, _fontHero, LemonVioletText, accent, glowRadius: 7f, glowAlpha: 135);
            _textPaint.Color = LemonVioletSecondary;
            DrawEllipsizedText(canvas, extendedDate, topCard.MidX, topCard.Bottom - 20f, topCard.Width - 20f, _fontTitle, _textPaint, SKTextAlign.Center);

            var botCard = new SKRect(8f, 170f, w - 8f, h - 8f);
            DrawChamferedCard(canvas, botCard, 10f, LemonVioletCard.WithAlpha(cardAlpha), LemonVioletBorder, LemonVioletSecondary);
            DrawWeatherIcon(canvas, botCard.Left + 38f, botCard.Top + 44f, weather.WeatherCode, weather.IsDay, accent);
            _textPaint.Color = accent;
            canvas.DrawText(tempText, botCard.Left + 76f, botCard.Top + 54f, SKTextAlign.Left, _fontBig, _textPaint);
            _textPaint.Color = LemonVioletText;
            DrawEllipsizedText(canvas, weather.Description, botCard.Left + 16f, botCard.Top + 90f, botCard.Width - 32f, _fontBody, _textPaint);

            if (weather.HasData && (weather.HumidityPercent > 0 || weather.WindSpeedKmh > 0))
            {
                _textPaint.Color = LemonVioletMuted;
                canvas.DrawText($"HUM {weather.HumidityPercent}%  •  {weather.WindSpeedKmh:0} km/h", botCard.Left + 16f, botCard.Bottom - 18f, SKTextAlign.Left, _fontSmall, _textPaint);
            }
        }

        if (!hasCustomBg)
        {
            DrawSynthWeatherParticlesOverlay(canvas, w, h, scene, elapsed, subtle: true);
        }

        DrawCrtScanlines(canvas, w, h, alpha: 14);
        return weatherAnimated;
    }

    private bool RenderAmbientOutrunSunset(
        SKCanvas canvas, int w, int h, AppConfig config, bool hasCustomBg, TimeSpan elapsed)
    {
        var now = DateTime.Now;
        var weather = _weatherProvider();
        bool isPortrait = h > w;
        float horizonY = isPortrait ? h * 0.62f : h * 0.64f;
        var scene = ClassifyWeatherScene(weather);

        // If user configured a custom background image/GIF/video, keep it visible without covering it with the opaque sky/sun!
        if (!hasCustomBg)
        {
            DrawWeatherReactiveSynthBackdrop(
                canvas, w, h, horizonY, scene, elapsed,
                isOutrunStyle: true,
                baseBgColor: SynthSkyTop,
                gridColor: SynthFuchsia.WithAlpha(185),
                animateGrid: true);
        }
        else
        {
            DrawNeonHorizonLine(canvas, 0, w, horizonY, SynthCyan);
        }

        string timeStr = now.ToString("HH:mm");
        string tempText = FormatWeatherTemp(weather, config.Weather.UseFahrenheit);

        // Giant white clock with cyan glow centered in front of the sun/moon/clouds
        float clockY = isPortrait ? horizonY - 40f : horizonY - 30f;
        DrawGlowingText(canvas, timeStr, w * 0.5f, clockY, SKTextAlign.Center, _fontHuge, SKColors.White, SynthCyan, glowRadius: 9f, glowAlpha: 205);

        // Dark glass bar at bottom: weather icon, Lemon Yellow temp, city, DD/MM/YY
        var glassRect = isPortrait
            ? new SKRect(10f, h - 86f, w - 10f, h - 12f)
            : new SKRect(10f, 170f, w - 10f, h - 10f);
        DrawGlassBar(canvas, glassRect, 10f, new SKColor(0x12, 0x08, 0x24, 206), SynthCyan.WithAlpha(155));

        DrawWeatherIcon(canvas, glassRect.Left + 30f, glassRect.MidY, weather.WeatherCode, weather.IsDay, SynthCyan);

        _textPaint.Color = LemonYellow;
        canvas.DrawText(tempText, glassRect.Left + 62f, glassRect.MidY + 10f, SKTextAlign.Left, _fontBig, _textPaint);

        float rightMaxW = Math.Max(60f, glassRect.Width - 150f);
        _textPaint.Color = SKColors.White;
        DrawEllipsizedText(canvas, weather.CityName, glassRect.Right - 12f, glassRect.MidY - 4f, rightMaxW, _fontTitle, _textPaint, SKTextAlign.Right);

        _textPaint.Color = SynthCyan;
        canvas.DrawText(now.ToString("dd/MM/yy"), glassRect.Right - 12f, glassRect.MidY + 17f, SKTextAlign.Right, _fontSmall, _textPaint);

        if (!hasCustomBg)
        {
            DrawSynthWeatherParticlesOverlay(canvas, w, h, scene, elapsed, subtle: false);
        }

        // Animated perspective grid & weather particles when using built-in Outrun backdrop
        return !hasCustomBg;
    }

    private bool RenderAmbientVaporNeon(
        SKCanvas canvas, int w, int h, AppConfig config, bool hasCustomBg, TimeSpan elapsed)
    {
        var now = DateTime.Now;
        var weather = _weatherProvider();
        bool isPortrait = h > w;
        var scene = ClassifyWeatherScene(weather);
        bool weatherAnimated = false;

        if (!hasCustomBg)
        {
            weatherAnimated = DrawVaporWeatherBackdrop(canvas, w, h, scene, elapsed);
        }

        string timeStr = now.ToString("HH:mm");
        string dateStr = ItalianCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMM", ItalianCulture));
        string tempText = FormatWeatherTemp(weather, config.Weather.UseFahrenheit);

        // Huge clean centered clock
        float clockY = isPortrait ? 102f : 84f;
        DrawGlowingText(canvas, timeStr, w * 0.5f, clockY, SKTextAlign.Center, _fontHuge, SKColors.White, SynthFuchsia, glowRadius: 8f, glowAlpha: 145);

        // Cyan date beneath
        _textPaint.Color = SynthCyan;
        canvas.DrawText(dateStr, w * 0.5f, clockY + 30f, SKTextAlign.Center, _fontTitle, _textPaint);

        // Neon fuchsia horizon line
        float horizonY = isPortrait ? 156f : 134f;
        DrawNeonHorizonLine(canvas, 18f, w - 18f, horizonY, scene == SynthWeatherScene.Snow ? SynthCyan : SynthFuchsia);

        // Rounded pill card at bottom with weather icon, Lemon Yellow temp, and city
        var pillRect = isPortrait
            ? new SKRect(14f, h - 98f, w - 14f, h - 22f)
            : new SKRect(14f, 156f, w - 14f, 224f);
        float pillRadius = pillRect.Height * 0.5f;

        DrawGlassBar(canvas, pillRect, pillRadius, new SKColor(0x1B, 0x0F, 0x2E, 218), SynthFuchsia.WithAlpha(170));

        DrawWeatherIcon(canvas, pillRect.Left + 36f, pillRect.MidY, weather.WeatherCode, weather.IsDay, SynthCyan);

        _textPaint.Color = LemonYellow;
        canvas.DrawText(tempText, pillRect.Left + 68f, pillRect.MidY + 10f, SKTextAlign.Left, _fontBig, _textPaint);

        float cityMaxW = Math.Max(60f, pillRect.Width - 156f);
        _textPaint.Color = SKColors.White;
        DrawEllipsizedText(canvas, weather.CityName, pillRect.Right - 20f, pillRect.MidY - 2f, cityMaxW, _fontTitle, _textPaint, SKTextAlign.Right);

        _textPaint.Color = LemonVioletMuted;
        DrawEllipsizedText(canvas, weather.Description, pillRect.Right - 20f, pillRect.MidY + 16f, cityMaxW, _fontTiny, _textPaint, SKTextAlign.Right);

        if (!hasCustomBg)
        {
            DrawSynthWeatherParticlesOverlay(canvas, w, h, scene, elapsed, subtle: false);
        }

        return weatherAnimated;
    }

    // =========================================================================
    // SYNTHWAVE WEATHER-REACTIVE BACKDROPS & PRIMITIVES
    // =========================================================================
    private bool DrawWeatherReactiveSynthBackdrop(
        SKCanvas canvas, int w, int h, float horizonY, SynthWeatherScene scene, TimeSpan elapsed,
        bool isOutrunStyle, SKColor baseBgColor, SKColor gridColor, bool animateGrid)
    {
        bool isPortrait = h > w;

        // 1. Weather-matched sky gradient
        SKColor[] skyColors = scene switch
        {
            SynthWeatherScene.ClearNight or SynthWeatherScene.CloudyNight =>
                [new SKColor(0x06, 0x04, 0x16), new SKColor(0x14, 0x0B, 0x33), new SKColor(0x28, 0x10, 0x4E)],
            SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm =>
                [new SKColor(0x09, 0x05, 0x1E), new SKColor(0x1B, 0x0D, 0x3C), new SKColor(0x2F, 0x14, 0x52)],
            SynthWeatherScene.Snow =>
                [new SKColor(0x0A, 0x11, 0x2D), new SKColor(0x1B, 0x20, 0x4E), new SKColor(0x34, 0x29, 0x69)],
            SynthWeatherScene.Fog =>
                [new SKColor(0x15, 0x0F, 0x29), new SKColor(0x2D, 0x21, 0x4D), new SKColor(0x4A, 0x36, 0x6E)],
            _ => isOutrunStyle
                ? [SynthSkyTop, SynthSkyMid, new SKColor(0x52, 0x12, 0x5E)]
                : [baseBgColor, new SKColor(0x1E, 0x12, 0x38), new SKColor(0x33, 0x16, 0x4D)]
        };

        using (var skyShader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0), new SKPoint(0, horizonY),
            skyColors, new[] { 0f, 0.65f, 1f }, SKShaderTileMode.Clamp))
        {
            _fillPaint.Shader = skyShader;
            canvas.DrawRect(0, 0, w, horizonY, _fillPaint);
            _fillPaint.Shader = null;
        }

        // Occasional subtle sky lightning flash in Thunderstorm
        if (scene == SynthWeatherScene.Thunderstorm)
        {
            double stormCycle = elapsed.TotalSeconds % 3.6;
            if (stormCycle is > 2.85 and < 3.05)
            {
                _fillPaint.Color = new SKColor(0xC0, 0xF5, 0xFF, 48);
                canvas.DrawRect(0, 0, w, horizonY, _fillPaint);
            }
        }

        float cx = w * 0.5f;
        float sunCy = horizonY - (isPortrait ? 58f : 44f);
        float sunRadius = isOutrunStyle ? (isPortrait ? 60f : 56f) : (isPortrait ? 46f : 42f);

        // 2. Celestial body (Sun or Night Crescent Moon + Stars)
        if (scene is SynthWeatherScene.ClearNight or SynthWeatherScene.CloudyNight)
        {
            DrawSynthStars(canvas, w, horizonY, elapsed);
            DrawSynthCrescentMoon(canvas, isOutrunStyle ? cx : w * 0.78f, isOutrunStyle ? sunCy - 8f : 48f, isOutrunStyle ? 34f : 22f);
        }
        else if (scene is SynthWeatherScene.ClearDay or SynthWeatherScene.CloudyDay)
        {
            DrawStripedSynthSun(canvas, w, horizonY, cx, sunCy, sunRadius, skyColors[1]);
        }

        // 3. Synthwave neon-rimmed clouds (Cloudy / Rain / Thunderstorm)
        if (scene is SynthWeatherScene.CloudyDay or SynthWeatherScene.CloudyNight or SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm)
        {
            bool stormy = scene is SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm;
            SKColor rimA = stormy ? SynthCyan : SynthFuchsia;
            SKColor rimB = stormy ? LemonVioletSecondary : SynthCyan;
            DrawSynthwaveCloud(canvas, w * 0.25f, horizonY - (isPortrait ? 92f : 74f), 42f, stormy, rimA);
            DrawSynthwaveCloud(canvas, w * 0.74f, horizonY - (isPortrait ? 62f : 52f), 48f, stormy, rimB);
            if (stormy)
            {
                DrawSynthwaveCloud(canvas, w * 0.48f, horizonY - (isPortrait ? 112f : 90f), 54f, true, SynthFuchsia);
            }
        }

        // 4. Fog lavender mist bands over horizon
        if (scene == SynthWeatherScene.Fog)
        {
            DrawSynthFogBands(canvas, w, horizonY, elapsed);
        }

        // 5. Dark floor + perspective grid
        SKColor floorTop = scene == SynthWeatherScene.Snow ? new SKColor(0x16, 0x1A, 0x3D) : new SKColor(0x21, 0x0A, 0x38);
        using (var floorShader = SKShader.CreateLinearGradient(
            new SKPoint(0, horizonY), new SKPoint(0, h),
            new[] { floorTop, SynthFloorDark }, SKShaderTileMode.Clamp))
        {
            _fillPaint.Shader = floorShader;
            canvas.DrawRect(0, horizonY, w, h - horizonY, _fillPaint);
            _fillPaint.Shader = null;
        }

        SKColor effectiveGrid = scene == SynthWeatherScene.Snow ? SynthCyan.WithAlpha(155) : gridColor;
        DrawPerspectiveGrid(canvas, w, h, horizonY, effectiveGrid, elapsed, animated: animateGrid);

        // Horizon neon glow line (for Outrun style or snowy/foggy horizon accent)
        if (isOutrunStyle)
        {
            DrawNeonHorizonLine(canvas, 0, w, horizonY, scene == SynthWeatherScene.Fog ? LemonVioletSecondary : SynthCyan);
        }

        return animateGrid
            || scene is SynthWeatherScene.ClearNight or SynthWeatherScene.CloudyNight
                or SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm
                or SynthWeatherScene.Snow or SynthWeatherScene.Fog;
    }

    private bool DrawVaporWeatherBackdrop(SKCanvas canvas, int w, int h, SynthWeatherScene scene, TimeSpan elapsed)
    {
        SKColor centerColor = scene switch
        {
            SynthWeatherScene.ClearNight or SynthWeatherScene.CloudyNight => new SKColor(0x22, 0x12, 0x4A),
            SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm => new SKColor(0x24, 0x10, 0x45),
            SynthWeatherScene.Snow => new SKColor(0x1D, 0x2B, 0x5C),
            SynthWeatherScene.Fog => new SKColor(0x3D, 0x2C, 0x61),
            _ => new SKColor(0x3E, 0x14, 0x57)
        };

        using (var radial = SKShader.CreateRadialGradient(
            new SKPoint(w * 0.5f, h * 0.38f),
            Math.Max(w, h) * 0.78f,
            new[] { centerColor, new SKColor(0x1C, 0x0C, 0x32), new SKColor(0x0D, 0x07, 0x18) },
            new[] { 0f, 0.55f, 1f },
            SKShaderTileMode.Clamp))
        {
            _fillPaint.Shader = radial;
            canvas.DrawRect(0, 0, w, h, _fillPaint);
            _fillPaint.Shader = null;
        }

        float horizonY = h > w ? 156f : 134f;
        if (scene is SynthWeatherScene.ClearNight or SynthWeatherScene.CloudyNight)
        {
            DrawSynthStars(canvas, w, horizonY, elapsed);
            DrawSynthCrescentMoon(canvas, w - 42f, 34f, 18f);
        }
        else if (scene is SynthWeatherScene.ClearDay or SynthWeatherScene.CloudyDay)
        {
            DrawStripedSynthSun(canvas, w, horizonY, w * 0.5f, horizonY - 22f, 38f, centerColor);
        }

        if (scene is SynthWeatherScene.CloudyDay or SynthWeatherScene.CloudyNight or SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm)
        {
            bool stormy = scene is SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm;
            DrawSynthwaveCloud(canvas, 56f, 44f, 32f, stormy, SynthFuchsia);
            DrawSynthwaveCloud(canvas, w - 58f, 52f, 36f, stormy, SynthCyan);
        }

        if (scene == SynthWeatherScene.Fog)
        {
            DrawSynthFogBands(canvas, w, horizonY, elapsed);
        }

        return scene is SynthWeatherScene.ClearNight or SynthWeatherScene.CloudyNight
            or SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm
            or SynthWeatherScene.Snow or SynthWeatherScene.Fog;
    }

    private void DrawStripedSynthSun(SKCanvas canvas, int w, float horizonY, float sunCx, float sunCy, float sunRadius, SKColor stripeCutColor)
    {
        canvas.Save();
        canvas.ClipRect(new SKRect(0, 0, w, horizonY));

        using (var sunShader = SKShader.CreateLinearGradient(
            new SKPoint(sunCx, sunCy - sunRadius),
            new SKPoint(sunCx, sunCy + sunRadius),
            new[] { SynthSunYellow, SynthSunOrange, SynthFuchsia },
            new[] { 0f, 0.52f, 1f },
            SKShaderTileMode.Clamp))
        {
            _fillPaint.Shader = sunShader;
            canvas.DrawCircle(sunCx, sunCy, sunRadius, _fillPaint);
            _fillPaint.Shader = null;
        }

        _fillPaint.Color = stripeCutColor;
        float[] cutOffsets = [0.16f, 0.34f, 0.50f, 0.65f, 0.79f];
        float[] cutHeights = [2.2f, 3.0f, 3.8f, 4.8f, 5.8f];
        for (int i = 0; i < cutOffsets.Length; i++)
        {
            float y = sunCy + sunRadius * cutOffsets[i];
            canvas.DrawRect(sunCx - sunRadius - 2f, y, sunRadius * 2f + 4f, cutHeights[i], _fillPaint);
        }

        canvas.Restore();
    }

    private void DrawSynthCrescentMoon(SKCanvas canvas, float cx, float cy, float radius)
    {
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 7f))
        {
            _fillPaint.MaskFilter = blur;
            _fillPaint.Color = SynthCyan.WithAlpha(135);
            canvas.DrawCircle(cx, cy, radius + 2f, _fillPaint);
            _fillPaint.MaskFilter = null;
        }

        // Crescent drawn via even-odd difference path so the background shows through cleanly
        canvas.SaveLayer(new SKRect(cx - radius - 4, cy - radius - 4, cx + radius + 4, cy + radius + 4), null);
        _fillPaint.Color = new SKColor(0xE8, 0xF7, 0xFF);
        canvas.DrawCircle(cx, cy, radius, _fillPaint);

        _fillPaint.BlendMode = SKBlendMode.Clear;
        canvas.DrawCircle(cx + radius * 0.42f, cy - radius * 0.24f, radius * 0.88f, _fillPaint);
        _fillPaint.BlendMode = SKBlendMode.SrcOver;
        canvas.Restore();
    }

    private void DrawSynthStars(SKCanvas canvas, int w, float maxY, TimeSpan elapsed)
    {
        // Deterministic starfield (zero allocations) with gentle twinkling
        const int count = 24;
        for (int i = 0; i < count; i++)
        {
            float sx = ((i * 73 + 19) % 100) / 100f * (w - 16f) + 8f;
            float sy = ((i * 41 + 11) % 100) / 100f * Math.Max(20f, maxY - 22f) + 8f;
            double twinkle = 0.45 + 0.55 * Math.Sin(elapsed.TotalSeconds * 2.2 + i * 1.37);
            byte alpha = (byte)(95 + (int)(160 * twinkle));
            _fillPaint.Color = (i % 4 == 0 ? SynthCyan : (i % 5 == 0 ? SynthFuchsia : SKColors.White)).WithAlpha(alpha);
            float r = (i % 3 == 0) ? 1.6f : 1.0f;
            canvas.DrawCircle(sx, sy, r, _fillPaint);
        }
    }

    private void DrawSynthwaveCloud(SKCanvas canvas, float cx, float cy, float width, bool stormy, SKColor rimColor)
    {
        float r1 = width * 0.28f;
        float r2 = width * 0.36f;
        float r3 = width * 0.25f;

        _scratchPath.Reset();
        _scratchPath.AddCircle(cx - width * 0.26f, cy + 3f, r1);
        _scratchPath.AddCircle(cx, cy - 5f, r2);
        _scratchPath.AddCircle(cx + width * 0.28f, cy + 4f, r3);
        _scratchPath.AddRoundRect(new SKRect(cx - width * 0.50f, cy + 2f, cx + width * 0.52f, cy + r1 + 6f), 6f, 6f);

        _fillPaint.Color = stormy ? new SKColor(0x1A, 0x0D, 0x33, 225) : new SKColor(0x27, 0x13, 0x4A, 215);
        canvas.DrawPath(_scratchPath, _fillPaint);

        _strokePaint.Color = rimColor.WithAlpha(stormy ? (byte)165 : (byte)190);
        _strokePaint.StrokeWidth = 1.4f;
        canvas.DrawLine(cx - width * 0.46f, cy + r1 + 6f, cx + width * 0.48f, cy + r1 + 6f, _strokePaint);
    }

    private void DrawSynthFogBands(SKCanvas canvas, int w, float horizonY, TimeSpan elapsed)
    {
        float drift = (float)(Math.Sin(elapsed.TotalSeconds * 0.55) * 18.0);
        SKColor[] bandColors =
        [
            new SKColor(0xC4, 0xB5, 0xFD, 42),
            new SKColor(0xA7, 0x8B, 0xFA, 56),
            new SKColor(0xDD, 0xD6, 0xFE, 36)
        ];

        for (int i = 0; i < bandColors.Length; i++)
        {
            float by = horizonY - 26f + i * 16f;
            float offsetX = i % 2 == 0 ? drift : -drift;
            _fillPaint.Color = bandColors[i];
            canvas.DrawRoundRect(new SKRect(-24f + offsetX, by, w + 24f + offsetX, by + 11f), 6f, 6f, _fillPaint);
        }
    }

    private void DrawSynthWeatherParticlesOverlay(
        SKCanvas canvas, int w, int h, SynthWeatherScene scene, TimeSpan elapsed, bool subtle)
    {
        if (scene is SynthWeatherScene.Rain or SynthWeatherScene.Thunderstorm)
        {
            int dropCount = subtle ? 18 : 28;
            byte alpha = subtle ? (byte)125 : (byte)195;
            _strokePaint.StrokeWidth = 1.35f;

            for (int i = 0; i < dropCount; i++)
            {
                double speed = 135.0 + (i % 5) * 28.0;
                float startX = ((i * 53 + 7) % 100) / 100f * (w + 40f) - 10f;
                float startY = (float)(((i * 37) + elapsed.TotalSeconds * speed) % (h + 24f)) - 12f;
                float len = 9f + (i % 3) * 3f;
                _strokePaint.Color = (i % 4 == 0 ? LemonVioletSecondary : SynthCyan).WithAlpha(alpha);
                canvas.DrawLine(startX, startY, startX - len * 0.35f, startY + len, _strokePaint);
            }

            // Periodic neon lightning bolt during Thunderstorm
            if (scene == SynthWeatherScene.Thunderstorm)
            {
                double stormCycle = elapsed.TotalSeconds % 3.6;
                if (stormCycle is > 2.86 and < 3.04)
                {
                    float lx = w * 0.72f;
                    _scratchPath.Reset();
                    _scratchPath.MoveTo(lx, 12f);
                    _scratchPath.LineTo(lx - 10f, 44f);
                    _scratchPath.LineTo(lx - 2f, 44f);
                    _scratchPath.LineTo(lx - 14f, 84f);
                    _scratchPath.LineTo(lx + 4f, 40f);
                    _scratchPath.LineTo(lx - 4f, 40f);
                    _scratchPath.Close();

                    _fillPaint.Color = new SKColor(0xE0, 0xFF, 0xFF, 235);
                    canvas.DrawPath(_scratchPath, _fillPaint);
                }
            }
        }
        else if (scene == SynthWeatherScene.Snow)
        {
            int flakeCount = subtle ? 22 : 34;
            byte alpha = subtle ? (byte)155 : (byte)220;

            for (int i = 0; i < flakeCount; i++)
            {
                double fallSpeed = 24.0 + (i % 4) * 9.0;
                float baseX = ((i * 67 + 13) % 100) / 100f * w;
                float sway = (float)(Math.Sin(elapsed.TotalSeconds * 1.6 + i * 0.9) * 8.0);
                float fx = (baseX + sway + w) % w;
                float fy = (float)(((i * 29) + elapsed.TotalSeconds * fallSpeed) % (h + 12f)) - 6f;
                float r = 1.4f + (i % 3) * 0.75f;
                _fillPaint.Color = (i % 3 == 0 ? SynthCyan : SKColors.White).WithAlpha(alpha);
                canvas.DrawCircle(fx, fy, r, _fillPaint);
            }
        }
    }

    private void DrawOutrunBackdrop(
        SKCanvas canvas, int w, int h, float horizonY, float sunCx, float sunCy, float sunRadius,
        TimeSpan elapsed, bool drawSunAndSky)
    {
        if (drawSunAndSky)
        {
            using (var skyShader = SKShader.CreateLinearGradient(
                new SKPoint(0, 0), new SKPoint(0, horizonY),
                new[] { SynthSkyTop, SynthSkyMid, new SKColor(0x52, 0x12, 0x5E) },
                new[] { 0f, 0.65f, 1f },
                SKShaderTileMode.Clamp))
            {
                _fillPaint.Shader = skyShader;
                canvas.DrawRect(0, 0, w, horizonY, _fillPaint);
                _fillPaint.Shader = null;
            }

            DrawStripedSynthSun(canvas, w, horizonY, sunCx, sunCy, sunRadius, new SKColor(0x3D, 0x10, 0x56));

            using (var floorShader = SKShader.CreateLinearGradient(
                new SKPoint(0, horizonY), new SKPoint(0, h),
                new[] { new SKColor(0x21, 0x0A, 0x38), SynthFloorDark },
                SKShaderTileMode.Clamp))
            {
                _fillPaint.Shader = floorShader;
                canvas.DrawRect(0, horizonY, w, h - horizonY, _fillPaint);
                _fillPaint.Shader = null;
            }

            DrawPerspectiveGrid(canvas, w, h, horizonY, SynthFuchsia.WithAlpha(185), elapsed, animated: true);
        }

        DrawNeonHorizonLine(canvas, 0, w, horizonY, SynthCyan);
    }

    private void DrawVaporRadialBackdrop(SKCanvas canvas, int w, int h)
    {
        using var radial = SKShader.CreateRadialGradient(
            new SKPoint(w * 0.5f, h * 0.38f),
            Math.Max(w, h) * 0.78f,
            new[] { new SKColor(0x3E, 0x14, 0x57), new SKColor(0x1C, 0x0C, 0x32), new SKColor(0x0D, 0x07, 0x18) },
            new[] { 0f, 0.55f, 1f },
            SKShaderTileMode.Clamp);
        _fillPaint.Shader = radial;
        canvas.DrawRect(0, 0, w, h, _fillPaint);
        _fillPaint.Shader = null;
    }

    private void DrawPerspectiveGrid(
        SKCanvas canvas, int w, int h, float horizonY, SKColor lineColor, TimeSpan elapsed, bool animated)
    {
        float floorH = h - horizonY;
        if (floorH <= 4f)
            return;

        canvas.Save();
        canvas.ClipRect(new SKRect(0, horizonY, w, h));

        _strokePaint.Color = lineColor;
        _strokePaint.StrokeWidth = 1f;

        // Vertical perspective rays converging toward vanishing point
        float vanishX = w * 0.5f;
        const int halfRays = 7;
        for (int i = -halfRays; i <= halfRays; i++)
        {
            float topX = vanishX + i * (w * 0.085f);
            float botX = vanishX + i * (w * 0.28f);
            canvas.DrawLine(topX, horizonY, botX, h, _strokePaint);
        }

        // Horizontal depth lines (quadratic spacing for true perspective)
        const int hLines = 7;
        double phase = animated ? (elapsed.TotalSeconds * 0.75) % 1.0 : 0.0;
        for (int i = 0; i < hLines; i++)
        {
            float t = (float)((i + phase) / hLines);
            float y = horizonY + floorH * (t * t);
            byte alpha = (byte)Math.Clamp((int)(lineColor.Alpha * (0.35f + 0.65f * t)), 20, 235);
            _strokePaint.Color = lineColor.WithAlpha(alpha);
            canvas.DrawLine(0, y, w, y, _strokePaint);
        }

        canvas.Restore();
    }

    private void DrawNeonHorizonLine(SKCanvas canvas, float x1, float x2, float y, SKColor color)
    {
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 4f))
        {
            _strokePaint.MaskFilter = blur;
            _strokePaint.Color = color.WithAlpha(185);
            _strokePaint.StrokeWidth = 4f;
            canvas.DrawLine(x1, y, x2, y, _strokePaint);
            _strokePaint.MaskFilter = null;
        }

        _strokePaint.Color = color;
        _strokePaint.StrokeWidth = 1.6f;
        canvas.DrawLine(x1, y, x2, y, _strokePaint);
    }

    private void DrawCrtScanlines(SKCanvas canvas, int w, int h, byte alpha)
    {
        _fillPaint.Color = new SKColor(0, 0, 0, alpha);
        for (int y = 0; y < h; y += 3)
        {
            canvas.DrawRect(0, y, w, 1f, _fillPaint);
        }
    }

    private void DrawChamferedCard(SKCanvas canvas, SKRect rect, float cut, SKColor fill, SKColor border, SKColor accentTick)
    {
        _scratchPath.Reset();
        _scratchPath.MoveTo(rect.Left + cut, rect.Top);
        _scratchPath.LineTo(rect.Right, rect.Top);
        _scratchPath.LineTo(rect.Right, rect.Bottom - cut);
        _scratchPath.LineTo(rect.Right - cut, rect.Bottom);
        _scratchPath.LineTo(rect.Left, rect.Bottom);
        _scratchPath.LineTo(rect.Left, rect.Top + cut);
        _scratchPath.Close();

        _fillPaint.Color = fill;
        canvas.DrawPath(_scratchPath, _fillPaint);

        _strokePaint.Color = border;
        _strokePaint.StrokeWidth = 1.2f;
        canvas.DrawPath(_scratchPath, _strokePaint);

        // Accent chamfer ticks top-left & bottom-right
        _strokePaint.Color = accentTick;
        _strokePaint.StrokeWidth = 2f;
        canvas.DrawLine(rect.Left, rect.Top + cut, rect.Left + cut, rect.Top, _strokePaint);
        canvas.DrawLine(rect.Right - cut, rect.Bottom, rect.Right, rect.Bottom - cut, _strokePaint);
    }

    private void DrawGlassBar(SKCanvas canvas, SKRect rect, float radius, SKColor fill, SKColor border)
    {
        _fillPaint.Color = fill;
        canvas.DrawRoundRect(rect, radius, radius, _fillPaint);

        _strokePaint.Color = border;
        _strokePaint.StrokeWidth = 1.3f;
        canvas.DrawRoundRect(rect, radius, radius, _strokePaint);
    }

    private void DrawCornerBrackets(SKCanvas canvas, SKRect rect, SKColor color, float len, float strokeWidth)
    {
        _strokePaint.Color = color;
        _strokePaint.StrokeWidth = strokeWidth;

        // Top-left
        canvas.DrawLine(rect.Left, rect.Top, rect.Left + len, rect.Top, _strokePaint);
        canvas.DrawLine(rect.Left, rect.Top, rect.Left, rect.Top + len, _strokePaint);
        // Top-right
        canvas.DrawLine(rect.Right, rect.Top, rect.Right - len, rect.Top, _strokePaint);
        canvas.DrawLine(rect.Right, rect.Top, rect.Right, rect.Top + len, _strokePaint);
        // Bottom-left
        canvas.DrawLine(rect.Left, rect.Bottom, rect.Left + len, rect.Bottom, _strokePaint);
        canvas.DrawLine(rect.Left, rect.Bottom, rect.Left, rect.Bottom - len, _strokePaint);
        // Bottom-right
        canvas.DrawLine(rect.Right, rect.Bottom, rect.Right - len, rect.Bottom, _strokePaint);
        canvas.DrawLine(rect.Right, rect.Bottom, rect.Right, rect.Bottom - len, _strokePaint);
    }

    private void DrawNeonBoxGlow(SKCanvas canvas, SKRect rect, SKColor color, float radius, float blurSigma)
    {
        using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Outer, blurSigma);
        _strokePaint.MaskFilter = blur;
        _strokePaint.Color = color.WithAlpha(165);
        _strokePaint.StrokeWidth = 3f;
        canvas.DrawRoundRect(rect, radius, radius, _strokePaint);
        _strokePaint.MaskFilter = null;
    }

    private void DrawGlowingText(
        SKCanvas canvas, string text, float x, float y, SKTextAlign align,
        SKFont font, SKColor textColor, SKColor glowColor, float glowRadius, byte glowAlpha)
    {
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, glowRadius))
        {
            _textPaint.MaskFilter = blur;
            _textPaint.Color = glowColor.WithAlpha(glowAlpha);
            canvas.DrawText(text, x, y, align, font, _textPaint);
            _textPaint.MaskFilter = null;
        }

        _textPaint.Color = textColor;
        canvas.DrawText(text, x, y, align, font, _textPaint);
    }

    private void DrawAlbumArtSquare(
        SKCanvas canvas, SKRect rect, SKColor accent, float cornerRadius, bool drawBorder, float borderWidth = 1.5f)
    {
        canvas.Save();
        _scratchPath.Reset();
        _scratchPath.AddRoundRect(rect, cornerRadius, cornerRadius);
        canvas.ClipPath(_scratchPath, antialias: true);

        if (_cachedCoverThumb is not null)
        {
            using var img = SKImage.FromBitmap(_cachedCoverThumb);
            canvas.DrawImage(img, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        else
        {
            _fillPaint.Color = LemonVioletTrack;
            canvas.DrawRect(rect, _fillPaint);
            _textPaint.Color = accent;
            canvas.DrawText("♪", rect.MidX, rect.MidY + 16f, SKTextAlign.Center, _fontHero, _textPaint);
        }

        canvas.Restore();

        if (drawBorder)
        {
            _strokePaint.Color = accent;
            _strokePaint.StrokeWidth = borderWidth;
            canvas.DrawRoundRect(rect, cornerRadius, cornerRadius, _strokePaint);
        }
    }

    private void DrawSpinningVinylCover(SKCanvas canvas, float cx, float cy, float radius, float angleDegrees, SKColor ringColor)
    {
        // Outer neon fuchsia glow ring
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 6f))
        {
            _strokePaint.MaskFilter = blur;
            _strokePaint.Color = ringColor.WithAlpha(185);
            _strokePaint.StrokeWidth = 4.5f;
            canvas.DrawCircle(cx, cy, radius + 1f, _strokePaint);
            _strokePaint.MaskFilter = null;
        }

        // Clipped circular rotating album cover
        canvas.Save();
        _scratchPath.Reset();
        _scratchPath.AddCircle(cx, cy, radius);
        canvas.ClipPath(_scratchPath, antialias: true);

        canvas.RotateDegrees(angleDegrees, cx, cy);
        var artRect = new SKRect(cx - radius, cy - radius, cx + radius, cy + radius);

        if (_cachedCoverThumb is not null)
        {
            using var img = SKImage.FromBitmap(_cachedCoverThumb);
            canvas.DrawImage(img, artRect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
        }
        else
        {
            _fillPaint.Color = new SKColor(0x21, 0x12, 0x38);
            canvas.DrawCircle(cx, cy, radius, _fillPaint);
            _textPaint.Color = SynthCyan;
            canvas.DrawText("♪", cx, cy + 16f, SKTextAlign.Center, _fontHero, _textPaint);
        }

        // Subtle translucent vinyl grooves so the rotation is visibly tactile
        _strokePaint.Color = new SKColor(0, 0, 0, 62);
        _strokePaint.StrokeWidth = 1f;
        canvas.DrawCircle(cx, cy, radius * 0.80f, _strokePaint);
        canvas.DrawCircle(cx, cy, radius * 0.62f, _strokePaint);

        // Tiny radial highlight notch on vinyl so spin motion is unmistakable
        _strokePaint.Color = new SKColor(255, 255, 255, 95);
        _strokePaint.StrokeWidth = 2f;
        canvas.DrawLine(cx + radius * 0.34f, cy, cx + radius * 0.56f, cy, _strokePaint);

        canvas.Restore();

        // Crisp neon fuchsia outer rim
        _strokePaint.Color = ringColor;
        _strokePaint.StrokeWidth = 2.2f;
        canvas.DrawCircle(cx, cy, radius, _strokePaint);

        // Center vinyl label + spindle hole
        _fillPaint.Color = new SKColor(0x12, 0x09, 0x20);
        canvas.DrawCircle(cx, cy, 13f, _fillPaint);
        _strokePaint.Color = ringColor.WithAlpha(210);
        _strokePaint.StrokeWidth = 1.6f;
        canvas.DrawCircle(cx, cy, 13f, _strokePaint);

        _fillPaint.Color = new SKColor(0x09, 0x05, 0x12);
        canvas.DrawCircle(cx, cy, 4.5f, _fillPaint);
        _strokePaint.Color = SynthCyan.WithAlpha(180);
        _strokePaint.StrokeWidth = 1f;
        canvas.DrawCircle(cx, cy, 4.5f, _strokePaint);
    }

    private void DrawMiniPlayPauseIcon(SKCanvas canvas, float x, float y, float size, bool isPlaying, SKColor color)
    {
        _fillPaint.Color = color;
        if (isPlaying)
        {
            _scratchPath.Reset();
            _scratchPath.MoveTo(x, y);
            _scratchPath.LineTo(x, y + size);
            _scratchPath.LineTo(x + size * 0.88f, y + size * 0.5f);
            _scratchPath.Close();
            canvas.DrawPath(_scratchPath, _fillPaint);
        }
        else
        {
            float barW = MathF.Max(2f, size * 0.30f);
            float gap = MathF.Max(1.6f, size * 0.24f);
            canvas.DrawRoundRect(new SKRect(x, y, x + barW, y + size), 0.8f, 0.8f, _fillPaint);
            canvas.DrawRoundRect(new SKRect(x + barW + gap, y, x + barW * 2f + gap, y + size), 0.8f, 0.8f, _fillPaint);
        }
    }

    private void DrawGradientEqBars(
        SKCanvas canvas, float x, float baselineY, float width, float maxHeight,
        int bars, bool isPlaying, SKColor startColor, SKColor endColor)
    {
        float gap = 3f;
        float barW = Math.Max(2f, (width - gap * (bars - 1)) / bars);
        const float minRestHeight = 3f;

        for (int i = 0; i < bars; i++)
        {
            float t = bars > 1 ? (float)i / (bars - 1) : 0f;
            int srcIdx = Math.Clamp(
                bars == _spectrumBands.Length ? i : (int)Math.Round(t * (_spectrumBands.Length - 1)),
                0,
                _spectrumBands.Length - 1);

            float level = Math.Clamp(_spectrumBands[srcIdx], 0f, 1f);
            float bh = minRestHeight + (maxHeight - minRestHeight) * level;
            SKColor barColor = LerpColor(startColor, endColor, t);

            byte alpha = isPlaying
                ? (byte)(155 + (int)(90 * level))
                : (byte)115;

            _fillPaint.Color = barColor.WithAlpha(alpha);
            float bx = x + i * (barW + gap);
            canvas.DrawRoundRect(new SKRect(bx, baselineY - bh, bx + barW, baselineY), 1.5f, 1.5f, _fillPaint);
        }
    }

    private void DrawTimelineProgressRow(
        SKCanvas canvas,
        float left,
        float right,
        float centerY,
        float barHeight,
        float knobRadius,
        MediaSnapshot media,
        SKColor trackColor,
        SKColor startColor,
        SKColor endColor,
        SKColor knobColor,
        SKColor elapsedTimeColor,
        SKColor totalTimeColor)
    {
        float halfH = barHeight * 0.5f;

        if (!media.HasValidTimeline)
        {
            // Player did not report EndTime: hide timers and draw a subtle static track without fake scrolling
            _fillPaint.Color = trackColor;
            canvas.DrawRoundRect(new SKRect(left, centerY - halfH, right, centerY + halfH), halfH, halfH, _fillPaint);
            return;
        }

        DateTimeOffset nowUtc = _utcNowProvider();
        TimeSpan currentPos = media.GetCurrentPosition(nowUtc);
        TimeSpan totalDuration = media.TotalDuration;
        float frac = (float)media.GetProgressFraction(nowUtc);

        string elapsedStr = MediaSnapshot.FormatTrackTime(currentPos - media.StartTime);
        string totalStr = MediaSnapshot.FormatTrackTime(totalDuration);

        float textBaselineY = centerY + 3f;
        _textPaint.Color = elapsedTimeColor;
        canvas.DrawText(elapsedStr, left, textBaselineY, SKTextAlign.Left, _fontMicro, _textPaint);

        _textPaint.Color = totalTimeColor;
        canvas.DrawText(totalStr, right, textBaselineY, SKTextAlign.Right, _fontMicro, _textPaint);

        float leftReserve = MathF.Max(24f, _fontMicro.MeasureText(elapsedStr) + 6f);
        float rightReserve = MathF.Max(24f, _fontMicro.MeasureText(totalStr) + 6f);
        float trackLeft = left + leftReserve;
        float trackRight = right - rightReserve;
        if (trackRight <= trackLeft + 16f)
            return;

        _fillPaint.Color = trackColor;
        canvas.DrawRoundRect(new SKRect(trackLeft, centerY - halfH, trackRight, centerY + halfH), halfH, halfH, _fillPaint);

        float fillRight = trackLeft + (trackRight - trackLeft) * frac;
        if (fillRight > trackLeft + 1f)
        {
            using var shader = SKShader.CreateLinearGradient(
                new SKPoint(trackLeft, centerY), new SKPoint(trackRight, centerY),
                new[] { startColor, endColor }, SKShaderTileMode.Clamp);
            _fillPaint.Shader = shader;
            canvas.DrawRoundRect(new SKRect(trackLeft, centerY - halfH, fillRight, centerY + halfH), halfH, halfH, _fillPaint);
            _fillPaint.Shader = null;
        }

        // Soft glow + bright progress knob
        _fillPaint.Color = knobColor.WithAlpha(75);
        canvas.DrawCircle(fillRight, centerY, knobRadius + 2.2f, _fillPaint);
        _fillPaint.Color = knobColor;
        canvas.DrawCircle(fillRight, centerY, knobRadius, _fillPaint);
    }

    private void DrawCyberProgressFooter(
        SKCanvas canvas, SKRect rect, MediaSnapshot media, SKColor startColor, SKColor endColor)
    {
        // Top row: mini vector Play/Pause icon + Album (or source) left, status right
        string label = !string.IsNullOrWhiteSpace(media.AlbumTitle)
            ? media.AlbumTitle
            : FormatMediaSourceTag(media.SourceAppName);
        SKColor statusColor = media.IsPlaying ? endColor : LemonVioletMuted;

        DrawMiniPlayPauseIcon(canvas, rect.Left + 10f, rect.Top + 6.5f, 7f, media.IsPlaying, statusColor);
        _textPaint.Color = startColor;
        DrawEllipsizedText(canvas, label, rect.Left + 21f, rect.Top + 13.5f, rect.Width - 82f, _fontMicro, _textPaint);

        _textPaint.Color = statusColor;
        canvas.DrawText(media.IsPlaying ? "PLAYING" : "PAUSED", rect.Right - 10f, rect.Top + 13.5f, SKTextAlign.Right, _fontMicro, _textPaint);

        // Bottom row: real SMTC m:ss ━━●━━ m:ss timeline bar
        DrawTimelineProgressRow(
            canvas,
            left: rect.Left + 10f,
            right: rect.Right - 10f,
            centerY: rect.Bottom - 9.5f,
            barHeight: 4.5f,
            knobRadius: 3.3f,
            media: media,
            trackColor: LemonVioletTrack,
            startColor: startColor,
            endColor: endColor,
            knobColor: SKColors.White,
            elapsedTimeColor: LemonVioletText,
            totalTimeColor: LemonVioletMuted);
    }

    private void DrawOutrunProgressContent(SKCanvas canvas, SKRect rect, MediaSnapshot media)
    {
        string sub = !string.IsNullOrWhiteSpace(media.AlbumTitle)
            ? media.AlbumTitle
            : FormatMediaSourceTag(media.SourceAppName);

        _textPaint.Color = SynthCyan;
        DrawEllipsizedText(canvas, sub, rect.Left + 12f, rect.Top + 13.5f, rect.Width - 24f, _fontMicro, _textPaint);

        DrawTimelineProgressRow(
            canvas,
            left: rect.Left + 12f,
            right: rect.Right - 12f,
            centerY: rect.Bottom - 10.5f,
            barHeight: 4.5f,
            knobRadius: 3.4f,
            media: media,
            trackColor: new SKColor(0x2F, 0x16, 0x4E),
            startColor: SynthFuchsia,
            endColor: SynthCyan,
            knobColor: LemonYellow,
            elapsedTimeColor: SKColors.White,
            totalTimeColor: LemonVioletMuted);
    }

    private void DrawVaporProgressBar(SKCanvas canvas, float x, float y, float width, MediaSnapshot media)
    {
        string source = FormatMediaSourceTag(media.SourceAppName);
        _textPaint.Color = LemonVioletMuted;
        DrawEllipsizedText(canvas, string.IsNullOrWhiteSpace(media.AlbumTitle) ? source : media.AlbumTitle, x, y + 12f, width - 64f, _fontTiny, _textPaint);

        SKColor badgeColor = media.IsPlaying ? SynthFuchsia : LemonVioletMuted;
        string badgeText = media.IsPlaying ? "LIVE" : "PAUSED";
        float badgeTextW = _fontTiny.MeasureText(badgeText);
        DrawMiniPlayPauseIcon(canvas, x + width - badgeTextW - 11f, y + 4.5f, 7f, media.IsPlaying, badgeColor);
        _textPaint.Color = badgeColor;
        canvas.DrawText(badgeText, x + width, y + 12f, SKTextAlign.Right, _fontTiny, _textPaint);

        DrawTimelineProgressRow(
            canvas,
            left: x,
            right: x + width,
            centerY: y + 26f,
            barHeight: 4f,
            knobRadius: 3.2f,
            media: media,
            trackColor: new SKColor(0x2C, 0x16, 0x45),
            startColor: SynthCyan,
            endColor: SynthFuchsia,
            knobColor: SKColors.White,
            elapsedTimeColor: SKColors.White,
            totalTimeColor: LemonVioletMuted);
    }

    private static string FormatMediaSourceTag(string? sourceAppName)
    {
        if (string.IsNullOrWhiteSpace(sourceAppName))
            return "MEDIA";

        string clean = Path.GetFileNameWithoutExtension(sourceAppName.Trim());
        if (string.IsNullOrWhiteSpace(clean))
            return "MEDIA";

        if (clean.Contains("spotify", StringComparison.OrdinalIgnoreCase))
            return "SPOTIFY";
        if (clean.Contains("chrome", StringComparison.OrdinalIgnoreCase))
            return "CHROME";
        if (clean.Contains("edge", StringComparison.OrdinalIgnoreCase))
            return "EDGE";
        if (clean.Contains("firefox", StringComparison.OrdinalIgnoreCase))
            return "FIREFOX";

        return clean.Length > 12 ? clean[..12].ToUpperInvariant() : clean.ToUpperInvariant();
    }

    private static string FormatWeatherTemp(WeatherSnapshot weather, bool useFahrenheit)
    {
        if (!weather.HasData)
            return "--";
        double temp = useFahrenheit ? weather.TemperatureC * 9.0 / 5.0 + 32.0 : weather.TemperatureC;
        return $"{temp:0}{(useFahrenheit ? "°F" : "°C")}";
    }

    private static SKColor LerpColor(SKColor a, SKColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new SKColor(
            (byte)(a.Red + (b.Red - a.Red) * t),
            (byte)(a.Green + (b.Green - a.Green) * t),
            (byte)(a.Blue + (b.Blue - a.Blue) * t),
            (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));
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

        _fontHuge.Dispose();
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
