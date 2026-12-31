using SkiaSharp;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Procedural, zero-asset, low-CPU SkiaSharp vector and pixel-art painter for the 7 WOOF Display Hub themes:
/// Clean and Cyberpunk remain unchanged; S.P.Q.R., Western, Comics, Pompompurin, and 8-Bit each feature
/// bespoke backdrops, distinctive architectural/illustrative card frames, and subtle animations.
/// </summary>
internal sealed class LcdThemePainter : IDisposable
{
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPath _path = new();
    private readonly SKTypeface _monoTypeface;

    public LcdThemePainter()
    {
        _monoTypeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
            ?? SKTypeface.FromFamilyName("Courier New", SKFontStyle.Bold)
            ?? SKTypeface.Default;
    }

    public SKTypeface MonoTypeface => _monoTypeface;

    /// <summary>
    /// Draws the procedural theme background for the active <see cref="LcdThemeDescriptor"/>.
    /// Returns true if the backdrop uses lightweight decorative animation when elapsed advances.
    /// </summary>
    public bool DrawBackdrop(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        // Base gradient fill
        using (var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(0, h),
            [theme.Background, theme.BackgroundAlt],
            [0f, 1f],
            SKShaderTileMode.Clamp))
        {
            _fill.Shader = shader;
            _fill.Color = SKColors.White;
            canvas.DrawRect(0, 0, w, h, _fill);
            _fill.Shader = null;
        }

