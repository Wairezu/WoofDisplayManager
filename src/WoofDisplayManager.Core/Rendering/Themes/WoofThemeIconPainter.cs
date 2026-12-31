using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// Canonical weather icon states mapped from Open-Meteo WMO codes and day/night flag.
/// Covers all 9 required weather conditions cleanly.
/// </summary>
public enum WeatherIconKind
{
    ClearDay = 0,
    PartlyCloudyDay = 1,
    Cloudy = 2,
    Rain = 3,
    Thunderstorm = 4,
    Snow = 5,
    Fog = 6,
    ClearNight = 7,
    CloudyNight = 8
}

/// <summary>
/// Custom HUD / UI iconography categories tailored per theme.
/// </summary>
public enum HudIconKind
{
    Gpu = 0,
    Cpu = 1,
    Fps = 2,
    Ram = 3,
    Clock = 4,
    Music = 5,
    Battery = 6
}

/// <summary>
/// Zero-allocation SkiaSharp icon painter providing genuinely distinct custom weather icon sets (all 9 states)
/// and custom HUD icons for the 5 redesigned themes (S.P.Q.R., Western, Comics, Pompompurin, 8-Bit).
/// Clean and Cyberpunk continue to use their untouched default icons.
/// </summary>
public sealed class WoofThemeIconPainter : IDisposable
{
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPath _path = new();

    public static WeatherIconKind ClassifyWeatherIcon(int wmoCode, bool isDay)
    {
        if (wmoCode >= 95)
            return WeatherIconKind.Thunderstorm;
        if (wmoCode is >= 71 and <= 77 or 85 or 86)
            return WeatherIconKind.Snow;
        if (wmoCode is >= 51 and <= 67 or >= 80 and <= 82)
            return WeatherIconKind.Rain;
        if (wmoCode is 45 or 48)
            return WeatherIconKind.Fog;
        if (wmoCode == 3)
            return isDay ? WeatherIconKind.Cloudy : WeatherIconKind.CloudyNight;
        if (wmoCode == 2)
            return isDay ? WeatherIconKind.PartlyCloudyDay : WeatherIconKind.CloudyNight;

        return isDay ? WeatherIconKind.ClearDay : WeatherIconKind.ClearNight;
    }

    public static bool HasCustomIconSet(LcdThemeStyle style) => style is
        LcdThemeStyle.AncientRome or
        LcdThemeStyle.Western or
        LcdThemeStyle.ComicBook or
        LcdThemeStyle.Pompompurin or
        LcdThemeStyle.Retro8Bit;

    /// <summary>
    /// Draws a theme-native weather icon centered at (cx, cy) scaled to fit within <paramref name="size"/> px.
    /// Returns true if subtle animation is active (when <paramref name="animate"/> is true).
    /// </summary>
    public bool DrawWeatherIcon(
        SKCanvas canvas,
        float cx,
        float cy,
        float size,
        WeatherIconKind kind,
        ThemeDesignTokens tokens,
        TimeSpan elapsed,
        bool animate)
    {
        float sec = animate ? (float)elapsed.TotalSeconds : 0f;
        float scale = size / 44f;

        canvas.Save();
        canvas.Translate(cx, cy);
        if (tokens.Style != LcdThemeStyle.Retro8Bit)
            canvas.Scale(scale, scale);

        bool animated = tokens.Style switch
        {
            LcdThemeStyle.AncientRome => DrawSpqrWeatherIcon(canvas, kind, tokens, sec),
            LcdThemeStyle.Western => DrawWesternWeatherIcon(canvas, kind, tokens, sec),
            LcdThemeStyle.ComicBook => DrawComicsWeatherIcon(canvas, kind, tokens, sec),
            LcdThemeStyle.Pompompurin => DrawPompompurinWeatherIcon(canvas, kind, tokens, sec),
            LcdThemeStyle.Retro8Bit => DrawPixel8BitWeatherIcon(canvas, size, kind, sec),
            _ => false
        };

        canvas.Restore();
        return animate && animated;
    }

    /// <summary>
    /// Draws a theme-native mini HUD icon (GPU, CPU, FPS, RAM, Clock, Music, Battery) centered at (cx, cy).
    /// </summary>
    public void DrawHudIcon(
        SKCanvas canvas,
        float cx,
        float cy,
        float size,
        HudIconKind kind,
        ThemeDesignTokens tokens)
    {
        canvas.Save();
        canvas.Translate(cx, cy);

        switch (tokens.Style)
        {
            case LcdThemeStyle.AncientRome:
                DrawSpqrHudIcon(canvas, size, kind, tokens);
                break;
            case LcdThemeStyle.Western:
                DrawWesternHudIcon(canvas, size, kind, tokens);
                break;
            case LcdThemeStyle.ComicBook:
                DrawComicsHudIcon(canvas, size, kind, tokens);
                break;
            case LcdThemeStyle.Pompompurin:
                DrawPompompurinHudIcon(canvas, size, kind, tokens);
                break;
            case LcdThemeStyle.Retro8Bit:
                DrawPixel8BitHudIcon(canvas, size, kind, tokens);
                break;
        }

        canvas.Restore();
    }

    /// <summary>
    /// Draws the iconic chubby golden-cream Pompompurin doggy mascot (floppy ears, brown beret with stem,
    /// dot eyes, cute ω mouth, rosy cheeks, and optional peeking paws) centered at (cx, cy).
    /// </summary>
    public void DrawPompompurinMascot(SKCanvas canvas, float cx, float cy, float size, bool peeking = false, float sec = 0f)
    {
        float scale = size / 44f;
        float bob = MathF.Sin(sec * 2.4f) * 0.9f;

        var furYellow = new SKColor(0xFF, 0xEC, 0x82);
        var furHighlight = new SKColor(0xFF, 0xF8, 0xC4);
        var beretBrown = new SKColor(0x6E, 0x3F, 0x22);
        var outlineBrown = new SKColor(0x52, 0x2F, 0x18);
        var blushPink = new SKColor(0xFF, 0x9C, 0xB8);

        canvas.Save();
        canvas.Translate(cx, cy + bob * scale);
        canvas.Scale(scale, scale);

        _fill.IsAntialias = true;
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeJoin = SKStrokeJoin.Round;

        // 1. Long chubby floppy ears drooping smoothly on left & right
        float earWiggle = MathF.Sin(sec * 2.4f) * 2.2f;
        DrawPompomEar(canvas, -14.5f, -2.5f, -24f + earWiggle, furYellow, outlineBrown, isLeft: true);
        DrawPompomEar(canvas, 14.5f, -2.5f, 24f - earWiggle, furYellow, outlineBrown, isLeft: false);

        // 2. Plump rounded head / upper body (slightly wider cheeks at bottom like the iconic plush!)
        _path.Reset();
        _path.MoveTo(0f, -13.5f);
        _path.CubicTo(12.5f, -13.5f, 16.5f, -3.5f, 15.8f, 5.5f);
        _path.CubicTo(15.2f, 12.2f, 8.8f, 14.2f, 0f, 14.2f);
        _path.CubicTo(-8.8f, 14.2f, -15.2f, 12.2f, -15.8f, 5.5f);
        _path.CubicTo(-16.5f, -3.5f, -12.5f, -13.5f, 0f, -13.5f);
        _path.Close();

        _fill.Color = furYellow;
        canvas.DrawPath(_path, _fill);

        // Soft cream highlight on forehead
        _fill.Color = furHighlight.WithAlpha(135);
        canvas.DrawOval(new SKRect(-6.5f, -9.5f, 6.5f, -4.5f), _fill);

        _stroke.Color = outlineBrown;
        _stroke.StrokeWidth = 2.0f;
        canvas.DrawPath(_path, _stroke);

        // 3. Signature brown beret perched on top of head + cute stem
        DrawMiniBrownBeret(canvas, 0f, -13.5f, 1.0f, beretBrown, outlineBrown);

        // 4. Dot eyes (widely spaced, classic kawaii look)
        _fill.Color = outlineBrown;
        canvas.DrawCircle(-5.6f, -0.8f, 1.65f, _fill);
        canvas.DrawCircle(5.6f, -0.8f, 1.65f, _fill);

        // Soft rosy blush cheeks
        _fill.Color = blushPink.WithAlpha(165);
        canvas.DrawOval(new SKRect(-11.4f, 1.2f, -7.2f, 4.2f), _fill);
        canvas.DrawOval(new SKRect(7.2f, 1.2f, 11.4f, 4.2f), _fill);

        // 5. Tiny oval brown nose + signature puppy "ω" mouth
        _fill.Color = outlineBrown;
        canvas.DrawOval(new SKRect(-1.4f, 0.2f, 1.4f, 2.0f), _fill);

        _stroke.Color = outlineBrown;
        _stroke.StrokeWidth = 1.45f;
        _path.Reset();
        _path.MoveTo(-3.6f, 3.2f);
        _path.QuadTo(-1.8f, 5.5f, 0f, 3.0f);
        _path.QuadTo(1.8f, 5.5f, 3.6f, 3.2f);
        canvas.DrawPath(_path, _stroke);

        // 6. Optional adorable chubby paws resting on the card rim when peeking
        if (peeking)
        {
            _fill.Color = furYellow;
            _stroke.Color = outlineBrown;
            _stroke.StrokeWidth = 1.7f;
            var leftPaw = new SKRect(-13.5f, 9.5f, -6.0f, 15.2f);
            var rightPaw = new SKRect(6.0f, 9.5f, 13.5f, 15.2f);
            canvas.DrawOval(leftPaw, _fill);
            canvas.DrawOval(leftPaw, _stroke);
            canvas.DrawOval(rightPaw, _fill);
            canvas.DrawOval(rightPaw, _stroke);
        }

        canvas.Restore();
    }

    private void DrawPompomEar(SKCanvas canvas, float anchorX, float anchorY, float angleDeg, SKColor fill, SKColor outline, bool isLeft)
    {
        canvas.Save();
        canvas.Translate(anchorX, anchorY);
        canvas.RotateDegrees(angleDeg);
        float dir = isLeft ? -1f : 1f;
        var earRect = new SKRect(dir < 0 ? -9.5f : -1.5f, -3.2f, dir < 0 ? 1.5f : 9.5f, 7.8f);
        _fill.Color = fill;
        canvas.DrawOval(earRect, _fill);
        _stroke.Color = outline;
        _stroke.StrokeWidth = 1.9f;
        canvas.DrawOval(earRect, _stroke);
        canvas.Restore();
    }

    public void DrawMiniBrownBeret(SKCanvas canvas, float cx, float cy, float scale, SKColor? beretCol = null, SKColor? outlineCol = null)
    {
        var beret = beretCol ?? new SKColor(0x6E, 0x3F, 0x22);
        var outline = outlineCol ?? new SKColor(0x4A, 0x28, 0x13);

        canvas.Save();
        canvas.Translate(cx, cy);
        canvas.Scale(scale, scale);

        // Little beret stem on top
        _stroke.Color = outline;
        _stroke.StrokeWidth = 2.2f;
        canvas.DrawLine(0f, -4.5f, 0.5f, -8.0f, _stroke);

        // Plump oval brown beret body
        var beretRect = new SKRect(-8.8f, -5.2f, 8.8f, 2.2f);
        _fill.Color = beret;
        canvas.DrawOval(beretRect, _fill);

        // Subtle warm cocoa shine on beret
        _fill.Color = new SKColor(0x98, 0x5E, 0x38, 120);
        canvas.DrawOval(new SKRect(-4.5f, -3.8f, 2.5f, -1.6f), _fill);

        _stroke.Color = outline;
        _stroke.StrokeWidth = 1.7f;
        canvas.DrawOval(beretRect, _stroke);

        canvas.Restore();
    }

