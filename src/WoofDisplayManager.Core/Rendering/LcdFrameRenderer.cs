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

    // Cached album art bitmaps (regenerated ONLY when track changes)
    private string _cachedTrackKey = string.Empty;
    private int _cachedArtW;
    private int _cachedArtH;
    private SKBitmap? _cachedCoverThumb;
    private SKBitmap? _cachedBlurredBg;
    private double _marqueeStartSeconds;

    // Reusable SkiaSharp resources (zero per-frame allocations)
    private readonly SKTypeface _regularTypeface;
    private readonly SKTypeface _boldTypeface;

    private readonly SKFont _fontHero;
    private readonly SKFont _fontBig;
    private readonly SKFont _fontMetric;
    private readonly SKFont _fontTitle;
    private readonly SKFont _fontBody;
    private readonly SKFont _fontSmall;
    private readonly SKFont _fontTiny;

    private readonly SKPaint _fillPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _strokePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPaint _textPaint = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPath _scratchPath = new();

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
        _fontBig = new SKFont(_boldTypeface, 30f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontMetric = new SKFont(_boldTypeface, 24f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontTitle = new SKFont(_boldTypeface, 16f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontBody = new SKFont(_regularTypeface, 13f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontSmall = new SKFont(_boldTypeface, 11f) { Edging = SKFontEdging.Antialias, Subpixel = true };
        _fontTiny = new SKFont(_regularTypeface, 10f) { Edging = SKFontEdging.Antialias, Subpixel = true };
    }

    public bool RenderFrame(SKCanvas canvas, int w, int h, AppConfig config, DisplayMode effectiveMode, TimeSpan elapsed)
    {
        canvas.ResetMatrix();
        _fillPaint.BlendMode = SKBlendMode.Src;
        _fillPaint.Color = SKColors.Black;
        canvas.DrawRect(0, 0, w, h, _fillPaint);
        _fillPaint.BlendMode = SKBlendMode.SrcOver;

        var accent = ParseColor(config.Display.AccentColorHex, new SKColor(0x00, 0xD4, 0xFF));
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
    // MODE 1: GAMING & RESOURCES
    // =========================================================================
    private bool RenderGamingMode(
        SKCanvas canvas, int w, int h, AppConfig config, SKColor accent, bool cyberpunk, TimeSpan elapsed)
    {
        bool animated = DrawBackground(
            canvas, w, h,
            _gamingBgPlayer,
            config.Display.GamingBackgroundPath,
            config.Display.GamingBackgroundColorHex,
            config.Display.BackgroundOverlayOpacity,
            elapsed);

        var hw = _hardwareProvider();
        var fps = _fpsProvider();
        string timeText = DateTime.Now.ToString("HH:mm");

        if (cyberpunk)
        {
            DrawCyberpunkFrame(canvas, w, h, accent);
        }

        bool isPortrait = h > w;

        // Top Bar: Title / FPS + Clock
        float headerY = 24f;
        if (fps.IsGameActive && fps.CurrentFps > 0)
        {
            DrawFpsBadge(canvas, 12, 10, fps.CurrentFps, accent, cyberpunk);
        }
        else
        {
            _textPaint.Color = accent;
            canvas.DrawText(cyberpunk ? "// SYSTEM HUD" : "MONITOR", 14, headerY, SKTextAlign.Left, _fontSmall, _textPaint);
        }

        _textPaint.Color = SKColors.White;
        canvas.DrawText(timeText, w - 14, headerY + 2, SKTextAlign.Right, _fontTitle, _textPaint);

        // Divider
        _strokePaint.Color = cyberpunk ? accent.WithAlpha(120) : new SKColor(255, 255, 255, 32);
        _strokePaint.StrokeWidth = 1f;
        canvas.DrawLine(12, 36, w - 12, 36, _strokePaint);

        if (!isPortrait)
        {
            // Landscape 320x240 layout:
            // Row 1 (y: 44..148): CPU card (left) + GPU card (right)
            float cardW = (w - 34) / 2f;
            float cardH = 104f;
            DrawMetricCard(
                canvas, new SKRect(12, 44, 12 + cardW, 44 + cardH),
                "CPU", $"{hw.CpuTempC:0}°C", $"{hw.CpuLoadPercent:0}%",
                hw.CpuLoadPercent / 100f, GetThermalColor(hw.CpuTempC, accent), accent, cyberpunk);

            DrawMetricCard(
                canvas, new SKRect(22 + cardW, 44, 22 + cardW * 2, 44 + cardH),
                "GPU", $"{hw.GpuTempC:0}°C", $"{hw.GpuLoadPercent:0}%",
                hw.GpuLoadPercent / 100f, GetThermalColor(hw.GpuTempC, accent), accent, cyberpunk);

            // Row 2 (y: 156..228): RAM card + Live FPS panel
            float bottomTop = 156f;
            float bottomH = h - bottomTop - 12f;
            float ramW = w * 0.56f - 12f;
            DrawRamCard(canvas, new SKRect(12, bottomTop, 12 + ramW, bottomTop + bottomH), hw, config.Display.ShowRamInGb, accent, cyberpunk);
            DrawFpsFooterCard(canvas, new SKRect(20 + ramW, bottomTop, w - 12, bottomTop + bottomH), fps, accent, cyberpunk);
        }
        else
        {
            // Portrait 240x320 layout: stacked CPU, GPU, RAM, FPS cards
            float x1 = 12, x2 = w - 12;
            DrawMetricCard(canvas, new SKRect(x1, 44, x2, 120), "CPU", $"{hw.CpuTempC:0}°C", $"{hw.CpuLoadPercent:0}%", hw.CpuLoadPercent / 100f, GetThermalColor(hw.CpuTempC, accent), accent, cyberpunk);
            DrawMetricCard(canvas, new SKRect(x1, 128, x2, 204), "GPU", $"{hw.GpuTempC:0}°C", $"{hw.GpuLoadPercent:0}%", hw.GpuLoadPercent / 100f, GetThermalColor(hw.GpuTempC, accent), accent, cyberpunk);
            DrawRamCard(canvas, new SKRect(x1, 212, x2, 260), hw, config.Display.ShowRamInGb, accent, cyberpunk);
            DrawFpsFooterCard(canvas, new SKRect(x1, 268, x2, h - 12), fps, accent, cyberpunk);
        }

        return animated;
    }

    private void DrawMetricCard(
        SKCanvas canvas, SKRect rect, string label, string tempText, string loadText,
        float loadFraction, SKColor thermalColor, SKColor accent, bool cyberpunk)
    {
        DrawPanelBackground(canvas, rect, accent, cyberpunk);

        // Label
        _textPaint.Color = cyberpunk ? accent : new SKColor(0x94, 0xA3, 0xB8);
        canvas.DrawText(label, rect.Left + 10, rect.Top + 18, SKTextAlign.Left, _fontSmall, _textPaint);

        // Load % top-right
        _textPaint.Color = SKColors.White.WithAlpha(220);
        canvas.DrawText(loadText, rect.Right - 10, rect.Top + 18, SKTextAlign.Right, _fontSmall, _textPaint);

        if (cyberpunk && rect.Height >= 96)
        {
            // Stylized arc gauge + bold temp
            float cx = rect.MidX;
            float cy = rect.Top + 62;
            float radius = 28f;
            var arcRect = new SKRect(cx - radius, cy - radius, cx + radius, cy + radius);

            _strokePaint.Color = new SKColor(255, 255, 255, 28);
            _strokePaint.StrokeWidth = 5f;
            canvas.DrawArc(arcRect, 140, 260, false, _strokePaint);

            _strokePaint.Color = thermalColor;
            canvas.DrawArc(arcRect, 140, 260f * Math.Clamp(loadFraction, 0f, 1f), false, _strokePaint);

            _textPaint.Color = SKColors.White;
            canvas.DrawText(tempText, cx, cy + 7, SKTextAlign.Center, _fontTitle, _textPaint);
        }
        else
        {
            // Clean & Modern: large temperature + crisp horizontal progress bar
            _textPaint.Color = SKColors.White;
            canvas.DrawText(tempText, rect.Left + 10, rect.Top + 56, SKTextAlign.Left, _fontMetric, _textPaint);

            float barY = rect.Bottom - 18f;
            var trackRect = new SKRect(rect.Left + 10, barY, rect.Right - 10, barY + 6f);
            _fillPaint.Color = new SKColor(255, 255, 255, 30);
            canvas.DrawRoundRect(trackRect, 3, 3, _fillPaint);

            float fillW = Math.Max(4f, trackRect.Width * Math.Clamp(loadFraction, 0f, 1f));
            _fillPaint.Color = thermalColor;
            canvas.DrawRoundRect(new SKRect(trackRect.Left, trackRect.Top, trackRect.Left + fillW, trackRect.Bottom), 3, 3, _fillPaint);
        }
    }

    private void DrawRamCard(SKCanvas canvas, SKRect rect, HardwareSnapshot hw, bool showInGb, SKColor accent, bool cyberpunk)
    {
        DrawPanelBackground(canvas, rect, accent, cyberpunk);

        _textPaint.Color = cyberpunk ? accent : new SKColor(0x94, 0xA3, 0xB8);
        canvas.DrawText("RAM", rect.Left + 10, rect.Top + 18, SKTextAlign.Left, _fontSmall, _textPaint);

        string valueText = showInGb && hw.RamTotalGb > 0
            ? $"{hw.RamUsedGb:0.0} / {hw.RamTotalGb:0} GB"
            : $"{hw.RamLoadPercent:0}%";

        _textPaint.Color = SKColors.White;
        canvas.DrawText(valueText, rect.Left + 10, rect.Top + 42, SKTextAlign.Left, _fontTitle, _textPaint);

        float barY = rect.Bottom - 14f;
        var trackRect = new SKRect(rect.Left + 10, barY, rect.Right - 10, barY + 5f);
        _fillPaint.Color = new SKColor(255, 255, 255, 30);
        canvas.DrawRoundRect(trackRect, 2.5f, 2.5f, _fillPaint);

        float fillW = Math.Max(3f, trackRect.Width * Math.Clamp(hw.RamLoadPercent / 100f, 0f, 1f));
        _fillPaint.Color = accent;
        canvas.DrawRoundRect(new SKRect(trackRect.Left, trackRect.Top, trackRect.Left + fillW, trackRect.Bottom), 2.5f, 2.5f, _fillPaint);
    }

    private void DrawFpsFooterCard(SKCanvas canvas, SKRect rect, FpsSnapshot fps, SKColor accent, bool cyberpunk)
    {
        DrawPanelBackground(canvas, rect, fps.IsGameActive ? accent : new SKColor(0x47, 0x55, 0x69), cyberpunk);

        _textPaint.Color = fps.IsGameActive ? accent : new SKColor(0x94, 0xA3, 0xB8);
        canvas.DrawText("FPS", rect.Left + 10, rect.Top + 18, SKTextAlign.Left, _fontSmall, _textPaint);

        string fpsVal = fps.IsGameActive && fps.CurrentFps > 0 ? $"{fps.CurrentFps}" : "--";
        _textPaint.Color = fps.IsGameActive ? accent : new SKColor(0x64, 0x74, 0x8B);
        canvas.DrawText(fpsVal, rect.MidX, rect.Bottom - 14, SKTextAlign.Center, _fontBig, _textPaint);
    }

    private void DrawFpsBadge(SKCanvas canvas, float x, float y, int fps, SKColor accent, bool cyberpunk)
    {
        var pill = new SKRect(x, y, x + 84, y + 20);
        _fillPaint.Color = accent.WithAlpha(cyberpunk ? (byte)55 : (byte)38);
        canvas.DrawRoundRect(pill, cyberpunk ? 2 : 10, cyberpunk ? 2 : 10, _fillPaint);

        _strokePaint.Color = accent;
        _strokePaint.StrokeWidth = 1.2f;
        canvas.DrawRoundRect(pill, cyberpunk ? 2 : 10, cyberpunk ? 2 : 10, _strokePaint);

        _textPaint.Color = SKColors.White;
        canvas.DrawText($"{fps} FPS", pill.MidX, pill.Top + 14, SKTextAlign.Center, _fontSmall, _textPaint);
    }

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
        if (string.Equals(_cachedTrackKey, media.TrackKey, StringComparison.Ordinal)
            && _cachedArtW == w && _cachedArtH == h)
        {
            return;
        }

        _cachedTrackKey = media.TrackKey;
        _cachedArtW = w;
        _cachedArtH = h;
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

        _fillPaint.Color = ParseColor(fallbackHex, new SKColor(0x0D, 0x11, 0x17));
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

            _fillPaint.Color = new SKColor(12, 16, 28, 195);
            canvas.DrawPath(_scratchPath, _fillPaint);

            _strokePaint.Color = accent.WithAlpha(165);
            _strokePaint.StrokeWidth = 1.4f;
            canvas.DrawPath(_scratchPath, _strokePaint);
        }
        else
        {
            _fillPaint.Color = new SKColor(20, 26, 38, 185);
            canvas.DrawRoundRect(rect, 10, 10, _fillPaint);

            _strokePaint.Color = new SKColor(255, 255, 255, 26);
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

    private static SKColor GetThermalColor(float tempC, SKColor accent) => tempC switch
    {
        >= 82f => new SKColor(0xEF, 0x44, 0x44), // Red hot
        >= 70f => new SKColor(0xF5, 0x9E, 0x0B), // Amber warm
        >= 55f => new SKColor(0x10, 0xB9, 0x81), // Green optimal
        _ => accent
    };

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
        _fontBig.Dispose();
        _fontMetric.Dispose();
        _fontTitle.Dispose();
        _fontBody.Dispose();
        _fontSmall.Dispose();
        _fontTiny.Dispose();

        _fillPaint.Dispose();
        _strokePaint.Dispose();
        _textPaint.Dispose();
        _scratchPath.Dispose();
    }
}