        switch (theme.BackdropMotif)
        {
            // Clean & Cyberpunk — UNTOUCHED
            case LcdBackdropMotif.Clean:
                return false;

            case LcdBackdropMotif.OutrunSynthwave:
                DrawOutrunSubtleBackdrop(canvas, w, h, theme, elapsed);
                return false;

            // 5 Redesigned Themes
            case LcdBackdropMotif.AncientRome:
                DrawAncientRomeMotif(canvas, w, h, theme, elapsed);
                return true;

            case LcdBackdropMotif.WesternSaloon:
                DrawWesternSaloonMotif(canvas, w, h, theme, elapsed);
                return true;

            case LcdBackdropMotif.ComicHalftone:
                DrawComicHalftoneMotif(canvas, w, h, theme, elapsed);
                return true;

            case LcdBackdropMotif.PompompurinKawaii:
                DrawPompompurinMotif(canvas, w, h, theme, elapsed);
                return true;

            case LcdBackdropMotif.Retro8BitGrid:
                DrawRetro8BitGridMotif(canvas, w, h, theme, elapsed);
                return true;

            default:
                return false;
        }
    }

    /// <summary>
    /// Draws a theme-styled card container (Clean/Rounded and Cyberpunk/Chamfered remain untouched;
    /// DoubleRule/S.P.Q.R., Notched/Western, ComicBold/Comics, KawaiiPill/Pompompurin, and PixelStep/8-Bit
    /// have unmistakably different geometry, shadows, and decorative trim).
    /// </summary>
    public void DrawThemedCard(
        SKCanvas canvas,
        SKRect rect,
        LcdThemeDescriptor theme,
        byte cardAlpha,
        SKColor? borderOverride = null)
    {
        var fillCol = theme.CardBackground.WithAlpha(cardAlpha);
        var borderCol = borderOverride ?? theme.CardBorder;
        var accentCol = theme.PrimaryAccent;
        var secCol = theme.SecondaryAccent;

        switch (theme.FrameStyle)
        {
            // CLEAN — UNTOUCHED
            case LcdCardFrameStyle.Rounded:
            {
                float r = theme.CornerRadius;
                _fill.Color = fillCol;
                canvas.DrawRoundRect(rect, r, r, _fill);

                _stroke.Color = borderCol.WithAlpha(210);
                _stroke.StrokeWidth = theme.BorderWidth;
                canvas.DrawRoundRect(rect, r, r, _stroke);
                break;
            }

            // CYBERPUNK — UNTOUCHED
            case LcdCardFrameStyle.Chamfered:
            {
                float cut = 7f;
                BuildChamferPath(rect, cut);
                _fill.Color = fillCol;
                canvas.DrawPath(_path, _fill);

                _stroke.Color = borderCol.WithAlpha(210);
                _stroke.StrokeWidth = theme.BorderWidth;
                canvas.DrawPath(_path, _stroke);

                _stroke.Color = accentCol.WithAlpha(235);
                _stroke.StrokeWidth = 2f;
                canvas.DrawLine(rect.Left, rect.Top + cut + 4f, rect.Left, rect.Top + cut, _stroke);
                canvas.DrawLine(rect.Left, rect.Top + cut, rect.Left + cut, rect.Top, _stroke);
                canvas.DrawLine(rect.Left + cut, rect.Top, rect.Left + cut + 10f, rect.Top, _stroke);

                _stroke.Color = secCol.WithAlpha(210);
                canvas.DrawLine(rect.Right - cut - 10f, rect.Bottom, rect.Right - cut, rect.Bottom, _stroke);
                canvas.DrawLine(rect.Right - cut, rect.Bottom, rect.Right, rect.Bottom - cut, _stroke);
                break;
            }

            // S.P.Q.R. — Hercules-inspired Greek-Roman Amphora Black-Figure Panel, Greek-Key Frieze & Ionic Spiral Volutes
            case LcdCardFrameStyle.DoubleRule:
            {
                _fill.Color = fillCol;
                canvas.DrawRect(rect, _fill);

                // Terracotta amphora top header strip with crisp Greek-key meander blocks
                _fill.Color = new SKColor(0xA6, 0x4B, 0x22, 215);
                canvas.DrawRect(rect.Left + 2f, rect.Top + 2f, rect.Width - 4f, 5.5f, _fill);

                _stroke.Color = borderCol.WithAlpha(220);
                _stroke.StrokeWidth = 1.1f;
                for (float dx = rect.Left + 8f; dx < rect.Right - 10f; dx += 10f)
                {
                    // Mini Greek-key meander hook
                    _path.Reset();
                    _path.MoveTo(dx, rect.Top + 6.5f);
                    _path.LineTo(dx, rect.Top + 3.2f);
                    _path.LineTo(dx + 6f, rect.Top + 3.2f);
                    _path.LineTo(dx + 6f, rect.Top + 6.0f);
                    _path.LineTo(dx + 3f, rect.Top + 6.0f);
                    canvas.DrawPath(_path, _stroke);
                }

                // Outer Olympic gold border + inner fine terracotta rule
                _stroke.Color = borderCol.WithAlpha(245);
                _stroke.StrokeWidth = 1.9f;
                canvas.DrawRect(rect, _stroke);

                var inner = new SKRect(rect.Left + 3.5f, rect.Top + 8.5f, rect.Right - 3.5f, rect.Bottom - 3.5f);
                _stroke.Color = secCol.WithAlpha(155);
                _stroke.StrokeWidth = 1.0f;
                canvas.DrawRect(inner, _stroke);

                // Iconic Hercules curly Ionic spiral volutes on the 4 corners
                DrawIonicVolute(canvas, rect.Left + 4.5f, rect.Top + 4.5f, 3.8f, borderCol);
                DrawIonicVolute(canvas, rect.Right - 4.5f, rect.Top + 4.5f, 3.8f, borderCol);
                DrawIonicVolute(canvas, rect.Left + 4.5f, rect.Bottom - 4.5f, 3.4f, borderCol);
                DrawIonicVolute(canvas, rect.Right - 4.5f, rect.Bottom - 4.5f, 3.4f, borderCol);
                break;
            }

            // WESTERN — Outlaws (1997) Embossed Antique Brass Filigree Frame over Ivory Parchment Card
            case LcdCardFrameStyle.Notched:
            {
                float n = 5.5f;
                BuildNotchedPath(rect, n);

                // Deep Outlaws cast shadow
                canvas.Save();
                canvas.Translate(2f, 2.5f);
                _fill.Color = new SKColor(0x16, 0x0A, 0x03, 185);
                canvas.DrawPath(_path, _fill);
                canvas.Restore();

                // Ivory parchment interior
                _fill.Color = fillCol;
                canvas.DrawPath(_path, _fill);

                // Subtle horizontal parchment texture lines
                _stroke.Color = new SKColor(0x8A, 0x62, 0x36, 30);
                _stroke.StrokeWidth = 0.9f;
                for (float gy = rect.Top + 15f; gy < rect.Bottom - 8f; gy += 15f)
                    canvas.DrawLine(rect.Left + 5f, gy, rect.Right - 5f, gy, _stroke);

                // Outlaws-style dark bronze outer bevel + hammered antique brass filigree frame
                _stroke.Color = new SKColor(0x30, 0x1A, 0x07, 250);
                _stroke.StrokeWidth = 4.2f;
                canvas.DrawPath(_path, _stroke);

                _stroke.Color = borderCol;
                _stroke.StrokeWidth = 2.4f;
                canvas.DrawPath(_path, _stroke);

                // Bright gold inner highlight ridge (embossed brass shine)
                _stroke.Color = new SKColor(0xF5, 0xD8, 0x82, 185);
                _stroke.StrokeWidth = 0.9f;
                canvas.DrawLine(rect.Left + n + 3f, rect.Top + 1.5f, rect.Right - n - 3f, rect.Top + 1.5f, _stroke);

                // Delicate Outlaws corner scrollwork curls & brass rivets
                DrawBrassFiligreeCorner(canvas, rect.Left + n + 2f, rect.Top + n + 2f, 1f, 1f, borderCol);
                DrawBrassFiligreeCorner(canvas, rect.Right - n - 2f, rect.Top + n + 2f, -1f, 1f, borderCol);
                DrawBrassFiligreeCorner(canvas, rect.Left + n + 2f, rect.Bottom - n - 2f, 1f, -1f, borderCol);
                DrawBrassFiligreeCorner(canvas, rect.Right - n - 2f, rect.Bottom - n - 2f, -1f, -1f, borderCol);
                break;
            }

            // COMICS — Authentic Vintage American Comic Panel: Solid Black Shadow, Yellow Caption Strip, CMYK Ben-Day Dots & Heavy 3.2px Ink
            case LcdCardFrameStyle.ComicBold:
            {
                // Solid hard black comic offset drop shadow (+3.5px, +3.5px)
                _fill.Color = new SKColor(0x08, 0x08, 0x0C, 245);
                canvas.DrawRect(rect.Left + 3.5f, rect.Top + 3.5f, rect.Width, rect.Height, _fill);

                // Vintage off-white comic paper interior
                _fill.Color = fillCol;
                canvas.DrawRect(rect, _fill);

                // Classic Golden/Silver-Age yellow comic caption header bar on framed sub-panels (never crosses wide footer/ambient text)
                if (rect.Height >= 68f && rect.Width <= 220f)
                {
                    float headerH = Math.Min(20f, rect.Height * 0.24f);
                    _fill.Color = new SKColor(0xFF, 0xE0, 0x2E, 238);
                    canvas.DrawRect(rect.Left + 1.5f, rect.Top + 1.5f, rect.Width - 3f, headerH, _fill);

                    _stroke.Color = new SKColor(0x0A, 0x0A, 0x0E);
                    _stroke.StrokeWidth = 1.8f;
                    canvas.DrawLine(rect.Left + 1f, rect.Top + headerH + 1.5f, rect.Right - 1f, rect.Top + headerH + 1.5f, _stroke);
                }

                // Subtle cyan CMYK Ben-Day halftone shading dots along lower edge
                _fill.Color = new SKColor(0x00, 0x9E, 0xFF, 44);
                for (float dy = rect.Bottom - 16f; dy < rect.Bottom - 4f; dy += 5.5f)
                {
                    for (float dx = rect.Left + 6f; dx < rect.Right - 6f; dx += 7f)
                        canvas.DrawCircle(dx, dy, 1.4f, _fill);
                }

                // Heavy 3.2px pure black comic ink border
                _stroke.Color = new SKColor(0x08, 0x08, 0x0C);
                _stroke.StrokeWidth = 3.2f;
                canvas.DrawRect(rect, _stroke);
                break;
            }

            // POMPOMPURIN — Plush Ultra-Rounded Milk-White Pillow with Cocoa-Brown Outline & Buttercream Inner Rim
            case LcdCardFrameStyle.KawaiiPill:
            {
                float r = Math.Min(18f, Math.Min(rect.Width, rect.Height) * 0.24f);

                // Soft warm butter-caramel drop shadow
                _fill.Color = new SKColor(0x9E, 0x6B, 0x35, 52);
                canvas.DrawRoundRect(new SKRect(rect.Left, rect.Top + 2.2f, rect.Right, rect.Bottom + 2.5f), r, r, _fill);

                _fill.Color = fillCol;
                canvas.DrawRoundRect(rect, r, r, _fill);

                // Warm butter-yellow inner stitch trim
                var inner = new SKRect(rect.Left + 3.5f, rect.Top + 3.5f, rect.Right - 3.5f, rect.Bottom - 3.5f);
                _stroke.Color = new SKColor(0xFF, 0xDF, 0x6B, 175);
                _stroke.StrokeWidth = 1.6f;
                canvas.DrawRoundRect(inner, Math.Max(6f, r - 3.5f), Math.Max(6f, r - 3.5f), _stroke);

                // Signature Pompompurin cocoa-brown cartoon outline (#6E4226)
                _stroke.Color = borderCol.WithAlpha(245);
                _stroke.StrokeWidth = 2.2f;
                canvas.DrawRoundRect(rect, r, r, _stroke);

                // Cute tiny sparkle + blush dot tucked in bottom-right corner
                DrawFourPointSparkle(canvas, rect.Right - 9f, rect.Bottom - 9f, 3.0f, new SKColor(0xE8, 0xA8, 0x30, 220));
                _fill.Color = secCol.WithAlpha(200);
                canvas.DrawCircle(rect.Right - 15f, rect.Bottom - 9f, 1.5f, _fill);
                break;
            }

            // 8-BIT — Authentic NES/SNES RPG Double-Stepped Pixel Dialog Window (Zero Antialiasing)
            case LcdCardFrameStyle.PixelStep:
            {
                _fill.IsAntialias = false;
                _stroke.IsAntialias = false;

                float l = MathF.Round(rect.Left);
                float t = MathF.Round(rect.Top);
                float r = MathF.Round(rect.Right);
                float b = MathF.Round(rect.Bottom);
                float rw = r - l;
                float rh = b - t;

                // Dark pixel background interior
                _fill.Color = fillCol;
                canvas.DrawRect(l + 2f, t + 2f, rw - 4f, rh - 4f, _fill);

                // Outer crisp 2px pixel border (stepped 4px corners)
                _fill.Color = borderCol;
                canvas.DrawRect(l + 4f, t, rw - 8f, 2f, _fill);
                canvas.DrawRect(l + 4f, b - 2f, rw - 8f, 2f, _fill);
                canvas.DrawRect(l, t + 4f, 2f, rh - 8f, _fill);
                canvas.DrawRect(r - 2f, t + 4f, 2f, rh - 8f, _fill);

                // Stepped 2x2 golden corner pixels
                _fill.Color = accentCol;
                canvas.DrawRect(l + 2f, t + 2f, 2f, 2f, _fill);
                canvas.DrawRect(r - 4f, t + 2f, 2f, 2f, _fill);
                canvas.DrawRect(l + 2f, b - 4f, 2f, 2f, _fill);
                canvas.DrawRect(r - 4f, b - 4f, 2f, 2f, _fill);

                // Inner subtle pixel RPG highlight frame (1px inset)
                _fill.Color = secCol.WithAlpha(130);
                canvas.DrawRect(l + 6f, t + 4f, rw - 12f, 1f, _fill);
                canvas.DrawRect(l + 6f, b - 5f, rw - 12f, 1f, _fill);

                _fill.IsAntialias = true;
                _stroke.IsAntialias = true;
                break;
            }
        }
    }

    private void BuildChamferPath(SKRect rect, float cut)
    {
        _path.Reset();
        _path.MoveTo(rect.Left + cut, rect.Top);
        _path.LineTo(rect.Right, rect.Top);
        _path.LineTo(rect.Right, rect.Bottom - cut);
        _path.LineTo(rect.Right - cut, rect.Bottom);
        _path.LineTo(rect.Left, rect.Bottom);
        _path.LineTo(rect.Left, rect.Top + cut);
        _path.Close();
    }

    private void BuildNotchedPath(SKRect rect, float n)
    {
        _path.Reset();
        _path.MoveTo(rect.Left + n, rect.Top);
        _path.LineTo(rect.Right - n, rect.Top);
        _path.LineTo(rect.Right - n, rect.Top + n);
        _path.LineTo(rect.Right, rect.Top + n);
        _path.LineTo(rect.Right, rect.Bottom - n);
        _path.LineTo(rect.Right - n, rect.Bottom - n);
        _path.LineTo(rect.Right - n, rect.Bottom);
        _path.LineTo(rect.Left + n, rect.Bottom);
        _path.LineTo(rect.Left + n, rect.Bottom - n);
        _path.LineTo(rect.Left, rect.Bottom - n);
        _path.LineTo(rect.Left, rect.Top + n);
        _path.LineTo(rect.Left + n, rect.Top + n);
        _path.Close();
    }

    // CYBERPUNK — UNTOUCHED
    private void DrawOutrunSubtleBackdrop(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        float horizonY = h * 0.62f;
        _stroke.StrokeWidth = 1f;
        _stroke.Color = theme.CardBorder.WithAlpha(55);
        for (int i = 1; i <= 5; i++)
        {
            float t = i / 5f;
            float y = horizonY + t * t * (h - horizonY);
            canvas.DrawLine(0, y, w, y, _stroke);
        }

        float vpX = w * 0.5f;
        for (int i = -6; i <= 6; i++)
        {
            float bx = vpX + i * (w * 0.16f);
            canvas.DrawLine(vpX, horizonY, bx, h, _stroke);
        }

        _stroke.Color = theme.SecondaryAccent.WithAlpha(110);
        _stroke.StrokeWidth = 1.4f;
        canvas.DrawLine(0, horizonY, w, horizonY, _stroke);
    }

    // =========================================================================
    // REDESIGNED BACKDROPS (5 THEMES WITH SUBTLE, DISTINCTIVE ANIMATIONS)
    // =========================================================================
    private void DrawAncientRomeMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        float sec = (float)elapsed.TotalSeconds;

        // 1. Hercules-style black-figure amphora horizontal glossy bands (top & bottom)
        _fill.Color = new SKColor(0x14, 0x0C, 0x08, 225);
        canvas.DrawRect(0, 0, w, 12f, _fill);
        canvas.DrawRect(0, h - 12f, w, 12f, _fill);

        // Continuous Greek-key meander pattern along top & bottom amphora rims
        _stroke.Color = theme.PrimaryAccent.WithAlpha(215);
        _stroke.StrokeWidth = 1.3f;
        for (float x = 6f; x < w - 8f; x += 12f)
        {
            DrawGreekKeyUnit(canvas, x, 3f, 8f, 6f);
            DrawGreekKeyUnit(canvas, x, h - 9f, 8f, 6f);
        }

        // 2. Sculpted Ionic fluted columns with curly volute capitals on left & right margins
        DrawRomanColumn(canvas, 5f, h, theme.PrimaryAccent, theme.SecondaryAccent);
        DrawRomanColumn(canvas, w - 15f, h, theme.PrimaryAccent, theme.SecondaryAccent);

        // 3. Hercules curly Olympus clouds drifting gently across the terracotta sky
        float drift = MathF.Sin(sec * 0.9f) * 6f;
        DrawOlympusCloud(canvas, w * 0.24f + drift, h * 0.26f, 24f, new SKColor(0xFF, 0xE6, 0xB8, 42), theme.PrimaryAccent.WithAlpha(65));
        DrawOlympusCloud(canvas, w * 0.78f - drift, h * 0.68f, 22f, new SKColor(0xFF, 0xE6, 0xB8, 36), theme.PrimaryAccent.WithAlpha(55));

        // 4. Warm Olympic golden sunburst glow behind central arch
        byte glowAlpha = (byte)(26 + MathF.Sin(sec * 1.9f) * 10f);
        _fill.Color = theme.PrimaryAccent.WithAlpha(glowAlpha);
        canvas.DrawCircle(w * 0.5f, h * 0.42f, w * 0.36f, _fill);
    }

    private void DrawGreekKeyUnit(SKCanvas canvas, float x, float y, float w, float h)
    {
        _path.Reset();
        _path.MoveTo(x, y + h);
        _path.LineTo(x, y);
        _path.LineTo(x + w, y);
        _path.LineTo(x + w, y + h);
        _path.LineTo(x + w * 0.45f, y + h);
        _path.LineTo(x + w * 0.45f, y + h * 0.45f);
        _path.LineTo(x + w * 0.72f, y + h * 0.45f);
        canvas.DrawPath(_path, _stroke);
    }

    private void DrawIonicVolute(SKCanvas canvas, float cx, float cy, float r, SKColor gold)
    {
        _fill.Color = new SKColor(0x18, 0x10, 0x0C, 230);
        canvas.DrawCircle(cx, cy, r, _fill);
        _stroke.Color = gold;
        _stroke.StrokeWidth = 1.25f;
        canvas.DrawCircle(cx, cy, r, _stroke);
        canvas.DrawCircle(cx, cy, r * 0.48f, _stroke);
        _fill.Color = gold;
        canvas.DrawCircle(cx, cy, 1.0f, _fill);
    }

    private void DrawOlympusCloud(SKCanvas canvas, float cx, float cy, float scale, SKColor fill, SKColor stroke)
    {
        _fill.Color = fill;
        canvas.DrawCircle(cx - scale * 0.55f, cy + 2f, scale * 0.34f, _fill);
        canvas.DrawCircle(cx, cy - 2f, scale * 0.46f, _fill);
        canvas.DrawCircle(cx + scale * 0.55f, cy + 2f, scale * 0.32f, _fill);
        canvas.DrawRect(cx - scale * 0.55f, cy, scale * 1.1f, scale * 0.36f, _fill);

        // Signature Hercules curly spiral tail on both ends of the cloud
        _stroke.Color = stroke;
        _stroke.StrokeWidth = 1.4f;
        canvas.DrawCircle(cx - scale * 0.68f, cy + scale * 0.16f, scale * 0.16f, _stroke);
        canvas.DrawCircle(cx + scale * 0.68f, cy + scale * 0.16f, scale * 0.16f, _stroke);
    }

    private void DrawRomanColumn(SKCanvas canvas, float x, int h, SKColor gold, SKColor terracotta)
    {
        _fill.Color = new SKColor(0x2B, 0x1A, 0x12, 195);
        canvas.DrawRect(x, 16f, 10f, h - 32f, _fill);
        _stroke.Color = gold.WithAlpha(115);
        _stroke.StrokeWidth = 1f;
        canvas.DrawLine(x + 3f, 18f, x + 3f, h - 18f, _stroke);
        canvas.DrawLine(x + 7f, 18f, x + 7f, h - 18f, _stroke);

        // Ionic volute capital & base plinth
        _fill.Color = gold.WithAlpha(195);
        canvas.DrawRect(x - 2f, 13f, 14f, 4f, _fill);
        canvas.DrawRect(x - 2f, h - 17f, 14f, 4f, _fill);
        DrawIonicVolute(canvas, x - 1f, 16f, 2.5f, gold);
        DrawIonicVolute(canvas, x + 11f, 16f, 2.5f, gold);
        _fill.Color = terracotta.WithAlpha(165);
        canvas.DrawRect(x - 1f, 17f, 12f, 2f, _fill);
    }

    private void DrawBrassFiligreeCorner(SKCanvas canvas, float x, float y, float dirX, float dirY, SKColor brass)
    {
        // Outlaws-style hammered antique brass corner scroll + rivet
        _fill.Color = new SKColor(0x36, 0x1E, 0x08);
        canvas.DrawCircle(x, y, 2.6f, _fill);
        _fill.Color = brass;
        canvas.DrawCircle(x, y, 1.9f, _fill);
        _fill.Color = new SKColor(0xFF, 0xE6, 0x96);
        canvas.DrawCircle(x - 0.5f, y - 0.5f, 0.7f, _fill);

        _stroke.Color = brass.WithAlpha(210);
        _stroke.StrokeWidth = 1.1f;
        canvas.DrawLine(x + dirX * 2.5f, y, x + dirX * 8f, y, _stroke);
        canvas.DrawLine(x, y + dirY * 2.5f, x, y + dirY * 7f, _stroke);
    }

    private void DrawWesternSaloonMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        float sec = (float)elapsed.TotalSeconds;

        // 1. Outlaws weathered saloon planks with dark timber seams
        _stroke.Color = new SKColor(0x1C, 0x0E, 0x05, 175);
        _stroke.StrokeWidth = 1.7f;
        for (float y = 22f; y < h; y += 24f)
        {
            canvas.DrawLine(0, y, w, y, _stroke);
            _stroke.Color = new SKColor(0x88, 0x5A, 0x2F, 55);
            canvas.DrawLine(0, y + 1.5f, w, y + 1.5f, _stroke);
            _stroke.Color = new SKColor(0x1C, 0x0E, 0x05, 175);
        }

        // 2. Outlaws desert canyon mesa silhouette along bottom third
        float baseH = h;
        _path.Reset();
        _path.MoveTo(0, baseH);
        _path.LineTo(0, baseH - 24f);
        _path.LineTo(w * 0.14f, baseH - 24f);
        _path.LineTo(w * 0.20f, baseH - 46f);
        _path.LineTo(w * 0.36f, baseH - 46f);
        _path.LineTo(w * 0.42f, baseH - 20f);
        _path.LineTo(w * 0.64f, baseH - 20f);
        _path.LineTo(w * 0.72f, baseH - 40f);
        _path.LineTo(w * 0.88f, baseH - 40f);
        _path.LineTo(w * 0.94f, baseH - 22f);
        _path.LineTo(w, baseH - 22f);
        _path.LineTo(w, baseH);
        _path.Close();
        _fill.Color = new SKColor(0x1E, 0x0F, 0x06, 160);
        canvas.DrawPath(_path, _fill);

        // 3. Outlaws embossed brass trim strip across top & bottom margins
        _fill.Color = new SKColor(0xB8, 0x8A, 0x32, 165);
        canvas.DrawRect(0, 0, w, 3.5f, _fill);
        canvas.DrawRect(0, h - 3.5f, w, 3.5f, _fill);

        // 4. Subtle animated drifting golden canyon dust motes blowing left-to-right
        _fill.Color = new SKColor(0xF6, 0xD8, 0x98, 125);
        for (int i = 0; i < 16; i++)
        {
            float speed = 18f + (i % 4) * 7f;
            float dx = ((i * 39f + sec * speed) % (w + 16f)) - 8f;
            float dy = ((i * 29f + 16f) % (h - 24f)) + 12f + MathF.Sin(sec * 1.9f + i) * 3.5f;
            canvas.DrawCircle(dx, dy, 1.4f + (i % 2) * 0.8f, _fill);
        }

        // 5. Outlaws-style weathered bullet holes embedded in the saloon planks
        DrawSaloonPlankBulletHole(canvas, w * 0.08f, h * 0.56f, 2.8f, 0.4f);
        DrawSaloonPlankBulletHole(canvas, w * 0.92f, h * 0.49f, 2.6f, 2.1f);
    }

    private void DrawSaloonPlankBulletHole(SKCanvas canvas, float cx, float cy, float r, float angleOffset)
    {
        _stroke.Color = new SKColor(0x16, 0x0A, 0x04, 210);
        _stroke.StrokeWidth = 1.0f;
        for (int i = 0; i < 5; i++)
        {
            float a = angleOffset + i * (MathF.PI * 2f / 5f);
            canvas.DrawLine(
                cx + MathF.Cos(a) * r,
                cy + MathF.Sin(a) * r,
                cx + MathF.Cos(a) * (r * 2.1f),
                cy + MathF.Sin(a) * (r * 2.1f),
                _stroke);
        }
        _fill.Color = new SKColor(0x52, 0x2C, 0x10, 215);
        canvas.DrawCircle(cx, cy, r * 1.3f, _fill);
        _fill.Color = new SKColor(0x0E, 0x06, 0x02, 245);
        canvas.DrawCircle(cx, cy, r * 0.88f, _fill);
    }

    private void DrawComicHalftoneMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        float sec = (float)elapsed.TotalSeconds;

        // 1. Classic Vintage American Comic Book CMYK Ben-Day halftone dots on aged newsprint paper
        _fill.Color = new SKColor(0xFF, 0x3B, 0x4E, 52);
        for (int y = 4; y < h; y += 9)
        {
            int xOffset = ((y / 9) % 2) * 4;
            for (int x = 4 + xOffset; x < w; x += 9)
                canvas.DrawCircle(x, y, 1.85f, _fill);
        }

        // Secondary cyan halftone strip along bottom half for authentic 4-color newsprint offset
        _fill.Color = new SKColor(0x00, 0x96, 0xF0, 42);
        for (int y = h / 2; y < h; y += 9)
        {
            for (int x = 7; x < w; x += 9)
                canvas.DrawCircle(x, y, 1.5f, _fill);
        }

        // 2. Dramatic black-ink radial action speed lines pulsing subtly from center
        float cx = w * 0.5f;
        float cy = h * 0.5f;
        float pulse = MathF.Sin(sec * 3.0f) * 5f;
        _stroke.Color = new SKColor(0x0B, 0x0B, 0x10, 46);
        _stroke.StrokeWidth = 2.0f;
        for (int i = 0; i < 18; i++)
        {
            float a = (i * 20f) * MathF.PI / 180f;
            float rIn = 86f + (i % 2) * 14f + pulse;
            float rOut = MathF.Max(w, h);
            canvas.DrawLine(cx + MathF.Cos(a) * rIn, cy + MathF.Sin(a) * rIn,
                            cx + MathF.Cos(a) * rOut, cy + MathF.Sin(a) * rOut, _stroke);
        }

        // 3. Vintage comic gutter border + pop starburst flare in corner
        DrawComicStarburst(canvas, w - 18f, 18f, 22f + pulse * 0.35f, new SKColor(0xFF, 0x2E, 0x3B, 140));
    }

    private void DrawPompompurinMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        float sec = (float)elapsed.TotalSeconds;

        // 1. Iconic Pompompurin horizontal butter-yellow & milk-white stripes wallpaper (matches reference!)
        _fill.Color = new SKColor(0xFF, 0xFE, 0xF7, 215);
        for (int y = 0; y < h; y += 22)
        {
            canvas.DrawRect(0, y, w, 10f, _fill);
        }

        // 2. Fluffy milk-white cloud scallops along the bottom edge
        _fill.Color = new SKColor(0xFF, 0xFE, 0xFA, 235);
        for (float cx = 14f; cx < w + 20f; cx += 32f)
            canvas.DrawCircle(cx, h - 1f, 20f, _fill);

        // 3. Gently bobbing caramel sparkles & rosy blush dots
        for (int i = 0; i < 10; i++)
        {
            float sx = ((i * 61 + 18) % Math.Max(20, w - 24)) + 12f;
            float sy = ((i * 41 + 14) % Math.Max(20, h - 24)) + 12f + MathF.Sin(sec * 2.2f + i) * 3f;
            if (i % 2 == 0)
            {
                float sr = 4.4f + MathF.Sin(sec * 3f + i) * 0.8f;
                DrawFourPointSparkle(canvas, sx, sy, sr, new SKColor(0xE0, 0x95, 0x28, 175));
            }
            else
            {
                _fill.Color = theme.SecondaryAccent.WithAlpha(155);
                canvas.DrawCircle(sx, sy, 2.8f, _fill);
            }
        }
    }

    private void DrawRetro8BitGridMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        _fill.IsAntialias = false;
        _stroke.IsAntialias = false;

        int tick = ((int)(elapsed.TotalSeconds * 2.4)) & 1;

        // 1. Crisp 16x16 arcade pixel grid + subtle 2px CRT scanlines
        _stroke.Color = theme.CardBorder.WithAlpha(52);
        _stroke.StrokeWidth = 1f;
        for (int x = 0; x < w; x += 16)
            canvas.DrawLine(x, 0, x, h, _stroke);
        for (int y = 0; y < h; y += 16)
            canvas.DrawLine(0, y, w, y, _stroke);

        _fill.Color = new SKColor(0x04, 0x03, 0x0C, 55);
        for (int y = 0; y < h; y += 4)
            canvas.DrawRect(0, y, w, 2f, _fill);

        // 2. Stepped 8-bit pixel hill / castle blocks horizon silhouette
        int[] blockHeights = [24, 32, 40, 32, 24, 16, 24, 40, 48, 40, 24, 16, 24, 32, 40, 32, 24, 32, 40, 24];
        int bw = Math.Max(8, w / blockHeights.Length);
        for (int i = 0; i < blockHeights.Length; i++)
        {
            int bh = blockHeights[i];
            int bx = i * bw;
            int by = h - 16 - bh;
            _fill.Color = new SKColor(0x2B, 0x22, 0x66, 170);
            canvas.DrawRect(bx, by, bw, bh, _fill);
            _fill.Color = theme.CardBorder.WithAlpha(95);
            canvas.DrawRect(bx, by, bw, 2f, _fill);
        }

        // 3. Classic 8-bit checkered arcade floor strip at bottom
        int floorY = h - 16;
        for (int y = floorY; y < h; y += 8)
        {
            for (int x = 0; x < w; x += 8)
            {
                bool even = (((x / 8) + (y / 8)) & 1) == 0;
                _fill.Color = even
                    ? theme.SecondaryAccent.WithAlpha(110)
                    : theme.CardBorder.WithAlpha(72);
                canvas.DrawRect(x, y, 8f, 8f, _fill);
            }
        }

        // 4. 2-frame twinkling pixel cross-stars in upper sky
        for (int i = 0; i < 14; i++)
        {
            int sx = ((i * 53 + 14) % Math.Max(16, w - 16)) & ~1;
            int sy = ((i * 31 + 10) % Math.Max(16, h - 40)) & ~1;
            bool bright = ((i + tick) & 1) == 0;
            _fill.Color = bright ? theme.PrimaryAccent.WithAlpha(220) : theme.CardBorder.WithAlpha(135);
            canvas.DrawRect(sx, sy, 2f, 2f, _fill);
            if (bright)
            {
                canvas.DrawRect(sx - 2f, sy, 2f, 2f, _fill);
                canvas.DrawRect(sx + 2f, sy, 2f, 2f, _fill);
                canvas.DrawRect(sx, sy - 2f, 2f, 2f, _fill);
                canvas.DrawRect(sx, sy + 2f, 2f, 2f, _fill);
            }
        }

        _fill.IsAntialias = true;
        _stroke.IsAntialias = true;
    }

    private void DrawFourPointSparkle(SKCanvas canvas, float cx, float cy, float r, SKColor color)
    {
        _path.Reset();
        _path.MoveTo(cx, cy - r);
        _path.LineTo(cx + r * 0.3f, cy - r * 0.3f);
        _path.LineTo(cx + r, cy);
        _path.LineTo(cx + r * 0.3f, cy + r * 0.3f);
        _path.LineTo(cx, cy + r);
        _path.LineTo(cx - r * 0.3f, cy + r * 0.3f);
        _path.LineTo(cx - r, cy);
        _path.LineTo(cx - r * 0.3f, cy - r * 0.3f);
        _path.Close();
        _fill.Color = color;
        canvas.DrawPath(_path, _fill);
    }

    private void DrawComicStarburst(SKCanvas canvas, float cx, float cy, float outerR, SKColor color)
    {
        float innerR = outerR * 0.52f;
        _path.Reset();
        for (int i = 0; i < 16; i++)
        {
            float r = i % 2 == 0 ? outerR : innerR;
            float a = (i * 22.5f) * MathF.PI / 180f;
            float px = cx + MathF.Cos(a) * r;
            float py = cy + MathF.Sin(a) * r;
            if (i == 0) _path.MoveTo(px, py);
            else _path.LineTo(px, py);
        }
        _path.Close();
        _fill.Color = color;
        canvas.DrawPath(_path, _fill);
    }

    private void DrawSheriffStar(SKCanvas canvas, float cx, float cy, float outerR, SKColor color)
    {
        float innerR = outerR * 0.48f;
        _path.Reset();
        for (int i = 0; i < 12; i++)
        {
            float r = i % 2 == 0 ? outerR : innerR;
            float a = (i * 30f - 90f) * MathF.PI / 180f;
            float px = cx + MathF.Cos(a) * r;
            float py = cy + MathF.Sin(a) * r;
            if (i == 0) _path.MoveTo(px, py);
            else _path.LineTo(px, py);
        }
        _path.Close();
        _stroke.Color = color;
        _stroke.StrokeWidth = 1.6f;
        canvas.DrawPath(_path, _stroke);
    }

    public void Dispose()
    {
        _fill.Dispose();
        _stroke.Dispose();
        _path.Dispose();
        _monoTypeface.Dispose();
    }
}