    // =========================================================================
    // 1. S.P.Q.R. — CARVED ROMAN BAS-RELIEF & GOLD MEDALLION WEATHER ICONS
    // =========================================================================
    private bool DrawSpqrWeatherIcon(SKCanvas canvas, WeatherIconKind kind, ThemeDesignTokens tokens, float sec)
    {
        var gold = new SKColor(0xF0, 0xC8, 0x56);
        var bronze = new SKColor(0xA6, 0x7B, 0x2B);
        var marble = new SKColor(0xF5, 0xEB, 0xD6);
        var marbleShade = new SKColor(0xB9, 0xA8, 0x8E);
        var crimson = new SKColor(0xC8, 0x32, 0x3C);

        // Engraved Roman coin medallion ring behind every weather symbol
        _fill.Color = new SKColor(0x2F, 0x1D, 0x18, 220);
        canvas.DrawCircle(0, 0, 20.5f, _fill);
        _stroke.Color = bronze;
        _stroke.StrokeWidth = 2.2f;
        canvas.DrawCircle(0, 0, 20.2f, _stroke);
        _stroke.Color = gold.WithAlpha(210);
        _stroke.StrokeWidth = 1.0f;
        canvas.DrawCircle(0, 0, 17.8f, _stroke);

        // Subtle laurel bead dots around the coin rim
        _fill.Color = gold.WithAlpha(155);
        for (int i = 0; i < 12; i++)
        {
            float a = i * 30f * MathF.PI / 180f;
            canvas.DrawCircle(MathF.Cos(a) * 19.0f, MathF.Sin(a) * 19.0f, 0.85f, _fill);
        }

        float shimmer = MathF.Sin(sec * 2.4f);

        switch (kind)
        {
            case WeatherIconKind.ClearDay:
                // Sol Invictus radiate sun coin (alternating straight spears & wavy rays)
                for (int i = 0; i < 12; i++)
                {
                    float a = (i * 30f + sec * 8f) * MathF.PI / 180f;
                    float rOut = (i % 2 == 0) ? 15.8f : 13.4f;
                    _stroke.Color = (i % 2 == 0) ? gold : marble;
                    _stroke.StrokeWidth = (i % 2 == 0) ? 1.8f : 1.2f;
                    canvas.DrawLine(MathF.Cos(a) * 8.2f, MathF.Sin(a) * 8.2f, MathF.Cos(a) * rOut, MathF.Sin(a) * rOut, _stroke);
                }
                _fill.Color = gold;
                canvas.DrawCircle(0, 0, 7.6f, _fill);
                _stroke.Color = new SKColor(0x5A, 0x3A, 0x12);
                _stroke.StrokeWidth = 1.1f;
                canvas.DrawCircle(0, 0, 5.2f, _stroke);
                return true;

            case WeatherIconKind.PartlyCloudyDay:
                // Radiate Roman sun peeking above carved travertine scroll cloud
                for (int i = 0; i < 7; i++)
                {
                    float a = (-155f + i * 28f) * MathF.PI / 180f;
                    _stroke.Color = gold;
                    _stroke.StrokeWidth = 1.5f;
                    canvas.DrawLine(-5f + MathF.Cos(a) * 6f, -6f + MathF.Sin(a) * 6f, -5f + MathF.Cos(a) * 11.5f, -6f + MathF.Sin(a) * 11.5f, _stroke);
                }
                _fill.Color = gold;
                canvas.DrawCircle(-5f, -6f, 5.5f, _fill);
                DrawCarvedRomanCloud(canvas, 2f, 4f, 0.92f, marble, marbleShade, bronze);
                return false;

            case WeatherIconKind.Cloudy:
                DrawCarvedRomanCloud(canvas, -3f, -3f, 0.78f, marbleShade, bronze, new SKColor(0x52, 0x3B, 0x26));
                DrawCarvedRomanCloud(canvas, 2f, 4f, 1.0f, marble, marbleShade, bronze);
                return false;

            case WeatherIconKind.Rain:
                DrawCarvedRomanCloud(canvas, 0f, -4.5f, 0.92f, marble, marbleShade, bronze);
                // Chisel-cut gilded/sky rainfall streaks with gentle drop phase
                float dropOffset = (sec * 14f) % 5f;
                _stroke.Color = new SKColor(0x8E, 0xD2, 0xE8);
                _stroke.StrokeWidth = 1.6f;
                for (int i = -1; i <= 1; i++)
                {
                    float rx = i * 6.5f;
                    float ry = 5.5f + ((dropOffset + (i + 1) * 1.7f) % 5f);
                    canvas.DrawLine(rx, ry, rx - 2.2f, ry + 5.5f, _stroke);
                }
                return true;

            case WeatherIconKind.Thunderstorm:
                DrawCarvedRomanCloud(canvas, 0f, -5.5f, 0.9f, marbleShade, new SKColor(0x78, 0x67, 0x58), bronze);
                // Jupiter's Fulmen (imperial jagged gold thunderbolt with crimson accent)
                _path.Reset();
                _path.MoveTo(1f, 2f);
                _path.LineTo(-4.5f, 9f);
                _path.LineTo(0.5f, 9f);
                _path.LineTo(-2.5f, 16.5f);
                _path.LineTo(5.8f, 7.5f);
                _path.LineTo(0.8f, 7.5f);
                _path.Close();
                _fill.Color = shimmer > 0.35f ? SKColors.White : gold;
                canvas.DrawPath(_path, _fill);
                _stroke.Color = crimson;
                _stroke.StrokeWidth = 0.9f;
                canvas.DrawPath(_path, _stroke);
                return true;

            case WeatherIconKind.Snow:
                DrawCarvedRomanCloud(canvas, 0f, -5f, 0.9f, marble, marbleShade, bronze);
                // Carved 6-point Roman rosette snowflakes
                float drift = MathF.Sin(sec * 2f) * 1.4f;
                DrawSixPointStar(canvas, -6.5f + drift, 9.5f, 3.2f, marble);
                DrawSixPointStar(canvas, 1.5f - drift, 12.5f, 3.4f, gold);
                DrawSixPointStar(canvas, 8.2f + drift * 0.7f, 9.2f, 2.8f, marble);
                return true;

            case WeatherIconKind.Fog:
                // Classical Greek-key / Roman marble mist ribbons
                float fogShift = MathF.Sin(sec * 1.5f) * 2f;
                for (int r = 0; r < 3; r++)
                {
                    float y = -6.5f + r * 6.5f;
                    float dx = (r % 2 == 0) ? fogShift : -fogShift;
                    _stroke.Color = r == 1 ? gold : marble;
                    _stroke.StrokeWidth = 2.2f;
                    canvas.DrawLine(-11f + dx, y, 11f + dx, y, _stroke);
                    // Carved scroll end-curls
                    canvas.DrawCircle(-11f + dx, y - 1.5f, 1.6f, _stroke);
                    canvas.DrawCircle(11f + dx, y + 1.5f, 1.6f, _stroke);
                }
                return true;

            case WeatherIconKind.ClearNight:
                // Engraved Crescent Luna + classical 4-point Roman stars
                DrawCrescentShape(canvas, -2f, 0f, 10.5f, marble, new SKColor(0x2F, 0x1D, 0x18));
                DrawSparkleStar(canvas, 8.5f, -6.5f, 3.5f + shimmer * 0.4f, gold);
                DrawSparkleStar(canvas, 6.5f, 6.5f, 2.4f, gold.WithAlpha(200));
                return true;

            case WeatherIconKind.CloudyNight:
                DrawCrescentShape(canvas, -5.5f, -6f, 7.2f, gold, new SKColor(0x2F, 0x1D, 0x18));
                DrawSparkleStar(canvas, 9.5f, -9f, 2.6f, marble);
                DrawCarvedRomanCloud(canvas, 1.5f, 4.5f, 0.92f, marbleShade, new SKColor(0x7C, 0x6A, 0x57), bronze);
                return false;
        }

        return false;
    }

    private void DrawCarvedRomanCloud(SKCanvas canvas, float ox, float oy, float s, SKColor light, SKColor shade, SKColor rim)
    {
        // Sculpted flat-pedestal classical cloud with scroll volutes at ends
        _path.Reset();
        _path.MoveTo(ox - 12f * s, oy + 5f * s);
        _path.CubicTo(ox - 15f * s, oy + 5f * s, ox - 15f * s, oy - 3f * s, ox - 8f * s, oy - 3f * s);
        _path.CubicTo(ox - 7f * s, oy - 10f * s, ox + 5f * s, oy - 10f * s, ox + 7f * s, oy - 3f * s);
        _path.CubicTo(ox + 14f * s, oy - 3f * s, ox + 14f * s, oy + 5f * s, ox + 10f * s, oy + 5f * s);
        _path.Close();

        _fill.Color = light;
        canvas.DrawPath(_path, _fill);

        // Chiseled bottom relief band
        _stroke.Color = shade;
        _stroke.StrokeWidth = 1.6f;
        canvas.DrawLine(ox - 10f * s, oy + 2.8f * s, ox + 9f * s, oy + 2.8f * s, _stroke);

        _stroke.Color = rim;
        _stroke.StrokeWidth = 1.4f;
        canvas.DrawPath(_path, _stroke);
    }

