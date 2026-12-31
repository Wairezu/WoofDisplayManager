using System.Globalization;
using SkiaSharp;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering.Themes;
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
    private readonly LcdThemePainter _themePainter = new();
    private readonly WoofVisualThemeEngine _themeEngine = new();
    private readonly PerformanceModeTracker _performanceModeTracker = new();
    private ThemeDesignTokens _activeTokens = WoofThemeRegistry.Get(LcdThemeStyle.CleanModern);
    private string _lastFontFamilyKey = string.Empty;

    public RenderPerformanceMode CurrentPerformanceMode => _performanceModeTracker.CurrentMode;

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

    private void ApplyThemeTypography(ThemeTypography typography)
    {
        if (string.Equals(_lastFontFamilyKey, typography.PrimaryFontFamily, StringComparison.Ordinal))
            return;

        _lastFontFamilyKey = typography.PrimaryFontFamily;
        var boldTf = _themeEngine.GetTypeface(typography, bold: true);
        var regTf = _themeEngine.GetTypeface(typography, bold: false);

        _fontHuge.Typeface = boldTf;
        _fontHero.Typeface = boldTf;
        _fontGaugeTemp.Typeface = boldTf;
        _fontBig.Typeface = boldTf;
        _fontMetric.Typeface = boldTf;
        _fontClockCompact.Typeface = boldTf;
        _fontTitle.Typeface = boldTf;
        _fontBody.Typeface = regTf;
        _fontSmall.Typeface = boldTf;
        _fontTiny.Typeface = boldTf;
        _fontMicro.Typeface = boldTf;
    }

    public bool RenderFrame(SKCanvas canvas, int w, int h, AppConfig config, DisplayMode effectiveMode, TimeSpan elapsed)
    {
        canvas.ResetMatrix();
        _fillPaint.BlendMode = SKBlendMode.Src;
        _fillPaint.Color = SKColors.Black;
        canvas.DrawRect(0, 0, w, h, _fillPaint);
        _fillPaint.BlendMode = SKBlendMode.SrcOver;

        _activeTokens = _themeEngine.Resolve(config.Display.ThemeStyle, config.Display.AccentColorHex);
        var theme = _activeTokens.ToDescriptor();
        ApplyThemeTypography(_activeTokens.Typography);

        var fps = _fpsProvider();
        _performanceModeTracker.Update(fps, config.AutoSwitch.GameIdleGraceSeconds, _utcNowProvider().UtcDateTime);

        return effectiveMode switch
        {
            DisplayMode.GamingResources => RenderGamingMode(canvas, w, h, config, theme, elapsed),
            DisplayMode.MusicNowPlaying => RenderMusicMode(canvas, w, h, config, theme, elapsed),
            DisplayMode.AmbientWeather => RenderAmbientMode(canvas, w, h, config, theme, elapsed),
            DisplayMode.ScreenCast => RenderScreenCastMode(canvas, w, h, config, theme, elapsed),
            _ => RenderGamingMode(canvas, w, h, config, theme, elapsed)
        };
    }

    private bool RenderScreenCastMode(SKCanvas canvas, int w, int h, AppConfig config, LcdThemeDescriptor theme, TimeSpan elapsed)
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

            DrawScreenCastStatusCard(canvas, w, h, title, subtitle, theme, elapsed);
            return false;
        }

        DrawScreenCastStatusCard(canvas, w, h, "Screen Cast", "Cattura disponibile su Windows", theme, elapsed);
        return false;
    }

    private void DrawScreenCastStatusCard(
        SKCanvas canvas, int w, int h, string title, string subtitle, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        _themeEngine.DrawBackground(canvas, w, h, _activeTokens, elapsed, _performanceModeTracker.AllowDecorativeThemeAnimations);

        var card = new SKRect(14f, h * 0.24f, w - 14f, h * 0.76f);
        _themePainter.DrawThemedCard(canvas, card, theme, 240, theme.PrimaryAccent);

        // Top badge
        var badgeRect = new SKRect(card.MidX - 48f, card.Top + 14f, card.MidX + 48f, card.Top + 32f);
        _fillPaint.Color = theme.PrimaryAccent;
        canvas.DrawRoundRect(badgeRect, Math.Min(5f, theme.CornerRadius), Math.Min(5f, theme.CornerRadius), _fillPaint);

        _textPaint.Color = theme.BadgeForeground;
        canvas.DrawText("SCREEN CAST", card.MidX, badgeRect.Bottom - 5f, SKTextAlign.Center, _fontTiny, _textPaint);

        _textPaint.Color = theme.TextPrimary;
        DrawEllipsizedText(canvas, title, card.MidX, card.MidY + 8f, card.Width - 20f, _fontTitle, _textPaint, SKTextAlign.Center);

        _textPaint.Color = theme.TextMuted;
        DrawEllipsizedText(canvas, subtitle, card.MidX, card.Bottom - 16f, card.Width - 20f, _fontSmall, _textPaint, SKTextAlign.Center);
    }

    // =========================================================================
    // MODE 1: GAMING STATS — EDGE-TO-EDGE SYSTEM HUD (320×240 & 240×320)
    // =========================================================================
    private bool RenderGamingMode(
        SKCanvas canvas, int w, int h, AppConfig config, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        bool hasCustomBg = false;
        bool animated = false;
        bool allowDecorative = _performanceModeTracker.AllowDecorativeThemeAnimations;

        if (!string.IsNullOrWhiteSpace(config.Display.GamingBackgroundPath))
        {
            _gamingBgPlayer.EnsureLoaded(config.Display.GamingBackgroundPath, w, h);
            hasCustomBg = _gamingBgPlayer.HasImage;
        }

        if (hasCustomBg)
        {
            animated = DrawBackground(
                canvas, w, h,
                _gamingBgPlayer,
                config.Display.GamingBackgroundPath,
                config.Display.GamingBackgroundColorHex,
                config.Display.BackgroundOverlayOpacity,
                allowDecorative ? elapsed : TimeSpan.Zero) && allowDecorative;
        }
        else
        {
            animated = _themeEngine.DrawBackground(canvas, w, h, _activeTokens, elapsed, allowDecorative);
        }

        var hw = _hardwareProvider();
        var fps = _fpsProvider();
        var weather = _weatherProvider();
        var now = DateTime.Now;
        bool isRedesigned = WoofThemeIconPainter.HasCustomIconSet(theme.Style);
        byte cardAlpha = hasCustomBg
            ? (isRedesigned ? (byte)196 : (byte)202)
            : (isRedesigned ? (byte)218 : (byte)236);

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
                theme, cardAlpha, radius: 48f, strokeWidth: 10f, elapsed);

            DrawSemicircleGaugeCard(
                canvas, cpuRect, "CPU", hw.CpuTempC, hw.CpuLoadPercent,
                theme, cardAlpha, radius: 48f, strokeWidth: 10f, elapsed);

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

            DrawHudFpsCard(canvas, new SKRect(pad, bottomTop, fpsRight, bottomBottom), fps, theme, cardAlpha);
            DrawHudRamCard(canvas, new SKRect(ramLeft, bottomTop, ramRight, bottomBottom), hw, config.Display.ShowRamInGb, theme, cardAlpha);
            if (DrawHudClockWeatherDateCard(canvas, new SKRect(clockLeft, bottomTop, clockRight, bottomBottom), now, weather, config.Weather.UseFahrenheit, theme, cardAlpha, elapsed, allowDecorative))
                animated = true;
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
                theme, cardAlpha, radius: 40f, strokeWidth: 9.5f, elapsed);

            DrawSemicircleGaugeCard(
                canvas, new SKRect(pad + halfW + gap, pad, w - pad, pad + row1H),
                "CPU", hw.CpuTempC, hw.CpuLoadPercent,
                theme, cardAlpha, radius: 40f, strokeWidth: 9.5f, elapsed);

            DrawHudRamCard(canvas, new SKRect(pad, row2Top, w - pad, row2Top + row2H), hw, config.Display.ShowRamInGb, theme, cardAlpha);

            float fpsW = 104f;
            DrawHudFpsCard(canvas, new SKRect(pad, row3Top, pad + fpsW, h - pad), fps, theme, cardAlpha);
            if (DrawHudClockWeatherDateCard(canvas, new SKRect(pad + fpsW + gap, row3Top, w - pad, h - pad), now, weather, config.Weather.UseFahrenheit, theme, cardAlpha, elapsed, allowDecorative))
                animated = true;
        }

        return animated;
    }

    private void DrawSemicircleGaugeCard(
        SKCanvas canvas,
        SKRect rect,
        string label,
        float tempC,
        float loadPercent,
        LcdThemeDescriptor theme,
        byte cardAlpha,
        float radius,
        float strokeWidth,
        TimeSpan elapsed)
    {
        _themePainter.DrawThemedCard(canvas, rect, theme, cardAlpha);

        float cy = rect.Top + rect.Height * 0.655f;
        float clampedRadius = Math.Min(radius, Math.Min(rect.Width * 0.5f - strokeWidth - 5f, cy - rect.Top - 21f));
        var tempFont = clampedRadius >= 44f ? _fontGaugeTemp : _fontMetric;
        SKColor fillColor = GetHudArcColor(tempC, theme.PrimaryAccent);

        _themeEngine.GaugePainter.DrawThermalGauge(
            canvas,
            rect,
            _activeTokens,
            label,
            tempC,
            loadPercent,
            fillColor,
            radius,
            strokeWidth,
            _fontSmall,
            tempFont,
            _fontMicro,
            _textPaint,
            elapsed,
            allowDecorativeAnimation: _performanceModeTracker.AllowDecorativeThemeAnimations);

        if (theme.Style == LcdThemeStyle.Western)
        {
            if (label.Equals("GPU", StringComparison.OrdinalIgnoreCase))
            {
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, rect.Right - 14f, rect.Bottom - 13f, 3.0f, seed: 1);
            }
            else
            {
                // Classic Outlaws revolver double-tap on the CPU brass/parchment card
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, rect.Right - 13f, rect.Bottom - 14f, 3.1f, seed: 3);
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, rect.Right - 24f, rect.Bottom - 9.5f, 2.5f, seed: 7);
            }
        }
    }

    private void DrawHudFpsCard(
        SKCanvas canvas, SKRect rect, FpsSnapshot fps, LcdThemeDescriptor theme, byte cardAlpha)
    {
        bool active = fps.IsGameActive && fps.CurrentFps > 0;
        _themePainter.DrawThemedCard(canvas, rect, theme, cardAlpha, active ? theme.PrimaryAccent : null);

        bool customIcons = WoofThemeIconPainter.HasCustomIconSet(theme.Style);
        bool isComic = theme.Style == LcdThemeStyle.ComicBook;
        bool isWestern = theme.Style == LcdThemeStyle.Western;
        float topY = theme.Style == LcdThemeStyle.AncientRome
            ? rect.Top + 22f
            : (isComic ? rect.Top + 15.5f : rect.Top + 20f);

        if (customIcons)
        {
            string fpsHeader = isComic ? "FPS!" : "FPS";
            float headerW = _fontSmall.MeasureText(fpsHeader);
            float startX = rect.MidX - (headerW + 14f) * 0.5f;
            _themeEngine.IconPainter.DrawHudIcon(canvas, startX + 5.5f, topY - 4f, 11f, HudIconKind.Fps, _activeTokens);
            _textPaint.Color = isComic ? new SKColor(0x0B, 0x0B, 0x10) : (active ? theme.PrimaryAccent : theme.TextMuted);
            canvas.DrawText(fpsHeader, startX + 14f, topY, SKTextAlign.Left, _fontSmall, _textPaint);
        }
        else
        {
            _textPaint.Color = active ? theme.PrimaryAccent : (theme.SegmentedArcs ? theme.SecondaryAccent : theme.TextMuted);
            canvas.DrawText("FPS", rect.MidX, topY, SKTextAlign.Center, _fontSmall, _textPaint);
        }

        // Theme-signature decorative backing behind FPS digits
        if (isWestern)
        {
            // Outlaws (1997) stacked ivory playing cards with heart suit pip
            var backCard = new SKRect(rect.Left + 11f, rect.Top + 25f, rect.Right - 14f, rect.Bottom - 22f);
            var frontCard = new SKRect(rect.Left + 14f, rect.Top + 28f, rect.Right - 11f, rect.Bottom - 19f);
            _fillPaint.Color = new SKColor(0xE8, 0xDB, 0xBE);
            canvas.DrawRoundRect(backCard, 3f, 3f, _fillPaint);
            _strokePaint.Color = new SKColor(0x4A, 0x2A, 0x10);
            _strokePaint.StrokeWidth = 1.1f;
            canvas.DrawRoundRect(backCard, 3f, 3f, _strokePaint);

            _fillPaint.Color = new SKColor(0xFF, 0xFB, 0xF0);
            canvas.DrawRoundRect(frontCard, 3f, 3f, _fillPaint);
            canvas.DrawRoundRect(frontCard, 3f, 3f, _strokePaint);

            // Mini Outlaws crimson/brown heart pip in top-left of card
            float hx = frontCard.Left + 6.5f;
            float hy = frontCard.Top + 7f;
            _fillPaint.Color = new SKColor(0x9E, 0x24, 0x18);
            canvas.DrawCircle(hx - 1.8f, hy - 0.8f, 2.0f, _fillPaint);
            canvas.DrawCircle(hx + 1.8f, hy - 0.8f, 2.0f, _fillPaint);
            _scratchPath.Reset();
            _scratchPath.MoveTo(hx - 3.6f, hy - 0.2f);
            _scratchPath.LineTo(hx, hy + 4.2f);
            _scratchPath.LineTo(hx + 3.6f, hy - 0.2f);
            _scratchPath.Close();
            canvas.DrawPath(_scratchPath, _fillPaint);

            // Iconic Outlaws revolver bullet hole punched through the top-right corner of the poker card!
            _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, frontCard.Right - 6.5f, frontCard.Top + 6.5f, 2.6f, seed: 11);
        }
        else if (isComic && active)
        {
            // Vintage American comic pop starburst behind live FPS digits
            float cx = rect.MidX;
            float cy = rect.MidY + 5f;
            _scratchPath.Reset();
            const int spikes = 12;
            for (int i = 0; i < spikes * 2; i++)
            {
                float a = i * MathF.PI / spikes;
                float r = (i % 2 == 0) ? 26f : 17.5f;
                float px = cx + MathF.Cos(a) * r;
                float py = cy + MathF.Sin(a) * (r * 0.72f);
                if (i == 0) _scratchPath.MoveTo(px, py); else _scratchPath.LineTo(px, py);
            }
            _scratchPath.Close();
            _fillPaint.Color = new SKColor(0xFF, 0xE0, 0x2E, 235);
            canvas.DrawPath(_scratchPath, _fillPaint);
            _strokePaint.Color = new SKColor(0x0A, 0x0A, 0x0E);
            _strokePaint.StrokeWidth = 1.6f;
            canvas.DrawPath(_scratchPath, _strokePaint);
        }

        string fpsVal = active ? $"{fps.CurrentFps}" : "--";
        var numFont = fpsVal.Length >= 4 ? _fontMetric : _fontBig;
        float numY = rect.MidY + (isComic ? 14f : 11f);
        if (isComic && active)
        {
            _textPaint.Color = new SKColor(0x0A, 0x0A, 0x0E);
            canvas.DrawText(fpsVal, rect.MidX + 1.5f, numY + 1.5f, SKTextAlign.Center, numFont, _textPaint);
        }
        _textPaint.Color = active ? theme.PrimaryAccent : theme.TextMuted.WithAlpha(165);
        canvas.DrawText(fpsVal, rect.MidX, numY, SKTextAlign.Center, numFont, _textPaint);

        _textPaint.Color = active ? theme.TextPrimary.WithAlpha(190) : theme.TextMuted.WithAlpha(140);
        canvas.DrawText(active ? fps.Source.ToUpperInvariant() : "IDLE", rect.MidX, rect.Bottom - 10f, SKTextAlign.Center, _fontMicro, _textPaint);
    }

    private void DrawHudRamCard(
        SKCanvas canvas, SKRect rect, HardwareSnapshot hw, bool showRamInGb, LcdThemeDescriptor theme, byte cardAlpha)
    {
        _themePainter.DrawThemedCard(canvas, rect, theme, cardAlpha);

        float ramPct = Math.Clamp(hw.RamLoadPercent, 0f, 100f);
        bool customIcons = WoofThemeIconPainter.HasCustomIconSet(theme.Style);
        bool isComic = theme.Style == LcdThemeStyle.ComicBook;
        float topY = theme.Style == LcdThemeStyle.AncientRome
            ? rect.Top + 22f
            : (isComic ? rect.Top + 15.5f : rect.Top + 20f);

        // Top-left: themed RAM icon + RAM label, Top-right: secondary metric
        float labelX = rect.Left + 9f;
        if (customIcons)
        {
            _themeEngine.IconPainter.DrawHudIcon(canvas, rect.Left + 14f, topY - 4f, 11f, HudIconKind.Ram, _activeTokens);
            labelX = rect.Left + 23f;
        }
        _textPaint.Color = isComic ? new SKColor(0x0B, 0x0B, 0x10) : (theme.SegmentedArcs ? theme.SecondaryAccent : theme.TextMuted);
        canvas.DrawText("RAM", labelX, topY, SKTextAlign.Left, _fontSmall, _textPaint);

        string topRightText = showRamInGb
            ? (hw.RamTotalGb > 0.1f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0}% • {1:0}GB", ramPct, hw.RamTotalGb)
                : string.Format(CultureInfo.InvariantCulture, "{0:0}%", ramPct))
            : (hw.RamTotalGb > 0.1f
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0} GB", hw.RamUsedGb, hw.RamTotalGb)
                : "-- GB");
        _textPaint.Color = isComic ? new SKColor(0x0B, 0x0B, 0x10) : theme.TextPrimary;
        canvas.DrawText(topRightText, rect.Right - 9f, topY, SKTextAlign.Right, _fontTiny, _textPaint);

        // Center: theme-specific RAM meter bar
        float barH = 13f;
        float barTop = rect.MidY - barH * 0.5f + (isComic ? 1f : -2f);
        var trackRect = new SKRect(rect.Left + 9f, barTop, rect.Right - 9f, barTop + barH);
        float ramFrac = ramPct / 100f;

        DrawThemedRamProgressBar(canvas, trackRect, ramFrac, theme);

        // Bottom-left: large bold primary metric (GB when showRamInGb is true, % otherwise)
        _textPaint.Color = theme.TextPrimary;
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

            _textPaint.Color = theme.TextMuted;
            canvas.DrawText("GB", rect.Left + 12f + numW, rect.Bottom - 14f, SKTextAlign.Left, _fontSmall, _textPaint);
        }
        else
        {
            canvas.DrawText($"{ramPct:0}%", rect.Left + 9f, rect.Bottom - 13f, SKTextAlign.Left, _fontMetric, _textPaint);
        }

        if (theme.Style == LcdThemeStyle.Pompompurin)
        {
            // Adorable mini Pompompurin doggy mascot in bottom-right of RAM card!
            _themeEngine.IconPainter.DrawPompompurinMascot(canvas, rect.Right - 22f, rect.Bottom - 19f, 22f, peeking: false);
        }
        else if (theme.Style == LcdThemeStyle.AncientRome)
        {
            // Hercules-style Ancient Roman legionary helmet (galea) in bottom-right of RAM card
            _themeEngine.IconPainter.DrawRomanHelmet(canvas, rect.Right - 21f, rect.Bottom - 19f, 25f, _activeTokens);
        }
        else if (theme.Style == LcdThemeStyle.Western)
        {
            // Outlaws revolver bullet hole in open bottom-right corner (clean separation from GB readout)
            _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, rect.Right - 15f, rect.Bottom - 16f, 2.9f, seed: 19);
        }
        else
        {
            _textPaint.Color = theme.TextMuted;
            canvas.DrawText("MEM", rect.Right - 9f, rect.Bottom - 14f, SKTextAlign.Right, _fontMicro, _textPaint);
        }
    }

    private void DrawThemedRamProgressBar(SKCanvas canvas, SKRect trackRect, float ramFrac, LcdThemeDescriptor theme)
    {
        switch (theme.Style)
        {
            case LcdThemeStyle.AncientRome:
            {
                // Carved terracotta & Olympic gold amphora blocks
                const int stones = 8;
                const float gap = 2.5f;
                float sw = (trackRect.Width - gap * (stones - 1)) / stones;
                int lit = (int)Math.Round(ramFrac * stones);
                for (int i = 0; i < stones; i++)
                {
                    var bRect = new SKRect(trackRect.Left + i * (sw + gap), trackRect.Top, trackRect.Left + i * (sw + gap) + sw, trackRect.Bottom);
                    _fillPaint.Color = i < lit ? (i >= stones - 2 ? theme.SecondaryAccent : theme.PrimaryAccent) : theme.TrackColor;
                    canvas.DrawRect(bRect, _fillPaint);
                    _strokePaint.Color = theme.CardBorder.WithAlpha(185);
                    _strokePaint.StrokeWidth = 1f;
                    canvas.DrawRect(bRect, _strokePaint);
                }
                return;
            }

            case LcdThemeStyle.Western:
            {
                // Iconic Outlaws (1997) glass mercury / dynamite crimson tube with left bulb & brass end-caps!
                float bulbR = trackRect.Height * 0.52f;
                float bulbCx = trackRect.Left + bulbR;
                float cy = trackRect.MidY;
                var tubeRect = new SKRect(bulbCx + 2f, trackRect.Top + 2f, trackRect.Right - 3f, trackRect.Bottom - 2f);

                // Dark smoked glass tube interior
                _fillPaint.Color = new SKColor(0x2D, 0x19, 0x0B);
                canvas.DrawRoundRect(tubeRect, 4f, 4f, _fillPaint);

                // Glowing crimson liquid fill
                float fillW = Math.Max(0f, tubeRect.Width * ramFrac);
                if (fillW >= 2f)
                {
                    _fillPaint.Color = new SKColor(0xC8, 0x26, 0x18);
                    canvas.DrawRoundRect(new SKRect(tubeRect.Left, tubeRect.Top + 1f, tubeRect.Left + fillW, tubeRect.Bottom - 1f), 3f, 3f, _fillPaint);
                    // Glass specular highlight streak along top of red liquid
                    _fillPaint.Color = new SKColor(0xFF, 0xB8, 0x8A, 165);
                    canvas.DrawRect(tubeRect.Left + 2f, tubeRect.Top + 2f, Math.Max(0f, fillW - 4f), 1.8f, _fillPaint);
                }

                // Antique brass rim around glass tube + right brass cap
                _strokePaint.Color = theme.CardBorder;
                _strokePaint.StrokeWidth = 1.6f;
                canvas.DrawRoundRect(tubeRect, 4f, 4f, _strokePaint);

                _fillPaint.Color = theme.CardBorder;
                canvas.DrawRect(tubeRect.Right - 2f, trackRect.Top + 1f, 4.5f, trackRect.Height - 2f, _fillPaint);

                // Left crimson glass thermometer bulb with specular glint
                _fillPaint.Color = new SKColor(0xC8, 0x26, 0x18);
                canvas.DrawCircle(bulbCx, cy, bulbR, _fillPaint);
                _strokePaint.Color = new SKColor(0x36, 0x1C, 0x07);
                _strokePaint.StrokeWidth = 1.5f;
                canvas.DrawCircle(bulbCx, cy, bulbR, _strokePaint);
                _fillPaint.Color = new SKColor(0xFF, 0xE2, 0xC4, 195);
                canvas.DrawCircle(bulbCx - 1.8f, cy - 1.8f, 1.8f, _fillPaint);
                return;
            }

            case LcdThemeStyle.ComicBook:
            {
                // Bold slanted black-inked comic power cells with hard shadow
                const int cells = 7;
                const float gap = 3f;
                float cw = (trackRect.Width - gap * (cells - 1) - 4f) / cells;
                int lit = (int)Math.Round(ramFrac * cells);
                for (int i = 0; i < cells; i++)
                {
                    float x0 = trackRect.Left + i * (cw + gap);
                    _scratchPath.Reset();
                    _scratchPath.MoveTo(x0 + 3.5f, trackRect.Top);
                    _scratchPath.LineTo(x0 + cw + 3.5f, trackRect.Top);
                    _scratchPath.LineTo(x0 + cw, trackRect.Bottom);
                    _scratchPath.LineTo(x0, trackRect.Bottom);
                    _scratchPath.Close();

                    _fillPaint.Color = i < lit ? (i >= cells - 2 ? theme.SecondaryAccent : theme.PrimaryAccent) : theme.TrackColor;
                    canvas.DrawPath(_scratchPath, _fillPaint);
                    _strokePaint.Color = new SKColor(0x05, 0x07, 0x0E);
                    _strokePaint.StrokeWidth = 1.6f;
                    canvas.DrawPath(_scratchPath, _strokePaint);
                }
                return;
            }

            case LcdThemeStyle.Pompompurin:
            {
                // Plush kawaii pastel candy pill bar with glossy cream highlight & blush dots
                float r = trackRect.Height * 0.5f;
                _fillPaint.Color = theme.TrackColor;
                canvas.DrawRoundRect(trackRect, r, r, _fillPaint);
                float fillW = trackRect.Width * ramFrac;
                if (fillW >= 4f)
                {
                    var fRect = new SKRect(trackRect.Left, trackRect.Top, Math.Min(trackRect.Right, trackRect.Left + Math.Max(12f, fillW)), trackRect.Bottom);
                    _fillPaint.Color = theme.PrimaryAccent;
                    canvas.DrawRoundRect(fRect, r, r, _fillPaint);
                    _fillPaint.Color = new SKColor(0xFF, 0xFF, 0xFF, 130);
                    canvas.DrawRoundRect(new SKRect(fRect.Left + 4f, fRect.Top + 2.5f, fRect.Right - 4f, fRect.Top + 5f), 1.5f, 1.5f, _fillPaint);
                }
                _strokePaint.Color = new SKColor(0x5A, 0x38, 0x25);
                _strokePaint.StrokeWidth = 1.5f;
                canvas.DrawRoundRect(trackRect, r, r, _strokePaint);
                return;
            }

            case LcdThemeStyle.Retro8Bit:
            {
                // Crisp zero-antialias 8-bit RPG mana bricks
                _fillPaint.IsAntialias = false;
                _strokePaint.IsAntialias = false;
                const int bricks = 10;
                const float gap = 2f;
                float bw = MathF.Floor((trackRect.Width - gap * (bricks - 1)) / bricks);
                int lit = (int)Math.Round(ramFrac * bricks);
                for (int i = 0; i < bricks; i++)
                {
                    float bx = MathF.Round(trackRect.Left + i * (bw + gap));
                    float by = MathF.Round(trackRect.Top);
                    _fillPaint.Color = i < lit ? (i >= bricks - 2 ? theme.SecondaryAccent : theme.CardBorder) : theme.TrackColor;
                    canvas.DrawRect(bx, by, bw, MathF.Round(trackRect.Height), _fillPaint);
                }
                _fillPaint.IsAntialias = true;
                _strokePaint.IsAntialias = true;
                return;
            }
        }

        // Clean & Cyberpunk — UNTOUCHED
        if (theme.SegmentedArcs)
        {
            int blocks = 12;
            const float blockGap = 2.5f;
            float blockW = (trackRect.Width - blockGap * (blocks - 1)) / blocks;
            int litBlocks = (int)Math.Round(ramFrac * blocks);

            for (int i = 0; i < blocks; i++)
            {
                float bx = trackRect.Left + i * (blockW + blockGap);
                var bRect = new SKRect(bx, trackRect.Top, bx + blockW, trackRect.Bottom);
                if (i < litBlocks)
                {
                    if (theme.UseGlow)
                    {
                        _fillPaint.Color = theme.PrimaryAccent.WithAlpha(55);
                        canvas.DrawRect(new SKRect(bRect.Left - 1, bRect.Top - 1, bRect.Right + 1, bRect.Bottom + 1), _fillPaint);
                    }
                    _fillPaint.Color = i >= blocks - 2 ? theme.SecondaryAccent : theme.PrimaryAccent;
                }
                else
                {
                    _fillPaint.Color = theme.TrackColor;
                }
                canvas.DrawRect(bRect, _fillPaint);
            }
        }
        else
        {
            float barRadius = theme.CornerRadius > 0f ? 6.5f : 0f;
            _fillPaint.Color = theme.TrackColor;
            canvas.DrawRoundRect(trackRect, barRadius, barRadius, _fillPaint);

            float fillW = trackRect.Width * ramFrac;
            if (fillW >= 2f)
            {
                float clampedFillW = Math.Max(10f, fillW);
                var fillRect = new SKRect(trackRect.Left, trackRect.Top, Math.Min(trackRect.Right, trackRect.Left + clampedFillW), trackRect.Bottom);
                _fillPaint.Color = theme.PrimaryAccent;
                canvas.DrawRoundRect(fillRect, barRadius, barRadius, _fillPaint);
            }
        }
    }

    private bool DrawHudClockWeatherDateCard(
        SKCanvas canvas,
        SKRect rect,
        DateTime now,
        WeatherSnapshot weather,
        bool useFahrenheit,
        LcdThemeDescriptor theme,
        byte cardAlpha,
        TimeSpan elapsed,
        bool allowDecorative)
    {
        _themePainter.DrawThemedCard(canvas, rect, theme, cardAlpha);

        // Top: Large readable Clock (HH:mm) — in Comics, neatly framed inside the yellow caption header bar
        bool isComic = theme.Style == LcdThemeStyle.ComicBook;
        float clockY = isComic
            ? rect.Top + 16.5f
            : (theme.Style == LcdThemeStyle.AncientRome ? rect.Top + 32f : rect.Top + 30f);
        _textPaint.Color = theme.TextPrimary;
        canvas.DrawText(
            now.ToString("HH:mm", CultureInfo.InvariantCulture),
            rect.MidX,
            clockY,
            SKTextAlign.Center,
            isComic ? _fontTitle : _fontClockCompact,
            _textPaint);

        // Middle: Theme-native weather icon + temperature
        double tempVal = useFahrenheit ? weather.TemperatureC * 9.0 / 5.0 + 32.0 : weather.TemperatureC;
        string unit = useFahrenheit ? "°F" : "°C";
        string weatherText = weather.HasData ? $"{tempVal:0}{unit}" : "--°C";

        float rowCy = rect.MidY + 5f;
        float textW = _fontSmall.MeasureText(weatherText);
        float iconW = WoofThemeIconPainter.HasCustomIconSet(theme.Style) ? 21f : 18f;
        float totalW = iconW + 4f + textW;
        float startX = rect.MidX - totalW * 0.5f;

        bool iconAnimated = false;
        if (WoofThemeIconPainter.HasCustomIconSet(theme.Style))
        {
            var iconKind = WoofThemeIconPainter.ClassifyWeatherIcon(weather.WeatherCode, weather.IsDay);
            iconAnimated = _themeEngine.IconPainter.DrawWeatherIcon(
                canvas, startX + iconW * 0.5f, rowCy, iconW, iconKind, _activeTokens, elapsed, allowDecorative);
        }
        else
        {
            canvas.Save();
            canvas.Translate(startX + iconW * 0.5f, rowCy);
            canvas.Scale(0.46f, 0.46f);
            DrawWeatherIcon(canvas, 0f, 0f, weather.WeatherCode, weather.IsDay, theme.PrimaryAccent);
            canvas.Restore();
        }

        _textPaint.Color = theme.PrimaryAccent;
        canvas.DrawText(weatherText, startX + iconW + 4f, rowCy + 4.5f, SKTextAlign.Left, _fontSmall, _textPaint);

        // Bottom: Date strictly in DD/MM/YY format (e.g. 17/12/26)
        string dateText = now.ToString("dd/MM/yy", CultureInfo.InvariantCulture);
        _textPaint.Color = theme.TextMuted;
        canvas.DrawText(dateText, rect.MidX, rect.Bottom - 12f, SKTextAlign.Center, _fontSmall, _textPaint);
        return iconAnimated;
    }

    private static SKColor GetHudArcColor(float tempC, SKColor accent) => tempC switch
    {
        >= 84f => new SKColor(0xEF, 0x44, 0x44), // Red hot alert
        >= 75f => new SKColor(0xF5, 0x9E, 0x0B), // Warm amber alert
        _ => accent
    };

    // =========================================================================
    // MODE 2: MUSIC (NOW PLAYING) — 13 UNIFIED THEMES (REAL SMTC + REAL FFT)
    // =========================================================================
    private bool RenderMusicMode(
        SKCanvas canvas, int w, int h, AppConfig config, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        var media = _mediaProvider();
        EnsureAlbumArtCached(media, w, h, elapsed);
        SampleAudioSpectrum(media.IsPlaying, elapsed);

        if (theme.Style == LcdThemeStyle.CyberpunkSynthwave)
        {
            return RenderMusicOutrunSunset(canvas, w, h, media, elapsed);
        }

        return RenderMusicThemed(canvas, w, h, media, theme, elapsed);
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

    private bool RenderMusicThemed(
        SKCanvas canvas, int w, int h, MediaSnapshot media, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        var now = DateTime.Now;
        bool isPortrait = h > w;

        // 1. Procedural theme backdrop + subtle blurred album art tint (pause decorative animation when music is paused)
        bool allowMusicAnim = _performanceModeTracker.AllowDecorativeThemeAnimations && media.IsPlaying;
        bool bgAnimated = _themeEngine.DrawBackground(canvas, w, h, _activeTokens, elapsed, allowMusicAnim);
        if (_cachedBlurredBg is not null)
        {
            _fillPaint.Color = new SKColor(255, 255, 255, 36);
            canvas.DrawBitmap(_cachedBlurredBg, 0, 0, _fillPaint);
        }

        // 2. Top themed header tag + current clock
        string sourceTag = FormatMediaSourceTag(media.SourceAppName);
        bool hasCustomIcons = WoofThemeIconPainter.HasCustomIconSet(theme.Style);
        bool isWestern = theme.Style == LcdThemeStyle.Western;
        bool isComic = theme.Style == LcdThemeStyle.ComicBook;
        bool isPompom = theme.Style == LcdThemeStyle.Pompompurin;
        bool isSpqr = theme.Style == LcdThemeStyle.AncientRome;
        float sec = (float)(allowMusicAnim ? elapsed.TotalSeconds : 0.0);

        if (isComic)
        {
            // Vintage American comic yellow caption bar across top
            var topStrip = new SKRect(10f, 3f, w - 10f, 20f);
            _fillPaint.Color = new SKColor(0xFF, 0xE0, 0x2E);
            canvas.DrawRect(topStrip, _fillPaint);
            _strokePaint.Color = new SKColor(0x0A, 0x0A, 0x0E);
            _strokePaint.StrokeWidth = 2.0f;
            canvas.DrawRect(topStrip, _strokePaint);
        }
        else if (isSpqr)
        {
            // Clean obsidian plaque over top Greek-key frieze so S.P.Q.R. // SPOTIFY & clock have crisp contrast
            var topStrip = new SKRect(10f, 3f, w - 10f, 20f);
            _fillPaint.Color = new SKColor(0x18, 0x10, 0x0C, 240);
            canvas.DrawRect(topStrip, _fillPaint);
            _strokePaint.Color = theme.PrimaryAccent.WithAlpha(210);
            _strokePaint.StrokeWidth = 1.2f;
            canvas.DrawRect(topStrip, _strokePaint);
        }

        float headerX = (isComic || isSpqr) ? 16f : 10f;
        if (hasCustomIcons)
        {
            _themeEngine.IconPainter.DrawHudIcon(canvas, headerX + 5f, 12.5f, 10f, HudIconKind.Music, _activeTokens);
            headerX += 14f;
        }
        _textPaint.Color = isWestern
            ? new SKColor(0xF6, 0xE2, 0xB8)
            : (isComic ? new SKColor(0x0B, 0x0B, 0x10) : (isSpqr ? theme.PrimaryAccent : theme.SecondaryAccent));
        DrawEllipsizedText(canvas, $"{theme.HeaderPrefix} // {sourceTag}", headerX, 16f, w - headerX - 58f, _fontMicro, _textPaint);

        _textPaint.Color = isWestern
            ? new SKColor(0xFF, 0xD2, 0x7A)
            : (isComic ? new SKColor(0xD6, 0x1A, 0x24) : theme.PrimaryAccent);
        canvas.DrawText(now.ToString("HH:mm"), (isComic || isSpqr) ? w - 16f : w - 10f, 16f, SKTextAlign.Right, _fontMicro, _textPaint);

        bool needsAnimation = media.IsPlaying || bgAnimated;
        float artRadius = Math.Min(8f, theme.CornerRadius);
        byte cardAlpha = hasCustomIcons ? (byte)236 : (byte)235;
        SKColor? artFallbackBg = hasCustomIcons ? theme.TrackColor : null;
        string playingLabel = theme.Style switch
        {
            LcdThemeStyle.AncientRome => media.IsPlaying ? "CANTVS OLYMPI" : "PAVSA",
            LcdThemeStyle.Western => media.IsPlaying ? "OUTLAWS SALOON" : "PAUSED",
            LcdThemeStyle.ComicBook => media.IsPlaying ? "NOW PLAYING!" : "PAUSED!",
            LcdThemeStyle.Pompompurin => media.IsPlaying ? "PURIN TUNES" : "PAUSED",
            LcdThemeStyle.Retro8Bit => media.IsPlaying ? "PLAYING BGM" : "PAUSE",
            _ => media.IsPlaying ? "NOW PLAYING" : "PAUSED"
        };

        if (!isPortrait)
        {
            var artFrame = new SKRect(10f, 24f, 126f, 140f);
            _themePainter.DrawThemedCard(canvas, artFrame, theme, cardAlpha, theme.PrimaryAccent);

            float artTopOffset = isSpqr ? 10f : (isComic ? 24f : 6f);
            var artRect = new SKRect(artFrame.Left + 6f, artFrame.Top + artTopOffset, artFrame.Right - 6f, artFrame.Bottom - 6f);
            if (isPompom && _cachedCoverThumb is null)
            {
                // Draw adorable Pompompurin mascot inside the album frame when no cover art is present!
                _fillPaint.Color = new SKColor(0xFF, 0xF5, 0xC4);
                canvas.DrawRoundRect(artRect, artRadius, artRadius, _fillPaint);
                _themeEngine.IconPainter.DrawPompompurinMascot(canvas, artRect.MidX, artRect.MidY + 6f, Math.Min(artRect.Width, artRect.Height) * 0.80f, peeking: false, sec: sec);
            }
            else if (isSpqr && _cachedCoverThumb is null)
            {
                // Hercules amphora obsidian medallion with Ancient Roman helmet when no cover art is present
                _fillPaint.Color = new SKColor(0x16, 0x0E, 0x0A);
                canvas.DrawRect(artRect, _fillPaint);
                _strokePaint.Color = theme.PrimaryAccent.WithAlpha(165);
                _strokePaint.StrokeWidth = 1.4f;
                canvas.DrawCircle(artRect.MidX, artRect.MidY, Math.Min(artRect.Width, artRect.Height) * 0.44f, _strokePaint);
                _themeEngine.IconPainter.DrawRomanHelmet(canvas, artRect.MidX + 2f, artRect.MidY + 2f, Math.Min(artRect.Width, artRect.Height) * 0.76f, _activeTokens);
            }
            else
            {
                DrawAlbumArtSquare(canvas, artRect, theme.PrimaryAccent, cornerRadius: artRadius, drawBorder: false, fallbackBg: artFallbackBg);
            }

            if (isComic)
            {
                _textPaint.Color = new SKColor(0x0B, 0x0B, 0x10);
                canvas.DrawText("COVER!", artFrame.MidX, artFrame.Top + 15.5f, SKTextAlign.Center, _fontMicro, _textPaint);
            }

            float textX = 136f;
            float textMaxW = w - textX - 10f;
            float eqBottomY = 138f;
            float eqHeight = 40f;
            bool hasTrackCard = isWestern || isComic;

            if (hasTrackCard)
            {
                // Western Outlaws parchment plaque or Comics vintage white/yellow panel behind Title/Artist/EQ
                var trackCard = new SKRect(132f, 24f, w - 10f, 140f);
                _themePainter.DrawThemedCard(canvas, trackCard, theme, cardAlpha);
                if (isWestern)
                {
                    _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, trackCard.Right - 14f, trackCard.Top + 12f, 2.9f, seed: 23);
                    _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, trackCard.Right - 27f, trackCard.Top + 14.5f, 2.3f, seed: 29);
                }
                textX = trackCard.Left + 10f;
                textMaxW = trackCard.Width - 20f;
                eqBottomY = trackCard.Bottom - 7f;
                eqHeight = isComic ? 32f : 36f;
            }

            SKColor statusColor = isComic
                ? new SKColor(0x0B, 0x0B, 0x10)
                : (media.IsPlaying ? theme.PrimaryAccent : theme.TextMuted);
            float statusY = isComic ? 39.5f : (isWestern ? 40f : 38f);
            DrawMiniPlayPauseIcon(canvas, textX, statusY - 7.5f, 7.5f, media.IsPlaying, isComic ? new SKColor(0xEE, 0x2A, 0x35) : statusColor);
            _textPaint.Color = statusColor;
            canvas.DrawText(playingLabel, textX + 11f, statusY, SKTextAlign.Left, _fontMicro, _textPaint);

            float titleY = isComic ? 65f : (isWestern ? 61f : 60f);
            if (DrawMarqueeText(canvas, media.Title, textX, titleY, textMaxW, _fontTitle, theme.TextPrimary, elapsed) && media.IsPlaying)
                needsAnimation = true;

            _textPaint.Color = theme.TextMuted;
            DrawEllipsizedText(canvas, media.Artist, textX, isComic ? 83f : 79f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, eqBottomY, textMaxW, eqHeight, SpectrumAnalyzer.BandCount, media.IsPlaying, theme.EqStart, theme.EqEnd);

            var footerCard = new SKRect(10f, 152f, w - 10f, h - 10f);
            _themePainter.DrawThemedCard(canvas, footerCard, theme, cardAlpha);
            DrawThemedMusicFooter(canvas, footerCard, media, theme);

            if (isPompom)
            {
                // Cute Pompompurin peeking on the top-right shoulder of the Music footer!
                _themeEngine.IconPainter.DrawPompompurinMascot(canvas, footerCard.Right - 28f, footerCard.Top - 5f, 28f, peeking: true, sec: sec);
            }
            else if (isSpqr)
            {
                // Ancient Roman helmet perched proudly on the top-right shoulder of the Music footer!
                _themeEngine.IconPainter.DrawRomanHelmet(canvas, footerCard.Right - 24f, footerCard.Top - 5f, 29f, _activeTokens, flipHorizontal: true);
            }
            else if (isWestern)
            {
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, footerCard.Right - 58f, footerCard.Top + 14f, 2.7f, seed: 31);
            }
        }
        else
        {
            const float frameSize = 138f;
            var artFrame = new SKRect((w - frameSize) / 2f, 24f, (w + frameSize) / 2f, 24f + frameSize);
            _themePainter.DrawThemedCard(canvas, artFrame, theme, cardAlpha, theme.PrimaryAccent);

            var artRect = new SKRect(artFrame.Left + 6f, artFrame.Top + (isSpqr ? 10f : 6f), artFrame.Right - 6f, artFrame.Bottom - 6f);
            if (isPompom && _cachedCoverThumb is null)
            {
                _fillPaint.Color = new SKColor(0xFF, 0xF5, 0xC4);
                canvas.DrawRoundRect(artRect, artRadius, artRadius, _fillPaint);
                _themeEngine.IconPainter.DrawPompompurinMascot(canvas, artRect.MidX, artRect.MidY + 6f, Math.Min(artRect.Width, artRect.Height) * 0.78f, peeking: false, sec: sec);
            }
            else if (isSpqr && _cachedCoverThumb is null)
            {
                _fillPaint.Color = new SKColor(0x16, 0x0E, 0x0A);
                canvas.DrawRect(artRect, _fillPaint);
                _themeEngine.IconPainter.DrawRomanHelmet(canvas, artRect.MidX + 2f, artRect.MidY + 2f, Math.Min(artRect.Width, artRect.Height) * 0.76f, _activeTokens);
            }
            else
            {
                DrawAlbumArtSquare(canvas, artRect, theme.PrimaryAccent, cornerRadius: artRadius, drawBorder: false, fallbackBg: artFallbackBg);
            }

            float textX = 14f;
            float textMaxW = w - 28f;
            SKColor statusColor = media.IsPlaying ? theme.PrimaryAccent : theme.TextMuted;
            DrawMiniPlayPauseIcon(canvas, textX, artFrame.Bottom + 11.5f, 7.5f, media.IsPlaying, statusColor);
            _textPaint.Color = statusColor;
            canvas.DrawText(playingLabel, textX + 11f, artFrame.Bottom + 19f, SKTextAlign.Left, _fontMicro, _textPaint);

            if (DrawMarqueeText(canvas, media.Title, textX, artFrame.Bottom + 41f, textMaxW, _fontTitle, theme.TextPrimary, elapsed) && media.IsPlaying)
                needsAnimation = true;

            _textPaint.Color = theme.TextMuted;
            DrawEllipsizedText(canvas, media.Artist, textX, artFrame.Bottom + 60f, textMaxW, _fontBody, _textPaint);

            DrawGradientEqBars(canvas, textX, h - 66f, textMaxW, 28f, SpectrumAnalyzer.BandCount, media.IsPlaying, theme.EqStart, theme.EqEnd);

            var footerCard = new SKRect(10f, h - 56f, w - 10f, h - 10f);
            _themePainter.DrawThemedCard(canvas, footerCard, theme, cardAlpha);
            DrawThemedMusicFooter(canvas, footerCard, media, theme);

            if (isSpqr)
                _themeEngine.IconPainter.DrawRomanHelmet(canvas, footerCard.Right - 22f, footerCard.Top - 2f, 26f, _activeTokens, flipHorizontal: true);
            else if (isWestern)
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, footerCard.Right - 56f, footerCard.Top + 14f, 2.7f, seed: 31);
        }

        return needsAnimation;
    }

    private void DrawThemedMusicFooter(SKCanvas canvas, SKRect footer, MediaSnapshot media, LcdThemeDescriptor theme)
    {
        float padX = 12f;
        string album = !string.IsNullOrWhiteSpace(media.AlbumTitle) ? media.AlbumTitle : media.Artist;
        _textPaint.Color = theme.TextMuted;
        DrawEllipsizedText(canvas, album, footer.Left + padX, footer.Top + 19f, footer.Width - 78f, _fontTiny, _textPaint);

        _textPaint.Color = media.IsPlaying ? theme.PrimaryAccent : theme.TextMuted;
        canvas.DrawText(media.IsPlaying ? "LIVE" : "PAUSED", footer.Right - padX, footer.Top + 19f, SKTextAlign.Right, _fontTiny, _textPaint);

        float barY = footer.Bottom - 20f;
        DrawTimelineProgressRow(
            canvas,
            left: footer.Left + padX,
            right: footer.Right - padX,
            centerY: barY,
            barHeight: 5f,
            knobRadius: 3.5f,
            media,
            trackColor: theme.TrackColor,
            startColor: theme.EqStart,
            endColor: theme.PrimaryAccent,
            knobColor: theme.TextPrimary,
            elapsedTimeColor: theme.TextPrimary,
            totalTimeColor: theme.TextMuted);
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

    // =========================================================================
    // MODE 3: AMBIENT WEATHER — 13 UNIFIED THEMES (WEATHER-REACTIVE SCENES)
    // =========================================================================
    private bool RenderAmbientMode(
        SKCanvas canvas, int w, int h, AppConfig config, LcdThemeDescriptor theme, TimeSpan elapsed)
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

        bool styleAnimated = theme.Style == LcdThemeStyle.CyberpunkSynthwave
            ? RenderAmbientOutrunSunset(canvas, w, h, config, hasCustomBg, elapsed)
            : RenderAmbientThemed(canvas, w, h, config, theme, hasCustomBg, elapsed);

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

    private bool RenderAmbientThemed(
        SKCanvas canvas, int w, int h, AppConfig config, LcdThemeDescriptor theme, bool hasCustomBg, TimeSpan elapsed)
    {
        var now = DateTime.Now;
        var weather = _weatherProvider();
        bool isPortrait = h > w;
        var scene = ClassifyWeatherScene(weather);
        bool animated = false;
        bool allowDecorative = _performanceModeTracker.AllowDecorativeThemeAnimations;
        TimeSpan effectiveElapsed = allowDecorative ? elapsed : TimeSpan.Zero;

        bool isRedesigned = WoofThemeIconPainter.HasCustomIconSet(theme.Style);
        var weatherIconKind = WoofThemeIconPainter.ClassifyWeatherIcon(weather.WeatherCode, weather.IsDay);

        if (!hasCustomBg)
        {
            animated = _themeEngine.DrawBackground(canvas, w, h, _activeTokens, elapsed, allowDecorative);
            if (isRedesigned)
            {
                if (_themeEngine.DrawWeatherAtmosphere(canvas, w, h, weather, _activeTokens, elapsed, allowDecorative) && allowDecorative)
                    animated = true;
            }
            else if (DrawThemedWeatherAtmosphere(canvas, w, h, scene, theme, effectiveElapsed) && allowDecorative)
            {
                animated = true;
            }
        }

        // Phase 1.2: NO top header bar — clean edge-to-edge clock + single date + weather with dynamic city name
        string timeStr = now.ToString("HH:mm");
        string singleDate = ItalianCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMMM", ItalianCulture));
        string tempText = FormatWeatherTemp(weather, config.Weather.UseFahrenheit);
        string cityLabel = FormatAmbientCityName(weather.CityName);
        byte cardAlpha = hasCustomBg ? (byte)195 : (isRedesigned ? (byte)214 : (byte)204);

        if (!isPortrait)
        {
            bool isComic = theme.Style == LcdThemeStyle.ComicBook;
            bool isPompom = theme.Style == LcdThemeStyle.Pompompurin;

            if (theme.Style == LcdThemeStyle.Retro8Bit)
            {
                // 8-Bit iconic open pixel-art sky + stepped pixel horizon with hard-shadow RPG clock & date banner
                _textPaint.Color = new SKColor(0x04, 0x03, 0x0C);
                canvas.DrawText(timeStr, w * 0.5f + 3f, 76f + 3f, SKTextAlign.Center, _fontHero, _textPaint);
                _textPaint.Color = theme.PrimaryAccent;
                canvas.DrawText(timeStr, w * 0.5f, 76f, SKTextAlign.Center, _fontHero, _textPaint);

                // Compact stepped pixel date ribbon
                var dateRibbon = new SKRect(56f, 88f, w - 56f, 114f);
                _themePainter.DrawThemedCard(canvas, dateRibbon, theme, 232, theme.SecondaryAccent);
                _textPaint.Color = theme.TextPrimary;
                DrawEllipsizedText(canvas, singleDate, dateRibbon.MidX, dateRibbon.MidY + 5f, dateRibbon.Width - 16f, _fontBody, _textPaint, SKTextAlign.Center);
            }
            else
            {
                var topCard = new SKRect(8f, 8f, w - 8f, 126f);
                _themePainter.DrawThemedCard(canvas, topCard, theme, cardAlpha);

                if (theme.Style == LcdThemeStyle.AncientRome)
                {
                    // Prominent Hercules-style Ancient Roman legionary helmet framing the clock on the left
                    _themeEngine.IconPainter.DrawRomanHelmet(canvas, topCard.Left + 44f, topCard.MidY - 2f, 46f, _activeTokens);
                }
                else if (theme.Style == LcdThemeStyle.Western)
                {
                    // Iconic Outlaws revolver bullet holes across the upper brass/parchment clock plaque
                    _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, topCard.Left + 24f, topCard.Top + 26f, 3.6f, seed: 37);
                    _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, topCard.Left + 36f, topCard.Top + 39f, 2.8f, seed: 41);
                    _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, topCard.Right - 24f, topCard.Top + 28f, 3.4f, seed: 43);
                }

                float clockY = topCard.Top + 72f;
                if (theme.UseGlow)
                {
                    DrawGlowingText(canvas, timeStr, topCard.MidX, clockY, SKTextAlign.Center, _fontHero, theme.TextPrimary, theme.GlowColor, glowRadius: 7f, glowAlpha: 140);
                }
                else
                {
                    if (isComic)
                    {
                        _textPaint.Color = new SKColor(0xFF, 0xE0, 0x2E);
                        canvas.DrawText(timeStr, topCard.MidX + 3f, clockY + 2.5f, SKTextAlign.Center, _fontHero, _textPaint);
                    }
                    _textPaint.Color = theme.TextPrimary;
                    canvas.DrawText(timeStr, topCard.MidX, clockY, SKTextAlign.Center, _fontHero, _textPaint);
                }

                _textPaint.Color = theme.SecondaryAccent;
                DrawEllipsizedText(canvas, singleDate, topCard.MidX, topCard.Bottom - 16f, topCard.Width - 24f, _fontTitle, _textPaint, SKTextAlign.Center);
            }

            var botCard = theme.Style == LcdThemeStyle.Retro8Bit
                ? new SKRect(8f, 128f, w - 8f, h - 18f)
                : new SKRect(8f, 134f, w - 8f, h - 8f);
            _themePainter.DrawThemedCard(canvas, botCard, theme, cardAlpha);

            if (isRedesigned)
            {
                if (_themeEngine.IconPainter.DrawWeatherIcon(canvas, botCard.Left + 38f, botCard.MidY + 2f, 46f, weatherIconKind, _activeTokens, effectiveElapsed, allowDecorative))
                    animated = true;
            }
            else
            {
                DrawWeatherIcon(canvas, botCard.Left + 34f, botCard.MidY, weather.WeatherCode, weather.IsDay, theme.PrimaryAccent);
            }

            float textLeft = isRedesigned ? botCard.Left + 72f : botCard.Left + 66f;
            float tempY = botCard.MidY + 4f;
            if (isComic)
            {
                _textPaint.Color = new SKColor(0x0A, 0x0A, 0x0E);
                canvas.DrawText(tempText, textLeft + 1.8f, tempY + 1.8f, SKTextAlign.Left, _fontBig, _textPaint);
            }
            _textPaint.Color = theme.PrimaryAccent;
            canvas.DrawText(tempText, textLeft, tempY, SKTextAlign.Left, _fontBig, _textPaint);

            // Replace textual weather description with the user's dynamic city name (clean scaling/ellipsis for long names)
            bool hasTelemetry = weather.HasData && (weather.HumidityPercent > 0 || weather.WindSpeedKmh > 0);
            float cityMaxW = hasTelemetry ? (botCard.Width - 160f) : (botCard.Width - 88f);
            _textPaint.Color = theme.TextPrimary;
            DrawFittedCityText(canvas, cityLabel, textLeft, botCard.Bottom - 15f, Math.Max(70f, cityMaxW), _fontBody, _fontSmall, _textPaint);

            if (hasTelemetry)
            {
                _textPaint.Color = theme.TextMuted;
                canvas.DrawText($"HUM {weather.HumidityPercent}%", botCard.Right - 12f, botCard.Top + 34f, SKTextAlign.Right, _fontTiny, _textPaint);
                _textPaint.Color = theme.SecondaryAccent;
                canvas.DrawText($"{weather.WindSpeedKmh:0} km/h", botCard.Right - 12f, botCard.Top + 56f, SKTextAlign.Right, _fontTiny, _textPaint);
            }

            if (isPompom)
            {
                // Adorable Pompompurin doggy mascot peeking right over the top-right edge of the weather card!
                _themeEngine.IconPainter.DrawPompompurinMascot(canvas, botCard.Right - 38f, botCard.Top - 7f, 40f, peeking: true, sec: (float)effectiveElapsed.TotalSeconds);
            }
            else if (theme.Style == LcdThemeStyle.Western)
            {
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, botCard.Right - 18f, botCard.Bottom - 15f, 3.0f, seed: 47);
            }
        }
        else
        {
            var topCard = new SKRect(8f, 8f, w - 8f, 154f);
            _themePainter.DrawThemedCard(canvas, topCard, theme, cardAlpha);

            if (theme.Style == LcdThemeStyle.Western)
            {
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, topCard.Left + 20f, topCard.Top + 22f, 3.2f, seed: 37);
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, topCard.Right - 20f, topCard.Top + 24f, 2.9f, seed: 43);
            }

            if (theme.UseGlow)
            {
                DrawGlowingText(canvas, timeStr, topCard.MidX, topCard.Top + 86f, SKTextAlign.Center, _fontHero, theme.TextPrimary, theme.GlowColor, glowRadius: 7f, glowAlpha: 140);
            }
            else
            {
                _textPaint.Color = theme.TextPrimary;
                canvas.DrawText(timeStr, topCard.MidX, topCard.Top + 86f, SKTextAlign.Center, _fontHero, _textPaint);
            }

            _textPaint.Color = theme.SecondaryAccent;
            DrawEllipsizedText(canvas, singleDate, topCard.MidX, topCard.Bottom - 20f, topCard.Width - 20f, _fontTitle, _textPaint, SKTextAlign.Center);

            var botCard = new SKRect(8f, 162f, w - 8f, h - 8f);
            _themePainter.DrawThemedCard(canvas, botCard, theme, cardAlpha);
            if (isRedesigned)
            {
                if (_themeEngine.IconPainter.DrawWeatherIcon(canvas, botCard.Left + 40f, botCard.Top + 46f, 48f, weatherIconKind, _activeTokens, effectiveElapsed, allowDecorative))
                    animated = true;
            }
            else
            {
                DrawWeatherIcon(canvas, botCard.Left + 38f, botCard.Top + 44f, weather.WeatherCode, weather.IsDay, theme.PrimaryAccent);
            }
            _textPaint.Color = theme.PrimaryAccent;
            canvas.DrawText(tempText, botCard.Left + 76f, botCard.Top + 54f, SKTextAlign.Left, _fontBig, _textPaint);

            _textPaint.Color = theme.TextPrimary;
            DrawFittedCityText(canvas, cityLabel, botCard.Left + 16f, botCard.Top + 92f, botCard.Width - 32f, _fontTitle, _fontBody, _textPaint);

            if (weather.HasData && (weather.HumidityPercent > 0 || weather.WindSpeedKmh > 0))
            {
                _textPaint.Color = theme.TextMuted;
                canvas.DrawText($"HUM {weather.HumidityPercent}%  •  {weather.WindSpeedKmh:0} km/h", botCard.Left + 16f, botCard.Bottom - 18f, SKTextAlign.Left, _fontSmall, _textPaint);
            }

            if (theme.Style == LcdThemeStyle.AncientRome)
            {
                _themeEngine.IconPainter.DrawRomanHelmet(canvas, botCard.Right - 28f, botCard.Top + 34f, 34f, _activeTokens, flipHorizontal: true);
            }
            else if (theme.Style == LcdThemeStyle.Western)
            {
                _themeEngine.IconPainter.DrawOutlawsBulletHole(canvas, botCard.Right - 18f, botCard.Bottom - 16f, 3.0f, seed: 47);
            }
        }

        if (!hasCustomBg && allowDecorative && !isRedesigned)
        {
            DrawSynthWeatherParticlesOverlay(canvas, w, h, scene, elapsed, subtle: true);
        }

        return animated && allowDecorative;
    }

    public static string FormatAmbientCityName(string? cityName)
        => string.IsNullOrWhiteSpace(cityName) ? "Local" : cityName.Trim();

    private static void DrawFittedCityText(
        SKCanvas canvas, string city, float x, float y, float maxWidth,
        SKFont preferredFont, SKFont compactFont, SKPaint paint,
        SKTextAlign align = SKTextAlign.Left)
    {
        if (string.IsNullOrWhiteSpace(city))
            return;

        if (preferredFont.MeasureText(city) <= maxWidth)
        {
            canvas.DrawText(city, x, y, align, preferredFont, paint);
            return;
        }

        DrawEllipsizedText(canvas, city, x, y, maxWidth, compactFont, paint, align);
    }

    private bool DrawThemedWeatherAtmosphere(
        SKCanvas canvas, int w, int h, SynthWeatherScene scene, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        switch (scene)
        {
            case SynthWeatherScene.ClearNight:
            case SynthWeatherScene.CloudyNight:
                DrawSynthStars(canvas, w, h * 0.45f, elapsed);
                DrawSynthCrescentMoon(canvas, w - 34f, 44f, 14f);
                if (scene == SynthWeatherScene.CloudyNight)
                    DrawSynthwaveCloud(canvas, w * 0.25f, 42f, 64f, stormy: false, rimColor: theme.SecondaryAccent.WithAlpha(140));
                return false;

            case SynthWeatherScene.ClearDay:
                _fillPaint.Color = theme.PrimaryAccent.WithAlpha(24);
                canvas.DrawCircle(w - 30f, 36f, 42f, _fillPaint);
                _fillPaint.Color = theme.PrimaryAccent.WithAlpha(44);
                canvas.DrawCircle(w - 30f, 36f, 22f, _fillPaint);
                return false;

            case SynthWeatherScene.CloudyDay:
                DrawSynthwaveCloud(canvas, w * 0.28f, 40f, 68f, stormy: false, rimColor: theme.PrimaryAccent.WithAlpha(120));
                DrawSynthwaveCloud(canvas, w * 0.74f, 48f, 58f, stormy: false, rimColor: theme.SecondaryAccent.WithAlpha(120));
                return false;

            case SynthWeatherScene.Rain:
            case SynthWeatherScene.Thunderstorm:
                DrawSynthwaveCloud(canvas, w * 0.3f, 36f, 74f, stormy: true, rimColor: theme.SecondaryAccent.WithAlpha(155));
                DrawSynthwaveCloud(canvas, w * 0.72f, 42f, 68f, stormy: true, rimColor: theme.PrimaryAccent.WithAlpha(145));
                return true;

            case SynthWeatherScene.Snow:
                _fillPaint.Color = new SKColor(0x90, 0xD8, 0xFF, 22);
                canvas.DrawRect(0, 0, w, h, _fillPaint);
                return true;

            case SynthWeatherScene.Fog:
                DrawSynthFogBands(canvas, w, h * 0.56f, elapsed);
                return false;

            default:
                return false;
        }
    }

    private bool RenderAmbientOutrunSunset(
        SKCanvas canvas, int w, int h, AppConfig config, bool hasCustomBg, TimeSpan elapsed)
    {
        var now = DateTime.Now;
        var weather = _weatherProvider();
        bool isPortrait = h > w;
        float horizonY = isPortrait ? h * 0.62f : h * 0.64f;
        var scene = ClassifyWeatherScene(weather);
        bool allowDecorative = _performanceModeTracker.AllowDecorativeThemeAnimations;

        // If user configured a custom background image/GIF/video, keep it visible without covering it with the opaque sky/sun!
        if (!hasCustomBg)
        {
            DrawWeatherReactiveSynthBackdrop(
                canvas, w, h, horizonY, scene, allowDecorative ? elapsed : TimeSpan.Zero,
                isOutrunStyle: true,
                baseBgColor: SynthSkyTop,
                gridColor: SynthFuchsia.WithAlpha(185),
                animateGrid: allowDecorative);
        }
        else
        {
            DrawNeonHorizonLine(canvas, 0, w, horizonY, SynthCyan);
        }

        string timeStr = now.ToString("HH:mm");
        string singleDate = ItalianCulture.TextInfo.ToTitleCase(now.ToString("ddd d MMMM", ItalianCulture));
        string tempText = FormatWeatherTemp(weather, config.Weather.UseFahrenheit);
        string cityLabel = FormatAmbientCityName(weather.CityName);

        // Giant white clock with cyan glow centered + ONE single date right below
        float clockY = isPortrait ? horizonY - 52f : horizonY - 40f;
        DrawGlowingText(canvas, timeStr, w * 0.5f, clockY, SKTextAlign.Center, _fontHuge, SKColors.White, SynthCyan, glowRadius: 9f, glowAlpha: 205);

        _textPaint.Color = SynthCyan;
        DrawEllipsizedText(canvas, singleDate, w * 0.5f, clockY + 24f, w - 24f, _fontTitle, _textPaint, SKTextAlign.Center);

        // Dark glass bar at bottom: weather icon, Lemon Yellow temp, dynamic city name, humidity & wind (NO duplicate date!)
        var glassRect = isPortrait
            ? new SKRect(10f, h - 86f, w - 10f, h - 12f)
            : new SKRect(10f, 168f, w - 10f, h - 10f);
        DrawGlassBar(canvas, glassRect, 10f, new SKColor(0x12, 0x08, 0x24, 206), SynthCyan.WithAlpha(155));

        DrawWeatherIcon(canvas, glassRect.Left + 30f, glassRect.MidY, weather.WeatherCode, weather.IsDay, SynthCyan);

        _textPaint.Color = LemonYellow;
        canvas.DrawText(tempText, glassRect.Left + 62f, glassRect.MidY + 10f, SKTextAlign.Left, _fontBig, _textPaint);

        float rightMaxW = Math.Max(68f, glassRect.Width - 150f);
        _textPaint.Color = SKColors.White;
        DrawFittedCityText(canvas, cityLabel, glassRect.Right - 12f, glassRect.MidY - 3f, rightMaxW, _fontTitle, _fontSmall, _textPaint, SKTextAlign.Right);

        if (weather.HasData && (weather.HumidityPercent > 0 || weather.WindSpeedKmh > 0))
        {
            _textPaint.Color = SynthCyan;
            canvas.DrawText($"HUM {weather.HumidityPercent}% • {weather.WindSpeedKmh:0} km/h", glassRect.Right - 12f, glassRect.MidY + 17f, SKTextAlign.Right, _fontTiny, _textPaint);
        }

        if (!hasCustomBg && allowDecorative)
        {
            DrawSynthWeatherParticlesOverlay(canvas, w, h, scene, elapsed, subtle: false);
        }

        // Animated perspective grid & weather particles ONLY in Desktop performance mode
        return !hasCustomBg && allowDecorative;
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
        SKCanvas canvas, SKRect rect, SKColor accent, float cornerRadius, bool drawBorder, float borderWidth = 1.5f, SKColor? fallbackBg = null)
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
            _fillPaint.Color = fallbackBg ?? LemonVioletTrack;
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
        _themeEngine.SpectrumPainter.DrawSpectrum(
            canvas,
            x,
            baselineY,
            width,
            maxHeight,
            bars,
            _spectrumBands,
            isPlaying,
            _activeTokens,
            startColor,
            endColor,
            TimeSpan.Zero);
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
        _themePainter.Dispose();
        _themeEngine.Dispose();
    }
}