    // =========================================================================
    // 2. WESTERN — VINTAGE FRONTIER WOODCUT STAMP WEATHER ICONS ON PARCHMENT
    // =========================================================================
    private bool DrawWesternWeatherIcon(SKCanvas canvas, WeatherIconKind kind, ThemeDesignTokens tokens, float sec)
    {
        var parchment = new SKColor(0xF2, 0xDD, 0xB4);
        var sepiaInk = new SKColor(0x36, 0x1E, 0x0E);
        var amber = new SKColor(0xE8, 0x8F, 0x26);
        var rust = new SKColor(0xB8, 0x45, 0x1E);

        // Vintage notched parchment stamp tile behind icon
        var tile = new SKRect(-20f, -20f, 20f, 20f);
        _fill.Color = parchment;
        canvas.DrawRoundRect(tile, 3.5f, 3.5f, _fill);
        _stroke.Color = sepiaInk;
        _stroke.StrokeWidth = 1.8f;
        canvas.DrawRoundRect(tile, 3.5f, 3.5f, _stroke);
        _stroke.Color = rust.WithAlpha(135);
        _stroke.StrokeWidth = 0.8f;
        canvas.DrawRect(-17.5f, -17.5f, 35f, 35f, _stroke);

        switch (kind)
        {
            case WeatherIconKind.ClearDay:
                // Blazing frontier woodcut sun with sharp alternating triangular spikes
                float pulse = MathF.Sin(sec * 2.2f) * 0.8f;
                for (int i = 0; i < 12; i++)
                {
                    float a = i * 30f * MathF.PI / 180f;
                    float len = (i % 2 == 0) ? (15.5f + pulse) : 11.5f;
                    float aL = a - 0.14f;
                    float aR = a + 0.14f;
                    _path.Reset();
                    _path.MoveTo(MathF.Cos(aL) * 7.5f, MathF.Sin(aL) * 7.5f);
                    _path.LineTo(MathF.Cos(a) * len, MathF.Sin(a) * len);
                    _path.LineTo(MathF.Cos(aR) * 7.5f, MathF.Sin(aR) * 7.5f);
                    _path.Close();
                    _fill.Color = (i % 2 == 0) ? rust : amber;
                    canvas.DrawPath(_path, _fill);
                }
                _fill.Color = amber;
                canvas.DrawCircle(0, 0, 7.6f, _fill);
                _stroke.Color = sepiaInk;
                _stroke.StrokeWidth = 1.6f;
                canvas.DrawCircle(0, 0, 7.6f, _stroke);
                canvas.DrawCircle(0, 0, 4.2f, _stroke);
                return true;

            case WeatherIconKind.PartlyCloudyDay:
                _fill.Color = amber;
                canvas.DrawCircle(-6.5f, -6.5f, 5.5f, _fill);
                _stroke.Color = sepiaInk;
                _stroke.StrokeWidth = 1.4f;
                canvas.DrawCircle(-6.5f, -6.5f, 5.5f, _stroke);
                for (int i = 0; i < 5; i++)
                {
                    float a = (-170f + i * 38f) * MathF.PI / 180f;
                    canvas.DrawLine(-6.5f + MathF.Cos(a) * 6.5f, -6.5f + MathF.Sin(a) * 6.5f, -6.5f + MathF.Cos(a) * 10.2f, -6.5f + MathF.Sin(a) * 10.2f, _stroke);
                }
                DrawWoodcutMesaCloud(canvas, 2f, 4.5f, 0.92f, parchment, sepiaInk);
                return false;

            case WeatherIconKind.Cloudy:
                DrawWoodcutMesaCloud(canvas, -3f, -3.5f, 0.78f, new SKColor(0xDC, 0xC2, 0x92), sepiaInk);
                DrawWoodcutMesaCloud(canvas, 2f, 4.5f, 0.98f, parchment, sepiaInk);
                return false;

            case WeatherIconKind.Rain:
                DrawWoodcutMesaCloud(canvas, 0f, -4.5f, 0.92f, new SKColor(0xD9, 0xBE, 0x90), sepiaInk);
                // Diagonal vintage squall ink hatching with animated drift
                float rainPhase = (sec * 15f) % 5f;
                _stroke.Color = sepiaInk;
                _stroke.StrokeWidth = 1.6f;
                for (int i = -2; i <= 2; i++)
                {
                    float rx = i * 4.8f;
                    float ry = 5f + ((rainPhase + (i + 2) * 1.3f) % 5f);
                    canvas.DrawLine(rx, ry, rx - 3f, ry + 5.5f, _stroke);
                }
                return true;

            case WeatherIconKind.Thunderstorm:
                DrawWoodcutMesaCloud(canvas, 0f, -5.5f, 0.92f, new SKColor(0xB8, 0x98, 0x6C), sepiaInk);
                _path.Reset();
                _path.MoveTo(1.5f, 2f);
                _path.LineTo(-4.5f, 9f);
                _path.LineTo(0f, 9f);
                _path.LineTo(-3f, 16f);
                _path.LineTo(5.5f, 7f);
                _path.LineTo(1f, 7f);
                _path.Close();
                _fill.Color = MathF.Sin(sec * 6f) > 0.2f ? amber : rust;
                canvas.DrawPath(_path, _fill);
                _stroke.Color = sepiaInk;
                _stroke.StrokeWidth = 1.4f;
                canvas.DrawPath(_path, _stroke);
                return true;

            case WeatherIconKind.Snow:
                DrawWoodcutMesaCloud(canvas, 0f, -5f, 0.92f, parchment, sepiaInk);
                // Vintage frontier spur-stars falling
                float sDrift = MathF.Sin(sec * 2f) * 1.5f;
                DrawSixPointStar(canvas, -6.5f + sDrift, 10f, 3.2f, sepiaInk);
                DrawSixPointStar(canvas, 1.5f - sDrift, 13f, 3.2f, rust);
                DrawSixPointStar(canvas, 8.5f + sDrift * 0.6f, 9.5f, 2.8f, sepiaInk);
                return true;

            case WeatherIconKind.Fog:
                // Swirling canyon dust & desert mist bands
                float dustX = MathF.Sin(sec * 1.6f) * 2.2f;
                _stroke.Color = sepiaInk;
                _stroke.StrokeWidth = 1.9f;
                for (int r = 0; r < 3; r++)
                {
                    float y = -6.5f + r * 6.5f;
                    float dx = r % 2 == 0 ? dustX : -dustX;
                    canvas.DrawLine(-11f + dx, y, 9f + dx, y, _stroke);
                    canvas.DrawArc(new SKRect(6f + dx, y - 4f, 12f + dx, y + 1f), -90f, 220f, false, _stroke);
                }
                return true;

            case WeatherIconKind.ClearNight:
                // Cowboy night crescent moon + 5-pointed Sheriff Star
                DrawCrescentShape(canvas, -4f, 0f, 9.8f, sepiaInk, parchment);
                DrawFivePointStar(canvas, 7.5f, -5.5f, 5.2f, amber, sepiaInk);
                return false;

            case WeatherIconKind.CloudyNight:
                DrawCrescentShape(canvas, -7f, -6.5f, 6.4f, sepiaInk, parchment);
                DrawFivePointStar(canvas, 9.5f, -9f, 3.4f, amber, sepiaInk);
                DrawWoodcutMesaCloud(canvas, 1.5f, 5f, 0.9f, new SKColor(0xDB, 0xC2, 0x94), sepiaInk);
                return false;
        }

        return false;
    }

    private void DrawWoodcutMesaCloud(SKCanvas canvas, float ox, float oy, float s, SKColor fillCol, SKColor inkCol)
    {
        // Flat-bottomed prairie cloud with vintage diagonal cross-hatching lines
        _path.Reset();
        _path.MoveTo(ox - 12.5f * s, oy + 5.5f * s);
        _path.LineTo(ox + 12.5f * s, oy + 5.5f * s);
        _path.CubicTo(ox + 14.5f * s, oy + 1f * s, ox + 11f * s, oy - 3.5f * s, ox + 6f * s, oy - 3f * s);
        _path.CubicTo(ox + 5f * s, oy - 9.5f * s, ox - 5.5f * s, oy - 9.5f * s, ox - 6.5f * s, oy - 3f * s);
        _path.CubicTo(ox - 12f * s, oy - 3.5f * s, ox - 14.5f * s, oy + 1f * s, ox - 12.5f * s, oy + 5.5f * s);
        _path.Close();

        _fill.Color = fillCol;
        canvas.DrawPath(_path, _fill);

        // Woodcut ink cross-hatching at bottom edge
        _stroke.Color = inkCol.WithAlpha(155);
        _stroke.StrokeWidth = 0.9f;
        for (float hx = -9f; hx <= 9f; hx += 3.5f)
            canvas.DrawLine(ox + hx * s, oy + 5f * s, ox + (hx + 2f) * s, oy + 1.5f * s, _stroke);

        _stroke.Color = inkCol;
        _stroke.StrokeWidth = 1.8f;
        canvas.DrawPath(_path, _stroke);
    }

    // =========================================================================
    // 3. COMICS — BOLD BLACK-INKED POP ART WEATHER ICONS WITH HARD SHADOWS
    // =========================================================================
    private bool DrawComicsWeatherIcon(SKCanvas canvas, WeatherIconKind kind, ThemeDesignTokens tokens, float sec)
    {
        var ink = new SKColor(0x06, 0x08, 0x10);
        var popYellow = new SKColor(0xFF, 0xE4, 0x2E);
        var popRed = new SKColor(0xFF, 0x33, 0x58);
        var popCyan = new SKColor(0x00, 0xE5, 0xFF);
        var cloudWhite = new SKColor(0xFF, 0xFF, 0xFF);
        var cloudShade = new SKColor(0x88, 0xD8, 0xFF);

        float popScale = 1f + MathF.Sin(sec * 3.8f) * 0.05f;

        switch (kind)
        {
            case WeatherIconKind.ClearDay:
                // Jagged POP sunburst with hard black offset shadow & thick ink outline
                canvas.Save();
                canvas.Scale(popScale, popScale);
                DrawComicBurstPolygon(canvas, 2.2f, 2.2f, 19.5f, 11.5f, 10, ink, ink, 0f);
                DrawComicBurstPolygon(canvas, 0f, 0f, 19.2f, 11.2f, 10, popYellow, ink, 2.4f);
                // Red comic pop ring + white comic shine arc
                _fill.Color = popRed;
                canvas.DrawCircle(0, 0, 8.2f, _fill);
                _fill.Color = popYellow;
                canvas.DrawCircle(0, 0, 6.0f, _fill);
                _stroke.Color = SKColors.White;
                _stroke.StrokeWidth = 2.0f;
                canvas.DrawArc(new SKRect(-4.5f, -4.5f, 4.5f, 4.5f), 205f, 70f, false, _stroke);
                canvas.Restore();
                return true;

            case WeatherIconKind.PartlyCloudyDay:
                DrawComicBurstPolygon(canvas, -7f, -7f, 11.5f, 6.8f, 8, popYellow, ink, 2.0f);
                DrawComicCloud(canvas, 2f, 4.5f, 0.96f, cloudWhite, cloudShade, ink);
                return false;

            case WeatherIconKind.Cloudy:
                DrawComicCloud(canvas, -4f, -4.5f, 0.78f, cloudShade, new SKColor(0x52, 0x9C, 0xE6), ink);
                DrawComicCloud(canvas, 2f, 4.5f, 1.02f, cloudWhite, cloudShade, ink);
                return false;

            case WeatherIconKind.Rain:
                DrawComicCloud(canvas, 0f, -5.5f, 0.96f, cloudShade, new SKColor(0x46, 0x86, 0xC8), ink);
                // Chunky black-outlined comic teardrops with animated vertical fall
                float rPhase = (sec * 18f) % 6f;
                for (int i = -1; i <= 1; i++)
                {
                    float dx = i * 8.5f;
                    float dy = 7.5f + ((rPhase + (i + 1) * 2.0f) % 6f);
                    DrawComicTeardrop(canvas, dx, dy, popCyan, ink);
                }
                return true;

            case WeatherIconKind.Thunderstorm:
                DrawComicCloud(canvas, 0f, -6.5f, 0.96f, new SKColor(0x42, 0x56, 0x8A), new SKColor(0x28, 0x36, 0x62), ink);
                // Oversized jagged comic ZAP lightning bolt with hard shadow + spark ticks
                float flash = MathF.Sin(sec * 7f);
                _path.Reset();
                _path.MoveTo(2f, 1f);
                _path.LineTo(-6.5f, 10.5f);
                _path.LineTo(-0.5f, 10.5f);
                _path.LineTo(-4.5f, 20f);
                _path.LineTo(8.5f, 7.5f);
                _path.LineTo(2f, 7.5f);
                _path.Close();

                canvas.Save();
                canvas.Translate(2f, 2f);
                _fill.Color = ink;
                canvas.DrawPath(_path, _fill);
                canvas.Restore();

                _fill.Color = flash > 0.35f ? SKColors.White : popYellow;
                canvas.DrawPath(_path, _fill);
                _stroke.Color = ink;
                _stroke.StrokeWidth = 2.2f;
                canvas.DrawPath(_path, _stroke);

                // Pop action sparks
                _stroke.Color = popRed;
                _stroke.StrokeWidth = 2.0f;
                canvas.DrawLine(-11f, 12f, -15f, 14f, _stroke);
                canvas.DrawLine(11f, 11f, 15f, 13f, _stroke);
                return true;

            case WeatherIconKind.Snow:
                DrawComicCloud(canvas, 0f, -6f, 0.96f, cloudWhite, cloudShade, ink);
                float sn = MathF.Sin(sec * 2.5f) * 1.8f;
                DrawComicSnowCrystal(canvas, -8f + sn, 11f, popCyan, ink);
                DrawComicSnowCrystal(canvas, 1f - sn, 14.5f, SKColors.White, ink);
                DrawComicSnowCrystal(canvas, 9.5f + sn * 0.7f, 10.5f, popYellow, ink);
                return true;

            case WeatherIconKind.Fog:
                // Thick black-inked comic mist ribbons with speed lines
                float fShift = MathF.Sin(sec * 2f) * 2.2f;
                for (int i = 0; i < 3; i++)
                {
                    float y = -8f + i * 8f;
                    float dx = (i % 2 == 0) ? fShift : -fShift;
                    var bar = new SKRect(-15f + dx, y - 2.6f, 15f + dx, y + 2.6f);
                    _fill.Color = ink;
                    canvas.DrawRoundRect(new SKRect(bar.Left + 2f, bar.Top + 2f, bar.Right + 2f, bar.Bottom + 2f), 3f, 3f, _fill);
                    _fill.Color = i == 1 ? popCyan : cloudWhite;
                    canvas.DrawRoundRect(bar, 3f, 3f, _fill);
                    _stroke.Color = ink;
                    _stroke.StrokeWidth = 2.0f;
                    canvas.DrawRoundRect(bar, 3f, 3f, _stroke);
                }
                return true;

            case WeatherIconKind.ClearNight:
                // Bold comic yellow moon with thick black outline + cyan/red comic stars
                DrawComicMoon(canvas, -2.5f, 0.5f, 12.5f, popYellow, ink);
                DrawComicBurstPolygon(canvas, 10f, -9f, 5.2f, 2.2f, 4, popCyan, ink, 1.5f);
                DrawComicBurstPolygon(canvas, 9f, 8f, 3.8f, 1.6f, 4, popRed, ink, 1.3f);
                return false;

            case WeatherIconKind.CloudyNight:
                DrawComicMoon(canvas, -6.5f, -7f, 8.2f, popYellow, ink);
                DrawComicBurstPolygon(canvas, 11f, -11f, 3.6f, 1.5f, 4, popCyan, ink, 1.2f);
                DrawComicCloud(canvas, 2f, 5.5f, 0.94f, new SKColor(0x6C, 0x8E, 0xD6), new SKColor(0x3B, 0x56, 0x99), ink);
                return false;
        }

        return false;
    }

    private void DrawComicBurstPolygon(
        SKCanvas canvas, float cx, float cy, float outerR, float innerR, int points, SKColor fill, SKColor stroke, float strokeW)
    {
        _path.Reset();
        int total = points * 2;
        for (int i = 0; i < total; i++)
        {
            float r = i % 2 == 0 ? outerR : innerR;
            float a = (i * 360f / total - 90f) * MathF.PI / 180f;
            float px = cx + MathF.Cos(a) * r;
            float py = cy + MathF.Sin(a) * r;
            if (i == 0) _path.MoveTo(px, py);
            else _path.LineTo(px, py);
        }
        _path.Close();
        _fill.Color = fill;
        canvas.DrawPath(_path, _fill);
        if (strokeW > 0f)
        {
            _stroke.Color = stroke;
            _stroke.StrokeWidth = strokeW;
            canvas.DrawPath(_path, _stroke);
        }
    }

    private void DrawComicCloud(SKCanvas canvas, float ox, float oy, float s, SKColor mainCol, SKColor shadeCol, SKColor ink)
    {
        // Hard offset shadow first
        _fill.Color = ink;
        DrawCloudPuffs(canvas, ox + 2.3f, oy + 2.3f, s, _fill);

        // Thick ink outer silhouette (slightly larger)
        DrawCloudPuffs(canvas, ox, oy, s * 1.11f, _fill);

        // Main cel fill + lower cel shade band
        _fill.Color = mainCol;
        DrawCloudPuffs(canvas, ox, oy, s, _fill);

        _fill.Color = shadeCol;
        canvas.DrawRoundRect(new SKRect(ox - 12.5f * s, oy + 2.2f * s, ox + 12.5f * s, oy + 6.5f * s), 3.2f * s, 3.2f * s, _fill);
    }

    private void DrawCloudPuffs(SKCanvas canvas, float ox, float oy, float s, SKPaint paint)
    {
        canvas.DrawCircle(ox - 8f * s, oy + 1.5f * s, 6.2f * s, paint);
        canvas.DrawCircle(ox - 1f * s, oy - 3.5f * s, 8.2f * s, paint);
        canvas.DrawCircle(ox + 8.5f * s, oy + 1f * s, 6.4f * s, paint);
        canvas.DrawRoundRect(new SKRect(ox - 13.5f * s, oy + 0.5f * s, ox + 13.5f * s, oy + 7.2f * s), 3.6f * s, 3.6f * s, paint);
    }

    private void DrawComicTeardrop(SKCanvas canvas, float cx, float cy, SKColor fill, SKColor ink)
    {
        _path.Reset();
        _path.MoveTo(cx + 1.5f, cy - 4.5f);
        _path.LineTo(cx - 2.8f, cy + 1.5f);
        _path.ArcTo(new SKRect(cx - 3.2f, cy - 0.5f, cx + 2.2f, cy + 4.5f), 170f, -160f, false);
        _path.Close();

        _fill.Color = fill;
        canvas.DrawPath(_path, _fill);
        _stroke.Color = ink;
        _stroke.StrokeWidth = 1.8f;
        canvas.DrawPath(_path, _stroke);
        _fill.Color = SKColors.White;
        canvas.DrawCircle(cx - 0.8f, cy + 1.2f, 0.9f, _fill);
    }

    private void DrawComicSnowCrystal(SKCanvas canvas, float cx, float cy, SKColor fill, SKColor ink)
    {
        _fill.Color = ink;
        canvas.DrawCircle(cx, cy, 4.4f, _fill);
        _fill.Color = fill;
        canvas.DrawCircle(cx, cy, 2.8f, _fill);
    }

    private void DrawComicMoon(SKCanvas canvas, float cx, float cy, float r, SKColor fill, SKColor ink)
    {
        // Construct clean geometric crescent path (no background-color punchout needed!)
        _path.Reset();
        _path.ArcTo(new SKRect(cx - r, cy - r, cx + r, cy + r), -55f, 250f, false);
        _path.QuadTo(cx - r * 0.25f, cy, cx + MathF.Cos(-55f * MathF.PI / 180f) * r, cy + MathF.Sin(-55f * MathF.PI / 180f) * r);
        _path.Close();

        canvas.Save();
        canvas.Translate(2f, 2f);
        _fill.Color = ink;
        canvas.DrawPath(_path, _fill);
        canvas.Restore();

        _fill.Color = fill;
        canvas.DrawPath(_path, _fill);
        _stroke.Color = ink;
        _stroke.StrokeWidth = 2.2f;
        canvas.DrawPath(_path, _stroke);
    }

    // =========================================================================
    // 4. POMPOMPURIN — COZY ORIGINAL KAWAII PASTEL WEATHER ICONS (ZERO COPYRIGHT)
    // =========================================================================
    private bool DrawPompompurinWeatherIcon(SKCanvas canvas, WeatherIconKind kind, ThemeDesignTokens tokens, float sec)
    {
        var cocoaOutline = new SKColor(0x5A, 0x38, 0x25);
        var buttercream = new SKColor(0xFF, 0xEA, 0x82);
        var warmCream = new SKColor(0xFF, 0xFA, 0xEB);
        var blushPink = new SKColor(0xFF, 0x9E, 0xB8);
        var pastelSky = new SKColor(0x9C, 0xE2, 0xFF);
        var caramel = new SKColor(0xE8, 0x9F, 0x62);

        float bob = MathF.Sin(sec * 2.6f) * 1.4f;

        switch (kind)
        {
            case WeatherIconKind.ClearDay:
                canvas.Save();
                canvas.Translate(0, bob);
                // Plump marshmallow sun rays
                for (int i = 0; i < 8; i++)
                {
                    float a = (i * 45f + sec * 10f) * MathF.PI / 180f;
                    float rx = MathF.Cos(a) * 15.8f;
                    float ry = MathF.Sin(a) * 15.8f;
                    _fill.Color = caramel;
                    canvas.DrawCircle(rx, ry, 3.3f, _fill);
                    _fill.Color = buttercream;
                    canvas.DrawCircle(rx, ry, 2.3f, _fill);
                }
                _fill.Color = buttercream;
                canvas.DrawCircle(0, 0, 11.8f, _fill);
                _stroke.Color = cocoaOutline;
                _stroke.StrokeWidth = 1.9f;
                canvas.DrawCircle(0, 0, 11.8f, _stroke);
                DrawMiniBrownBeret(canvas, 0f, -11.2f, 0.72f);
                DrawKawaiiFace(canvas, 0f, 1.5f, 1.0f, cocoaOutline, blushPink, sleepy: false);
                canvas.Restore();
                return true;

            case WeatherIconKind.PartlyCloudyDay:
                canvas.Save();
                canvas.Translate(0, bob * 0.7f);
                _fill.Color = buttercream;
                canvas.DrawCircle(-7f, -6.5f, 7.2f, _fill);
                _stroke.Color = cocoaOutline;
                _stroke.StrokeWidth = 1.6f;
                canvas.DrawCircle(-7f, -6.5f, 7.2f, _stroke);
                DrawKawaiiCloud(canvas, 2f, 4.5f, 0.98f, warmCream, cocoaOutline, blushPink, sleepy: false);
                canvas.Restore();
                return true;

            case WeatherIconKind.Cloudy:
                canvas.Save();
                canvas.Translate(0, bob * 0.7f);
                DrawKawaiiCloud(canvas, 0f, 1.5f, 1.08f, warmCream, cocoaOutline, blushPink, sleepy: false);
                DrawSparkleStar(canvas, 13.5f, -10.5f, 3.2f, buttercream);
                canvas.Restore();
                return true;

            case WeatherIconKind.Rain:
                DrawKawaiiCloud(canvas, 0f, -5f, 0.96f, new SKColor(0xF5, 0xEB, 0xDE), cocoaOutline, blushPink, sleepy: true);
                // Soft plump pastel sky teardrops falling gently
                float dropY = (sec * 12f) % 5f;
                for (int i = -1; i <= 1; i++)
                {
                    float dx = i * 7.8f;
                    float dy = 8f + ((dropY + (i + 1) * 1.7f) % 5f);
                    _fill.Color = pastelSky;
                    canvas.DrawOval(dx, dy, 2.5f, 3.6f, _fill);
                    _stroke.Color = cocoaOutline;
                    _stroke.StrokeWidth = 1.2f;
                    canvas.DrawOval(dx, dy, 2.5f, 3.6f, _stroke);
                    _fill.Color = SKColors.White;
                    canvas.DrawCircle(dx - 0.7f, dy - 1.1f, 0.7f, _fill);
                }
                return true;

            case WeatherIconKind.Thunderstorm:
                DrawKawaiiCloud(canvas, 0f, -6f, 0.96f, new SKColor(0xC9, 0xB3, 0xA2), cocoaOutline, blushPink, sleepy: true);
                // Cute rounded buttercream bolt + blush sparkles
                _path.Reset();
                _path.MoveTo(1.5f, 2.5f);
                _path.LineTo(-4.5f, 9.5f);
                _path.LineTo(0.5f, 9.5f);
                _path.LineTo(-2f, 16.5f);
                _path.LineTo(5.8f, 8f);
                _path.LineTo(1f, 8f);
                _path.Close();
                _fill.Color = MathF.Sin(sec * 5f) > 0.3f ? SKColors.White : buttercream;
                canvas.DrawPath(_path, _fill);
                _stroke.Color = cocoaOutline;
                _stroke.StrokeWidth = 1.6f;
                canvas.DrawPath(_path, _stroke);
                DrawSparkleStar(canvas, -11f, 11f, 2.6f, blushPink);
                DrawSparkleStar(canvas, 11f, 10f, 2.6f, buttercream);
                return true;

            case WeatherIconKind.Snow:
                DrawKawaiiCloud(canvas, 0f, -5.5f, 0.96f, warmCream, cocoaOutline, blushPink, sleepy: false);
                float fl = MathF.Sin(sec * 2.2f) * 1.6f;
                _fill.Color = SKColors.White;
                canvas.DrawCircle(-8f + fl, 10.5f, 2.8f, _fill);
                _fill.Color = blushPink;
                canvas.DrawCircle(0.5f - fl, 13.5f, 2.8f, _fill);
                _fill.Color = buttercream;
                canvas.DrawCircle(8.5f + fl * 0.6f, 10.5f, 2.8f, _fill);
                return true;

            case WeatherIconKind.Fog:
                // Soft pillowy pastel cream & blush mist puffs
                float fg = MathF.Sin(sec * 1.8f) * 2f;
                for (int i = 0; i < 3; i++)
                {
                    float y = -7.5f + i * 7.5f;
                    float dx = (i % 2 == 0) ? fg : -fg;
                    var pill = new SKRect(-14f + dx, y - 3f, 14f + dx, y + 3f);
                    _fill.Color = i == 1 ? blushPink.WithAlpha(215) : warmCream;
                    canvas.DrawRoundRect(pill, 3f, 3f, _fill);
                    _stroke.Color = cocoaOutline;
                    _stroke.StrokeWidth = 1.4f;
                    canvas.DrawRoundRect(pill, 3f, 3f, _stroke);
                }
                DrawSparkleStar(canvas, 14f, -12f, 2.8f, buttercream);
                return true;

            case WeatherIconKind.ClearNight:
                canvas.Save();
                canvas.Translate(0, bob * 0.7f);
                DrawComicMoon(canvas, -2f, 0.5f, 12f, buttercream, cocoaOutline);
                // Cozy sleepy blush cheek on moon + golden twinkle stars
                _fill.Color = blushPink.WithAlpha(190);
                canvas.DrawOval(-6.5f, 2.5f, 2.2f, 1.3f, _fill);
                float tw = 3.2f + MathF.Sin(sec * 3.5f) * 0.7f;
                DrawSparkleStar(canvas, 9.5f, -7.5f, tw, buttercream);
                DrawSparkleStar(canvas, 8.5f, 7.5f, 2.4f, blushPink);
                canvas.Restore();
                return true;

            case WeatherIconKind.CloudyNight:
                DrawComicMoon(canvas, -6.5f, -7f, 7.8f, buttercream, cocoaOutline);
                DrawSparkleStar(canvas, 11f, -10f, 2.8f, buttercream);
                DrawKawaiiCloud(canvas, 2f, 5f, 0.94f, warmCream, cocoaOutline, blushPink, sleepy: true);
                return true;
        }

        return false;
    }

    private void DrawKawaiiCloud(
        SKCanvas canvas, float ox, float oy, float s, SKColor fill, SKColor outline, SKColor blush, bool sleepy)
    {
        // Soft outline puffs
        _fill.Color = outline;
        DrawCloudPuffs(canvas, ox, oy, s * 1.12f, _fill);
        // Fluffy marshmallow body
        _fill.Color = fill;
        DrawCloudPuffs(canvas, ox, oy, s, _fill);
        // Cute smiling / sleepy kawaii face
        DrawKawaiiFace(canvas, ox, oy + 1.5f * s, s * 0.85f, outline, blush, sleepy);
    }

    private void DrawKawaiiFace(SKCanvas canvas, float cx, float cy, float s, SKColor ink, SKColor blush, bool sleepy)
    {
        // Rosy blush cheeks
        _fill.Color = blush;
        canvas.DrawOval(cx - 5.5f * s, cy + 1.2f * s, 2.1f * s, 1.3f * s, _fill);
        canvas.DrawOval(cx + 5.5f * s, cy + 1.2f * s, 2.1f * s, 1.3f * s, _fill);

        if (sleepy)
        {
            _stroke.Color = ink;
            _stroke.StrokeWidth = 1.4f * s;
            canvas.DrawArc(new SKRect(cx - 5.2f * s, cy - 2.6f * s, cx - 1.8f * s, cy + 0.2f * s), 10f, 160f, false, _stroke);
            canvas.DrawArc(new SKRect(cx + 1.8f * s, cy - 2.6f * s, cx + 5.2f * s, cy + 0.2f * s), 10f, 160f, false, _stroke);
        }
        else
        {
            _fill.Color = ink;
            canvas.DrawCircle(cx - 3.6f * s, cy - 1.2f * s, 1.35f * s, _fill);
            canvas.DrawCircle(cx + 3.6f * s, cy - 1.2f * s, 1.35f * s, _fill);
            // Tiny specular eye sparkles
            _fill.Color = SKColors.White;
            canvas.DrawCircle(cx - 4.0f * s, cy - 1.6f * s, 0.45f * s, _fill);
            canvas.DrawCircle(cx + 3.2f * s, cy - 1.6f * s, 0.45f * s, _fill);
        }

        // Cute little 'w' / curved smile
        _stroke.Color = ink;
        _stroke.StrokeWidth = 1.3f * s;
        canvas.DrawArc(new SKRect(cx - 2.2f * s, cy - 0.5f * s, cx + 2.2f * s, cy + 2.8f * s), 15f, 150f, false, _stroke);
    }

    // =========================================================================
    // 5. 8-BIT — AUTHENTIC 14×14 PIXEL-ART SPRITE MATRICES (ZERO ANTIALIASING)
    // =========================================================================
    private bool DrawPixel8BitWeatherIcon(SKCanvas canvas, float size, WeatherIconKind kind, float sec)
    {
        int frame = ((int)(sec * 2.2f)) & 1;
        string[] sprite = kind switch
        {
            WeatherIconKind.ClearDay => frame == 0 ? PixelSunFrame0 : PixelSunFrame1,
            WeatherIconKind.PartlyCloudyDay => PixelPartlyCloudy,
            WeatherIconKind.Cloudy => PixelCloudy,
            WeatherIconKind.Rain => frame == 0 ? PixelRainFrame0 : PixelRainFrame1,
            WeatherIconKind.Thunderstorm => frame == 0 ? PixelStormFrame0 : PixelStormFrame1,
            WeatherIconKind.Snow => frame == 0 ? PixelSnowFrame0 : PixelSnowFrame1,
            WeatherIconKind.Fog => frame == 0 ? PixelFogFrame0 : PixelFogFrame1,
            WeatherIconKind.ClearNight => frame == 0 ? PixelMoonFrame0 : PixelMoonFrame1,
            WeatherIconKind.CloudyNight => PixelCloudyNight,
            _ => PixelSunFrame0
        };

        DrawPixelSprite(canvas, sprite, size);
        return kind is WeatherIconKind.ClearDay or WeatherIconKind.Rain or WeatherIconKind.Thunderstorm
            or WeatherIconKind.Snow or WeatherIconKind.Fog or WeatherIconKind.ClearNight;
    }

    private void DrawPixelSprite(SKCanvas canvas, string[] rows, float targetSize)
    {
        int h = rows.Length;
        int w = rows[0].Length;
        float px = MathF.Max(1f, MathF.Floor(targetSize / Math.Max(w, h)));
        float totalW = w * px;
        float totalH = h * px;
        float originX = MathF.Round(-totalW * 0.5f);
        float originY = MathF.Round(-totalH * 0.5f);

        _fill.IsAntialias = false;
        for (int y = 0; y < h; y++)
        {
            string row = rows[y];
            for (int x = 0; x < row.Length; x++)
            {
                char ch = row[x];
                if (ch == '.')
                    continue;

                _fill.Color = ch switch
                {
                    'K' => new SKColor(0x09, 0x07, 0x16), // Crisp black pixel outline
                    'Y' => new SKColor(0xFF, 0xE6, 0x00), // Arcade yellow
                    'O' => new SKColor(0xFF, 0x8A, 0x00), // Arcade orange
                    'W' => new SKColor(0xFF, 0xFF, 0xFF), // Pure pixel white
                    'L' => new SKColor(0xB8, 0xD8, 0xFF), // Light cloud blue
                    'D' => new SKColor(0x64, 0x7A, 0xB8), // Dark storm slate
                    'C' => new SKColor(0x00, 0xF5, 0xD4), // 8-bit neon cyan
                    'P' => new SKColor(0xFF, 0x2E, 0x7E), // 8-bit magenta/heart
                    'G' => new SKColor(0x38, 0xFF, 0x7C), // 8-bit retro green
                    _ => SKColors.White
                };

                canvas.DrawRect(originX + x * px, originY + y * px, px, px, _fill);
            }
        }
        _fill.IsAntialias = true;
    }

    // Authentic 14x14 pixel-art weather sprites (K=outline, Y=yellow, O=orange, W=white, L=light blue, D=dark cloud, C=cyan)
    private static readonly string[] PixelSunFrame0 =
    [
        "......Y.......",
        "..O...Y...O...",
        "...O.KKK.O....",
        "....KYYYK.....",
        "...KYYYYYK....",
        "..KYYWYYYYK...",
        "YYKYYYYYYYKYY.",
        "..KYYYYYYYK...",
        "...KYYYYYK....",
        "....KYYYK.....",
        "...O.KKK.O....",
        "..O...Y...O...",
        "......Y.......",
        ".............."
    ];

    private static readonly string[] PixelSunFrame1 =
    [
        "......O.......",
        ".Y....O....Y..",
        "..Y..KKK..Y...",
        "....KYYYK.....",
        "...KYYYYYK....",
        "..KYYWYYYYK...",
        "OOKYYYYYYYKOO.",
        "..KYYYYYYYK...",
        "...KYYYYYK....",
        "....KYYYK.....",
        "..Y..KKK..Y...",
        ".Y....O....Y..",
        "......O.......",
        ".............."
    ];

    private static readonly string[] PixelPartlyCloudy =
    [
        "....Y.........",
        ".Y.KKK.Y......",
        "..KYYYK.......",
        ".KYYYYYK......",
        "..KYYKKKK.....",
        "...KKWWWWK....",
        "..KWWWWWWWK...",
        ".KWWWWWWWWWKK.",
        "KWWWWWWWWWWWWK",
        "KLLLLLLLLLLLLK",
        ".KKKKKKKKKKKK.",
        "..............",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelCloudy =
    [
        "..............",
        ".....KKKK.....",
        "....KWWWWK....",
        "..KKWWWWWWKK..",
        ".KWWWWWWWWWWK.",
        "KWWWWWWWWWWWWK",
        "KWWWWWWWWWWWWK",
        "KLLLLLLLLLLLLK",
        ".KKKKKKKKKKKK.",
        "..............",
        "..............",
        "..............",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelRainFrame0 =
    [
        "....KKKKK.....",
        "...KLLLLLK....",
        ".KKLLLLLLLKK..",
        "KLLLLLLLLLLLK.",
        "KDDDDDDDDDDDK.",
        ".KKKKKKKKKKK..",
        "..............",
        "..C...C...C...",
        ".C...C...C....",
        "..............",
        "...C...C...C..",
        "..C...C...C...",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelRainFrame1 =
    [
        "....KKKKK.....",
        "...KLLLLLK....",
        ".KKLLLLLLLKK..",
        "KLLLLLLLLLLLK.",
        "KDDDDDDDDDDDK.",
        ".KKKKKKKKKKK..",
        "..............",
        "....C...C...C.",
        "...C...C...C..",
        "..............",
        ".C...C...C....",
        "C...C...C.....",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelStormFrame0 =
    [
        "....KKKKK.....",
        "...KDDDDDK....",
        ".KKDDDDDDDKK..",
        "KDDDDDDDDDDDK.",
        "KDDDDDDDDDDDK.",
        ".KKKKKYYKKKK..",
        ".....KYYK.....",
        "....KYYYK.....",
        "...KYYYYYK....",
        ".....KYYK.....",
        "....KYYK......",
        "...KYYK.......",
        "....KK........",
        ".............."
    ];

    private static readonly string[] PixelStormFrame1 =
    [
        "....KKKKK.....",
        "...KDDDDDK....",
        ".KKDDDDDDDKK..",
        "KDDDDDDDDDDDK.",
        "KDDDDDDDDDDDK.",
        ".KKKKKWWKKKK..",
        ".....KWWK.....",
        "....KWWWK.....",
        "...KWWWWWK....",
        ".....KYYK.....",
        "....KYYK......",
        "...KYYK.......",
        "....KK........",
        ".............."
    ];

    private static readonly string[] PixelSnowFrame0 =
    [
        "....KKKKK.....",
        "...KWWWWWK....",
        ".KKWWWWWWWKK..",
        "KWWWWWWWWWWWK.",
        "KLLLLLLLLLLLK.",
        ".KKKKKKKKKKK..",
        "..............",
        "..W.......W...",
        ".WCW..C..WCW..",
        "..W..CWC..W...",
        "......C.......",
        "....W....W....",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelSnowFrame1 =
    [
        "....KKKKK.....",
        "...KWWWWWK....",
        ".KKWWWWWWWKK..",
        "KWWWWWWWWWWWK.",
        "KLLLLLLLLLLLK.",
        ".KKKKKKKKKKK..",
        "..............",
        ".....W........",
        "..C.WCW...C...",
        ".CWC.W...CWC..",
        "..C.......C...",
        "..W......W....",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelFogFrame0 =
    [
        "..............",
        "..............",
        ".KKKKKKKKKK...",
        "KWWWWWWWWWWK..",
        ".KKKKKKKKKK...",
        "..............",
        "...KKKKKKKKKK.",
        "..KCCCCCCCCCCK",
        "...KKKKKKKKKK.",
        "..............",
        ".KKKKKKKKKK...",
        "KLLLLLLLLLLK..",
        ".KKKKKKKKKK...",
        ".............."
    ];

    private static readonly string[] PixelFogFrame1 =
    [
        "..............",
        "..............",
        "...KKKKKKKKKK.",
        "..KWWWWWWWWWWK",
        "...KKKKKKKKKK.",
        "..............",
        ".KKKKKKKKKK...",
        "KCCCCCCCCCCK..",
        ".KKKKKKKKKK...",
        "..............",
        "...KKKKKKKKKK.",
        "..KLLLLLLLLLLK",
        "...KKKKKKKKKK.",
        ".............."
    ];

    private static readonly string[] PixelMoonFrame0 =
    [
        "..............",
        "....KKKK..C...",
        "..KKYYYYK.....",
        ".KYYYYKK......",
        ".KYYYK........",
        "KYYYYK....Y...",
        "KYYYYK...YWY..",
        "KYYYYK....Y...",
        ".KYYYK........",
        ".KYYYYKK...C..",
        "..KKYYYYK.....",
        "....KKKK......",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelMoonFrame1 =
    [
        "..............",
        "....KKKK..W...",
        "..KKYYYYK.....",
        ".KYYYYKK......",
        ".KYYYK....C...",
        "KYYYYK........",
        "KYYYYK....Y...",
        "KYYYYK........",
        ".KYYYK........",
        ".KYYYYKK..YWY.",
        "..KKYYYYK..Y..",
        "....KKKK......",
        "..............",
        ".............."
    ];

    private static readonly string[] PixelCloudyNight =
    [
        "..KKK.....C...",
        ".KYYYK........",
        "KYYYK.........",
        ".KYYKKKKK.....",
        "..KKDDDDDK....",
        ".KDDDDDDDDK...",
        "KDDDDDDDDDDKK.",
        "KDDDDDDDDDDDDK",
        "KLLLLLLLLLLLLK",
        ".KKKKKKKKKKKK.",
        "..............",
        "..............",
        "..............",
        ".............."
    ];

    // =========================================================================
    // CUSTOM PER-THEME HUD ICONS (GPU, CPU, FPS, RAM, CLOCK, MUSIC, BATTERY)
    // =========================================================================
    private void DrawSpqrHudIcon(SKCanvas canvas, float size, HudIconKind kind, ThemeDesignTokens tokens)
    {
        float r = size * 0.48f;
        var gold = tokens.PrimaryAccent;
        var crimson = tokens.SecondaryAccent;

        switch (kind)
        {
            case HudIconKind.Gpu:
            case HudIconKind.Fps:
                // Roman legion scutum shield with golden boss
                _fill.Color = crimson;
                canvas.DrawRoundRect(new SKRect(-r * 0.85f, -r, r * 0.85f, r), 2f, 2f, _fill);
                _stroke.Color = gold;
                _stroke.StrokeWidth = 1.4f;
                canvas.DrawRoundRect(new SKRect(-r * 0.85f, -r, r * 0.85f, r), 2f, 2f, _stroke);
                _fill.Color = gold;
                canvas.DrawCircle(0, 0, r * 0.34f, _fill);
                break;

            case HudIconKind.Cpu:
                // Miniature Ancient Roman galea helmet with crimson crest
                DrawRomanHelmetCore(canvas, r * 1.95f, tokens);
                break;

            case HudIconKind.Ram:
                // Classical Roman marble scroll / column capital
                _fill.Color = gold;
                canvas.DrawRect(-r, -r * 0.7f, r * 2f, r * 0.35f, _fill);
                canvas.DrawRect(-r * 0.7f, -r * 0.35f, r * 1.4f, r * 0.9f, _fill);
                canvas.DrawRect(-r, r * 0.55f, r * 2f, r * 0.35f, _fill);
                break;

            case HudIconKind.Music:
                // Classical Roman lyre U-shape + strings
                _stroke.Color = gold;
                _stroke.StrokeWidth = 1.5f;
                canvas.DrawArc(new SKRect(-r * 0.85f, -r * 0.6f, r * 0.85f, r), 0f, 180f, false, _stroke);
                canvas.DrawLine(-r * 0.85f, -r * 0.6f, -r * 0.65f, -r, _stroke);
                canvas.DrawLine(r * 0.85f, -r * 0.6f, r * 0.65f, -r, _stroke);
                canvas.DrawLine(-r * 0.7f, -r * 0.7f, r * 0.7f, -r * 0.7f, _stroke);
                break;

            default:
                DrawBatterySymbol(canvas, r, gold, crimson, rounded: false);
                break;
        }
    }

    private void DrawWesternHudIcon(SKCanvas canvas, float size, HudIconKind kind, ThemeDesignTokens tokens)
    {
        float r = size * 0.5f;
        var brass = tokens.PrimaryAccent;
        var ink = new SKColor(0x28, 0x15, 0x09);

        switch (kind)
        {
            case HudIconKind.Fps:
                DrawFivePointStar(canvas, 0, 0, r, brass, ink);
                break;

            case HudIconKind.Gpu:
            case HudIconKind.Cpu:
                // Lucky brass horseshoe
                _stroke.Color = brass;
                _stroke.StrokeWidth = 2.0f;
                canvas.DrawArc(new SKRect(-r * 0.8f, -r * 0.85f, r * 0.8f, r * 0.85f), 150f, 240f, false, _stroke);
                _fill.Color = tokens.SecondaryAccent;
                canvas.DrawCircle(-r * 0.62f, r * 0.55f, 1.3f, _fill);
                canvas.DrawCircle(r * 0.62f, r * 0.55f, 1.3f, _fill);
                break;

            case HudIconKind.Ram:
                // Wagon wheel
                _stroke.Color = brass;
                _stroke.StrokeWidth = 1.5f;
                canvas.DrawCircle(0, 0, r * 0.85f, _stroke);
                for (int i = 0; i < 4; i++)
                {
                    float a = i * 45f * MathF.PI / 180f;
                    canvas.DrawLine(-MathF.Cos(a) * r * 0.8f, -MathF.Sin(a) * r * 0.8f, MathF.Cos(a) * r * 0.8f, MathF.Sin(a) * r * 0.8f, _stroke);
                }
                break;

            default:
                DrawBatterySymbol(canvas, r, brass, ink, rounded: false);
                break;
        }
    }

    private void DrawComicsHudIcon(SKCanvas canvas, float size, HudIconKind kind, ThemeDesignTokens tokens)
    {
        float r = size * 0.52f;
        var ink = new SKColor(0x06, 0x08, 0x10);
        var yellow = tokens.PrimaryAccent;
        var red = tokens.SecondaryAccent;

        switch (kind)
        {
            case HudIconKind.Fps:
                DrawComicBurstPolygon(canvas, 0, 0, r, r * 0.52f, 7, yellow, ink, 1.5f);
                break;
            case HudIconKind.Gpu:
            case HudIconKind.Cpu:
                // Chunky inked comic bolt
                _path.Reset();
                _path.MoveTo(r * 0.1f, -r);
                _path.LineTo(-r * 0.7f, r * 0.1f);
                _path.LineTo(0f, r * 0.1f);
                _path.LineTo(-r * 0.2f, r);
                _path.LineTo(r * 0.7f, -r * 0.1f);
                _path.LineTo(0f, -r * 0.1f);
                _path.Close();
                _fill.Color = kind == HudIconKind.Gpu ? yellow : red;
                canvas.DrawPath(_path, _fill);
                _stroke.Color = ink;
                _stroke.StrokeWidth = 1.4f;
                canvas.DrawPath(_path, _stroke);
                break;
            case HudIconKind.Ram:
                _fill.Color = new SKColor(0x00, 0xE5, 0xFF);
                canvas.DrawRect(-r * 0.85f, -r * 0.6f, r * 1.7f, r * 1.2f, _fill);
                _stroke.Color = ink;
                _stroke.StrokeWidth = 1.6f;
                canvas.DrawRect(-r * 0.85f, -r * 0.6f, r * 1.7f, r * 1.2f, _stroke);
                break;
            default:
                DrawBatterySymbol(canvas, r, yellow, ink, rounded: false);
                break;
        }
    }

    private void DrawPompompurinHudIcon(SKCanvas canvas, float size, HudIconKind kind, ThemeDesignTokens tokens)
    {
        float r = size * 0.48f;
        var cream = tokens.PrimaryAccent;
        var blush = tokens.SecondaryAccent;
        var cocoa = new SKColor(0x5A, 0x38, 0x25);

        switch (kind)
        {
            case HudIconKind.Gpu:
            case HudIconKind.Cpu:
                // Original cozy paw-print emblem
                _fill.Color = kind == HudIconKind.Gpu ? cream : blush;
                canvas.DrawOval(0, r * 0.25f, r * 0.56f, r * 0.44f, _fill);
                canvas.DrawCircle(-r * 0.55f, -r * 0.35f, r * 0.25f, _fill);
                canvas.DrawCircle(0, -r * 0.58f, r * 0.26f, _fill);
                canvas.DrawCircle(r * 0.55f, -r * 0.35f, r * 0.25f, _fill);
                break;

            case HudIconKind.Fps:
                DrawSparkleStar(canvas, 0, 0, r * 1.05f, cream);
                break;

            case HudIconKind.Ram:
                // Cozy bow / caramel candy icon
                _fill.Color = blush;
                canvas.DrawCircle(-r * 0.45f, 0, r * 0.45f, _fill);
                canvas.DrawCircle(r * 0.45f, 0, r * 0.45f, _fill);
                _fill.Color = cream;
                canvas.DrawCircle(0, 0, r * 0.32f, _fill);
                break;

            default:
                DrawBatterySymbol(canvas, r, cream, cocoa, rounded: true);
                break;
        }
    }

    private void DrawPixel8BitHudIcon(SKCanvas canvas, float size, HudIconKind kind, ThemeDesignTokens tokens)
    {
        string[] sprite = kind switch
        {
            HudIconKind.Gpu => PixelIconGpu,
            HudIconKind.Cpu => PixelIconCpu,
            HudIconKind.Fps => PixelIconHeart,
            HudIconKind.Ram => PixelIconRam,
            HudIconKind.Music => PixelIconNote,
            _ => PixelIconBattery
        };
        DrawPixelSprite(canvas, sprite, size);
    }

    private static readonly string[] PixelIconCpu =
    [
        ".C.C.C..",
        "KCCCCCK.",
        "KCWWWC..",
        "KCWYYCK.",
        "KCWWWC..",
        "KCCCCCK.",
        ".C.C.C..",
        "........"
    ];

    private static readonly string[] PixelIconGpu =
    [
        "..O.....",
        ".OYO....",
        "OYYYO...",
        "OYWYYO..",
        "OYYYYO..",
        ".OYYO...",
        "..OO....",
        "........"
    ];

    private static readonly string[] PixelIconHeart =
    [
        ".PP..PP.",
        "PWPPPPPP",
        "PPPPPPPP",
        "PPPPPPPP",
        ".PPPPPP.",
        "..PPPP..",
        "...PP...",
        "........"
    ];

    private static readonly string[] PixelIconRam =
    [
        "KKKKKKKK",
        "KGGGGGGK",
        "KGYGYGYK",
        "KGGGGGGK",
        "KKKKKKKK",
        ".Y.Y.Y.Y",
        "........",
        "........"
    ];

    private static readonly string[] PixelIconNote =
    [
        "...CCCCC",
        "...C...C",
        "...C...C",
        ".CCC.CCC",
        "CCCC.CCC",
        ".CC...C.",
        "........",
        "........"
    ];

    private static readonly string[] PixelIconBattery =
    [
        "KKKKKK..",
        "KGGGGKK.",
        "KGGGGKK.",
        "KGGGGKK.",
        "KKKKKK..",
        "........",
        "........",
        "........"
    ];

    // =========================================================================
    // SHARED GEOMETRIC PRIMITIVES
    // =========================================================================
    private void DrawBatterySymbol(SKCanvas canvas, float r, SKColor fill, SKColor stroke, bool rounded)
    {
        var body = new SKRect(-r, -r * 0.6f, r * 0.78f, r * 0.6f);
        _fill.Color = fill;
        if (rounded) canvas.DrawRoundRect(body, 2.5f, 2.5f, _fill);
        else canvas.DrawRect(body, _fill);
        _stroke.Color = stroke;
        _stroke.StrokeWidth = 1.4f;
        if (rounded) canvas.DrawRoundRect(body, 2.5f, 2.5f, _stroke);
        else canvas.DrawRect(body, _stroke);
        _fill.Color = stroke;
        canvas.DrawRect(r * 0.8f, -r * 0.28f, r * 0.26f, r * 0.56f, _fill);
    }

    private void DrawCrescentShape(SKCanvas canvas, float cx, float cy, float r, SKColor moonCol, SKColor cutoutCol)
    {
        _fill.Color = moonCol;
        canvas.DrawCircle(cx, cy, r, _fill);
        _fill.Color = cutoutCol;
        canvas.DrawCircle(cx + r * 0.44f, cy - r * 0.25f, r * 0.85f, _fill);
    }

    private void DrawSparkleStar(SKCanvas canvas, float cx, float cy, float r, SKColor color)
    {
        _path.Reset();
        _path.MoveTo(cx, cy - r);
        _path.LineTo(cx + r * 0.28f, cy - r * 0.28f);
        _path.LineTo(cx + r, cy);
        _path.LineTo(cx + r * 0.28f, cy + r * 0.28f);
        _path.LineTo(cx, cy + r);
        _path.LineTo(cx - r * 0.28f, cy + r * 0.28f);
        _path.LineTo(cx - r, cy);
        _path.LineTo(cx - r * 0.28f, cy - r * 0.28f);
        _path.Close();
        _fill.Color = color;
        canvas.DrawPath(_path, _fill);
    }

    private void DrawSixPointStar(SKCanvas canvas, float cx, float cy, float r, SKColor color)
    {
        _stroke.Color = color;
        _stroke.StrokeWidth = 1.3f;
        for (int i = 0; i < 3; i++)
        {
            float a = (i * 60f) * MathF.PI / 180f;
            canvas.DrawLine(cx - MathF.Cos(a) * r, cy - MathF.Sin(a) * r, cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r, _stroke);
        }
    }

    private void DrawFivePointStar(SKCanvas canvas, float cx, float cy, float outerR, SKColor fill, SKColor stroke)
    {
        float innerR = outerR * 0.44f;
        _path.Reset();
        for (int i = 0; i < 10; i++)
        {
            float r = i % 2 == 0 ? outerR : innerR;
            float a = (i * 36f - 90f) * MathF.PI / 180f;
            float px = cx + MathF.Cos(a) * r;
            float py = cy + MathF.Sin(a) * r;
            if (i == 0) _path.MoveTo(px, py);
            else _path.LineTo(px, py);
        }
        _path.Close();
        _fill.Color = fill;
        canvas.DrawPath(_path, _fill);
        _stroke.Color = stroke;
        _stroke.StrokeWidth = 1.2f;
        canvas.DrawPath(_path, _stroke);
    }

    // =========================================================================
    // THEME SIGNATURE ILLUSTRATIONS: OUTLAWS BULLET HOLES & S.P.Q.R. ROMAN HELMET
    // =========================================================================

    /// <summary>
    /// Draws a classic Outlaws (1997) revolver bullet hole with scorched gunpowder halo,
    /// splintered radial wood/parchment cracks, dented rim bevel, and deep pitch-black core.
    /// Zero per-frame allocations (reuses internal SKPaint/SKPath instances).
    /// </summary>
    public void DrawOutlawsBulletHole(SKCanvas canvas, float cx, float cy, float radius = 3.2f, int seed = 0)
    {
        float r = Math.Clamp(radius, 1.8f, 8.5f);
        float baseAngle = (seed * 1.17f) % (MathF.PI * 2f);

        _fill.IsAntialias = true;
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeJoin = SKStrokeJoin.Round;

        // 1. Subtle scorched gunpowder halo around impact
        _fill.Color = new SKColor(0x2B, 0x14, 0x06, 78);
        canvas.DrawCircle(cx, cy, r * 1.95f, _fill);

        // 2. Jagged radial wood/parchment cracks & splintered chips
        const int crackCount = 7;
        for (int i = 0; i < crackCount; i++)
        {
            float jitter = MathF.Sin((seed + 1) * 3.1f + i * 2.3f) * 0.24f;
            float angle = baseAngle + (i * MathF.PI * 2f / crackCount) + jitter;
            float lenMul = 1.65f + ((i + seed) % 3) * 0.42f;
            float x1 = cx + MathF.Cos(angle) * (r * 0.85f);
            float y1 = cy + MathF.Sin(angle) * (r * 0.85f);
            float midAngle = angle + ((i % 2 == 0) ? 0.14f : -0.14f);
            float xm = cx + MathF.Cos(midAngle) * (r * (lenMul * 0.62f));
            float ym = cy + MathF.Sin(midAngle) * (r * (lenMul * 0.62f));
            float x2 = cx + MathF.Cos(angle) * (r * lenMul);
            float y2 = cy + MathF.Sin(angle) * (r * lenMul);

            // Light splinter edge highlight on lower-right side for crisp contrast on dark wood & parchment
            if (MathF.Cos(angle) + MathF.Sin(angle) > 0f)
            {
                _stroke.Color = new SKColor(0xF0, 0xD4, 0x96, 150);
                _stroke.StrokeWidth = Math.Max(0.8f, r * 0.24f);
                canvas.DrawLine(x1 + 0.6f, y1 + 0.6f, xm + 0.6f, ym + 0.6f, _stroke);
            }

            _stroke.Color = new SKColor(0x22, 0x0F, 0x05, 225);
            _stroke.StrokeWidth = Math.Max(0.85f, r * 0.28f);
            _path.Reset();
            _path.MoveTo(x1, y1);
            _path.LineTo(xm, ym);
            _path.LineTo(x2, y2);
            canvas.DrawPath(_path, _stroke);
        }

        // 3. Torn rim crater (irregular 9-point polygon) with embossed brass/parchment lower-right catchlight
        _path.Reset();
        const int rimPts = 9;
        for (int i = 0; i < rimPts; i++)
        {
            float a = baseAngle + i * (MathF.PI * 2f / rimPts);
            float rr = r * (1.26f + 0.20f * MathF.Sin(i * 2.7f + seed * 1.9f));
            float px = cx + MathF.Cos(a) * rr;
            float py = cy + MathF.Sin(a) * rr;
            if (i == 0) _path.MoveTo(px, py); else _path.LineTo(px, py);
        }
        _path.Close();

        _fill.Color = new SKColor(0x5A, 0x30, 0x12, 230);
        canvas.DrawPath(_path, _fill);

        // Lower-right rim highlight for recessed 3D depth
        _stroke.Color = new SKColor(0xF4, 0xDB, 0xA0, 175);
        _stroke.StrokeWidth = Math.Max(0.85f, r * 0.26f);
        canvas.DrawArc(new SKRect(cx - r * 1.12f, cy - r * 1.12f, cx + r * 1.12f, cy + r * 1.12f), 12f, 88f, false, _stroke);

        // 4. Deep pitch-black bullet core (slightly organic oval)
        _path.Reset();
        const int corePts = 8;
        for (int i = 0; i < corePts; i++)
        {
            float a = baseAngle + i * (MathF.PI * 2f / corePts);
            float rx = r * (0.88f + 0.10f * MathF.Cos(i * 3.1f + seed));
            float ry = r * (0.82f + 0.10f * MathF.Sin(i * 2.3f + seed));
            float px = cx + MathF.Cos(a) * rx;
            float py = cy + MathF.Sin(a) * ry;
            if (i == 0) _path.MoveTo(px, py); else _path.LineTo(px, py);
        }
        _path.Close();

        _fill.Color = new SKColor(0x10, 0x06, 0x02, 252);
        canvas.DrawPath(_path, _fill);
    }

    /// <summary>
    /// Draws an Ancient Roman legionary / centurion helmet (galea) in the Hercules / Greek-Roman
    /// black-figure amphora graphic style (Olympic gold, imperial crimson-terracotta plumed crest,
    /// obsidian ink contours, flared neck guard, brow visor, and cheek guard).
    /// </summary>
    public void DrawRomanHelmet(
        SKCanvas canvas,
        float cx,
        float cy,
        float size,
        ThemeDesignTokens tokens,
        bool flipHorizontal = false)
    {
        canvas.Save();
        canvas.Translate(cx, cy);
        if (flipHorizontal)
            canvas.Scale(-1f, 1f);

        DrawRomanHelmetCore(canvas, size, tokens);
        canvas.Restore();
    }

    private void DrawRomanHelmetCore(SKCanvas canvas, float size, ThemeDesignTokens tokens)
    {
        // Normalize coordinates on a [-1..1] unit square scaled by s = size * 0.5
        float s = Math.Max(6f, size * 0.5f);
        var gold = tokens.PrimaryAccent;
        var goldDark = new SKColor(0xB8, 0x82, 0x1E);
        var ivoryShine = new SKColor(0xFF, 0xF3, 0xCC);
        var crestRed = new SKColor(0xC8, 0x2E, 0x1E);
        var crestHi = tokens.SecondaryAccent;
        var ink = new SKColor(0x14, 0x0C, 0x08);
        float outlineW = Math.Clamp(s * 0.095f, 1.0f, 2.3f);

        _fill.IsAntialias = true;
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeJoin = SKStrokeJoin.Round;

        // 1. Plumed Roman Crest (Crista) — bold sweeping crescent plume arcing from brow to nape
        _path.Reset();
        _path.MoveTo(s * 0.50f, -s * 0.54f);
        _path.CubicTo(s * 0.24f, -s * 1.04f, -s * 0.52f, -s * 1.02f, -s * 0.88f, -s * 0.34f);
        _path.CubicTo(-s * 0.96f, -s * 0.14f, -s * 0.98f, s * 0.12f, -s * 0.84f, s * 0.30f);
        _path.LineTo(-s * 0.58f, s * 0.10f);
        _path.CubicTo(-s * 0.64f, -s * 0.18f, -s * 0.54f, -s * 0.50f, -s * 0.22f, -s * 0.60f);
        _path.CubicTo(s * 0.06f, -s * 0.68f, s * 0.28f, -s * 0.58f, s * 0.40f, -s * 0.42f);
        _path.Close();

        _fill.Color = crestRed;
        canvas.DrawPath(_path, _fill);

        // Stylized Hercules feather highlights along upper edge of crest
        if (s >= 10f)
        {
            _stroke.Color = crestHi.WithAlpha(210);
            _stroke.StrokeWidth = Math.Max(1.0f, s * 0.07f);
            for (int i = 0; i < 6; i++)
            {
                float a = (-142f + i * 24f) * MathF.PI / 180f;
                float rIn = s * 0.62f;
                float rOut = s * 0.90f;
                canvas.DrawLine(
                    -s * 0.12f + MathF.Cos(a) * rIn,
                    -s * 0.08f + MathF.Sin(a) * rIn,
                    -s * 0.12f + MathF.Cos(a) * rOut,
                    -s * 0.08f + MathF.Sin(a) * rOut,
                    _stroke);
            }
        }

        _stroke.Color = ink;
        _stroke.StrokeWidth = outlineW;
        canvas.DrawPath(_path, _stroke);

        // 2. Golden Crest Holder (pedestal bracket between plume and helmet dome)
        _path.Reset();
        _path.MoveTo(-s * 0.18f, -s * 0.60f);
        _path.LineTo(s * 0.12f, -s * 0.58f);
        _path.LineTo(s * 0.16f, -s * 0.40f);
        _path.LineTo(-s * 0.24f, -s * 0.40f);
        _path.Close();
        _fill.Color = goldDark;
        canvas.DrawPath(_path, _fill);
        _stroke.Color = ink;
        _stroke.StrokeWidth = outlineW * 0.85f;
        canvas.DrawPath(_path, _stroke);

        // 3. Obsidian Face Opening / Shadow Recess behind helmet (Hercules black-figure silhouette)
        _path.Reset();
        _path.MoveTo(s * 0.12f, -s * 0.08f);
        _path.LineTo(s * 0.58f, -s * 0.06f);
        _path.CubicTo(s * 0.60f, s * 0.24f, s * 0.52f, s * 0.54f, s * 0.34f, s * 0.72f);
        _path.LineTo(s * 0.02f, s * 0.66f);
        _path.Close();
        _fill.Color = ink;
        canvas.DrawPath(_path, _fill);

        // 4. Main Helmet Dome (Galea) + Distinctive Flared Rear Neck Guard + Brow Visor
        _path.Reset();
        // Start at brow peak (front right)
        _path.MoveTo(s * 0.74f, -s * 0.04f);
        // Sweeping front brow ridge upward to rounded crown
        _path.CubicTo(s * 0.66f, -s * 0.36f, s * 0.36f, -s * 0.52f, -s * 0.02f, -s * 0.50f);
        // Back of skull curving down to flared Roman neck guard (neck apron)
        _path.CubicTo(-s * 0.42f, -s * 0.48f, -s * 0.62f, -s * 0.16f, -s * 0.58f, s * 0.22f);
        // Rear flared neck guard jutting out to back-left
        _path.LineTo(-s * 0.86f, s * 0.42f);
        _path.LineTo(-s * 0.76f, s * 0.56f);
        _path.CubicTo(-s * 0.48f, s * 0.52f, -s * 0.28f, s * 0.48f, -s * 0.16f, s * 0.42f);
        // Ear cutout & temple arch forward under brow
        _path.LineTo(-s * 0.06f, s * 0.08f);
        _path.CubicTo(s * 0.16f, s * 0.00f, s * 0.44f, s * 0.02f, s * 0.74f, -s * 0.04f);
        _path.Close();

        _fill.Color = gold;
        canvas.DrawPath(_path, _fill);

        // Warm darker gold shading along rear neck guard & lower rim
        if (s >= 10f)
        {
            _stroke.Color = goldDark;
            _stroke.StrokeWidth = Math.Max(1.1f, s * 0.10f);
            canvas.DrawLine(-s * 0.56f, s * 0.24f, -s * 0.78f, s * 0.44f, _stroke);
            canvas.DrawLine(s * 0.02f, -s * 0.04f, s * 0.68f, -s * 0.06f, _stroke);

            // Glossy Hercules amphora ivory highlight arc on crown
            _stroke.Color = ivoryShine.WithAlpha(220);
            _stroke.StrokeWidth = Math.Max(1.0f, s * 0.085f);
            canvas.DrawArc(new SKRect(-s * 0.42f, -s * 0.42f, s * 0.46f, s * 0.28f), 215f, 92f, false, _stroke);
        }

        _stroke.Color = ink;
        _stroke.StrokeWidth = outlineW;
        canvas.DrawPath(_path, _stroke);

        // 5. Sculpted Roman Cheek Guard (Buccula) curving over the jaw
        _path.Reset();
        _path.MoveTo(-s * 0.12f, s * 0.06f);
        _path.LineTo(s * 0.22f, s * 0.08f);
        _path.CubicTo(s * 0.30f, s * 0.28f, s * 0.46f, s * 0.42f, s * 0.50f, s * 0.62f);
        _path.CubicTo(s * 0.44f, s * 0.80f, s * 0.20f, s * 0.84f, s * 0.02f, s * 0.70f);
        _path.CubicTo(-s * 0.14f, s * 0.56f, -s * 0.20f, s * 0.32f, -s * 0.12f, s * 0.06f);
        _path.Close();

        _fill.Color = gold;
        canvas.DrawPath(_path, _fill);

        _stroke.Color = ink;
        _stroke.StrokeWidth = outlineW;
        canvas.DrawPath(_path, _stroke);

        // 6. Hercules-style golden boss studs / temple spiral rivet
        if (s >= 10f)
        {
            _fill.Color = ivoryShine;
            canvas.DrawCircle(s * 0.18f, s * 0.44f, Math.Max(1.1f, s * 0.075f), _fill);
            _stroke.Color = ink;
            _stroke.StrokeWidth = Math.Max(0.8f, s * 0.055f);
            canvas.DrawCircle(s * 0.18f, s * 0.44f, Math.Max(1.1f, s * 0.075f), _stroke);

            // Brow ridge accent stud
            _fill.Color = crestRed;
            canvas.DrawCircle(s * 0.42f, -s * 0.15f, Math.Max(1.0f, s * 0.065f), _fill);
        }
    }

    public void Dispose()
    {
        _fill.Dispose();
        _stroke.Dispose();
        _path.Dispose();
    }
}
