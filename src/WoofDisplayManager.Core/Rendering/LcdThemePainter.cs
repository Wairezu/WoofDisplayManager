using SkiaSharp;

namespace WoofDisplayManager.Core.Rendering;

/// <summary>
/// Procedural, zero-asset, low-CPU SkiaSharp vector painter for all 13 unified WoofDisplayHub themes:
/// renders distinct theme backdrops, iconic motifs, and card frames across Gaming Stats, Music,
/// Ambient Weather, and Screen Cast status views.
/// </summary>
internal sealed class LcdThemePainter : IDisposable
{
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPath _path = new();
    private readonly SKTypeface _monoTypeface;
    private readonly SKFont _matrixFont;

    private static readonly string[] MatrixGlyphs =
    [
        "0", "1", "A", "C", "E", "F", "7", "9", "X", "Z", "K", "M", "V", "4", "8", "W"
    ];

    public LcdThemePainter()
    {
        _monoTypeface = SKTypeface.FromFamilyName("Consolas", SKFontStyle.Bold)
            ?? SKTypeface.FromFamilyName("Courier New", SKFontStyle.Bold)
            ?? SKTypeface.Default;
        _matrixFont = new SKFont(_monoTypeface, 9.5f) { Edging = SKFontEdging.Antialias };
    }

    public SKTypeface MonoTypeface => _monoTypeface;

    /// <summary>
    /// Draws the procedural theme background for the active <see cref="LcdThemeDescriptor"/>.
    /// Returns true if the backdrop has lightweight animation (e.g. Matrix rain, Cybersecurity radar).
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
            case LcdBackdropMotif.Clean:
                return false;

            case LcdBackdropMotif.OutrunSynthwave:
                DrawOutrunSubtleBackdrop(canvas, w, h, theme, elapsed);
                return false;

            case LcdBackdropMotif.MatrixRain:
                DrawMatrixRain(canvas, w, h, theme, elapsed);
                return true;

            case LcdBackdropMotif.AncientRome:
                DrawAncientRomeMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.WesternSaloon:
                DrawWesternSaloonMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.LovecraftAbyss:
                DrawLovecraftMotif(canvas, w, h, theme, elapsed);
                return false;

            case LcdBackdropMotif.ComicHalftone:
                DrawComicHalftoneMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.GothamNoir:
                DrawGothamBeamsMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.MarvelHud:
                DrawMarvelHudMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.PompompurinKawaii:
                DrawPompompurinMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.ZeldaHyrule:
                DrawZeldaHyruleMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.Retro8BitGrid:
                DrawRetro8BitGridMotif(canvas, w, h, theme);
                return false;

            case LcdBackdropMotif.CybersecuritySoc:
                DrawCybersecuritySocMotif(canvas, w, h, theme, elapsed);
                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// Draws a theme-styled card container (supports Rounded, Chamfered, Notched, DoubleRule,
    /// PixelStep, ComicBold, BracketTech, KawaiiPill, and ArcHud).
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
            case LcdCardFrameStyle.Rounded:
            case LcdCardFrameStyle.KawaiiPill:
            {
                float r = theme.CornerRadius;
                _fill.Color = fillCol;
                canvas.DrawRoundRect(rect, r, r, _fill);

                _stroke.Color = borderCol.WithAlpha(210);
                _stroke.StrokeWidth = theme.BorderWidth;
                canvas.DrawRoundRect(rect, r, r, _stroke);

                if (theme.FrameStyle == LcdCardFrameStyle.KawaiiPill)
                {
                    // Cute inner dashed/soft cream highlight + tiny corner sparkle
                    var inner = new SKRect(rect.Left + 3f, rect.Top + 3f, rect.Right - 3f, rect.Bottom - 3f);
                    _stroke.Color = accentCol.WithAlpha(75);
                    _stroke.StrokeWidth = 1f;
                    canvas.DrawRoundRect(inner, Math.Max(4f, r - 3f), Math.Max(4f, r - 3f), _stroke);
                    DrawFourPointSparkle(canvas, rect.Right - 10f, rect.Top + 10f, 3.2f, accentCol.WithAlpha(185));
                }
                break;
            }

            case LcdCardFrameStyle.Chamfered:
            {
                float cut = 7f;
                BuildChamferPath(rect, cut);
                _fill.Color = fillCol;
                canvas.DrawPath(_path, _fill);

                _stroke.Color = borderCol.WithAlpha(210);
                _stroke.StrokeWidth = theme.BorderWidth;
                canvas.DrawPath(_path, _stroke);

                // Accent diagonal ticks on top-left and bottom-right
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

            case LcdCardFrameStyle.DoubleRule:
            {
                _fill.Color = fillCol;
                canvas.DrawRect(rect, _fill);

                _stroke.Color = borderCol.WithAlpha(220);
                _stroke.StrokeWidth = theme.BorderWidth;
                canvas.DrawRect(rect, _stroke);

                var inner = new SKRect(rect.Left + 3.5f, rect.Top + 3.5f, rect.Right - 3.5f, rect.Bottom - 3.5f);
                _stroke.Color = secCol.WithAlpha(135);
                _stroke.StrokeWidth = 0.9f;
                canvas.DrawRect(inner, _stroke);

                // Classical / runic corner accent squares
                _fill.Color = accentCol.WithAlpha(235);
                const float sq = 3.5f;
                canvas.DrawRect(rect.Left - 0.5f, rect.Top - 0.5f, sq, sq, _fill);
                canvas.DrawRect(rect.Right - sq + 0.5f, rect.Top - 0.5f, sq, sq, _fill);
                canvas.DrawRect(rect.Left - 0.5f, rect.Bottom - sq + 0.5f, sq, sq, _fill);
                canvas.DrawRect(rect.Right - sq + 0.5f, rect.Bottom - sq + 0.5f, sq, sq, _fill);
                break;
            }

            case LcdCardFrameStyle.Notched:
            {
                // Western saloon poster concave/stepped notched corners
                float n = 5f;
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

                _fill.Color = fillCol;
                canvas.DrawPath(_path, _fill);

                _stroke.Color = borderCol.WithAlpha(225);
                _stroke.StrokeWidth = theme.BorderWidth;
                canvas.DrawPath(_path, _stroke);

                // Brass corner rivets
                _fill.Color = accentCol;
                canvas.DrawCircle(rect.Left + n + 3f, rect.Top + n + 3f, 1.5f, _fill);
                canvas.DrawCircle(rect.Right - n - 3f, rect.Top + n + 3f, 1.5f, _fill);
                break;
            }

            case LcdCardFrameStyle.ComicBold:
            {
                // Offset pop shadow + thick dark ink border + vivid accent inner rim
                _fill.Color = new SKColor(0x04, 0x05, 0x0A, 220);
                canvas.DrawRect(rect.Left + 2.5f, rect.Top + 2.5f, rect.Width, rect.Height, _fill);

                _fill.Color = fillCol;
                canvas.DrawRect(rect, _fill);

                _stroke.Color = accentCol.WithAlpha(220);
                _stroke.StrokeWidth = 1.6f;
                canvas.DrawRect(rect.Left + 2f, rect.Top + 2f, rect.Width - 4f, rect.Height - 4f, _stroke);

                _stroke.Color = borderCol;
                _stroke.StrokeWidth = 2.6f;
                canvas.DrawRect(rect, _stroke);
                break;
            }

            case LcdCardFrameStyle.PixelStep:
            {
                // Sharp 8-Bit retro stepped pixel borders (zero anti-aliased rounding)
                _fill.IsAntialias = false;
                _stroke.IsAntialias = false;

                _fill.Color = fillCol;
                canvas.DrawRect(rect.Left + 2f, rect.Top + 2f, rect.Width - 4f, rect.Height - 4f, _fill);

                _fill.Color = borderCol;
                // Top & bottom horizontal pixel bars
                canvas.DrawRect(rect.Left + 4f, rect.Top, rect.Width - 8f, 2f, _fill);
                canvas.DrawRect(rect.Left + 4f, rect.Bottom - 2f, rect.Width - 8f, 2f, _fill);
                // Left & right vertical pixel bars
                canvas.DrawRect(rect.Left, rect.Top + 4f, 2f, rect.Height - 8f, _fill);
                canvas.DrawRect(rect.Right - 2f, rect.Top + 4f, 2f, rect.Height - 8f, _fill);
                // Stepped 2x2 pixel corners
                _fill.Color = accentCol;
                canvas.DrawRect(rect.Left + 2f, rect.Top + 2f, 2f, 2f, _fill);
                canvas.DrawRect(rect.Right - 4f, rect.Top + 2f, 2f, 2f, _fill);
                canvas.DrawRect(rect.Left + 2f, rect.Bottom - 4f, 2f, 2f, _fill);
                canvas.DrawRect(rect.Right - 4f, rect.Bottom - 4f, 2f, 2f, _fill);

                _fill.IsAntialias = true;
                _stroke.IsAntialias = true;
                break;
            }

            case LcdCardFrameStyle.BracketTech:
            {
                _fill.Color = fillCol;
                canvas.DrawRect(rect, _fill);

                _stroke.Color = borderCol.WithAlpha(120);
                _stroke.StrokeWidth = 1f;
                canvas.DrawRect(rect, _stroke);

                // Crisp tech L-brackets in all 4 corners
                float b = 9f;
                _stroke.Color = accentCol.WithAlpha(240);
                _stroke.StrokeWidth = 1.9f;
                canvas.DrawLine(rect.Left, rect.Top + b, rect.Left, rect.Top, _stroke);
                canvas.DrawLine(rect.Left, rect.Top, rect.Left + b, rect.Top, _stroke);

                canvas.DrawLine(rect.Right - b, rect.Top, rect.Right, rect.Top, _stroke);
                canvas.DrawLine(rect.Right, rect.Top, rect.Right, rect.Top + b, _stroke);

                canvas.DrawLine(rect.Left, rect.Bottom - b, rect.Left, rect.Bottom, _stroke);
                canvas.DrawLine(rect.Left, rect.Bottom, rect.Left + b, rect.Bottom, _stroke);

                canvas.DrawLine(rect.Right - b, rect.Bottom, rect.Right, rect.Bottom, _stroke);
                canvas.DrawLine(rect.Right, rect.Bottom, rect.Right, rect.Bottom - b, _stroke);
                break;
            }

            case LcdCardFrameStyle.ArcHud:
            {
                float r = 6f;
                _fill.Color = fillCol;
                canvas.DrawRoundRect(rect, r, r, _fill);

                _stroke.Color = borderCol.WithAlpha(200);
                _stroke.StrokeWidth = 1.3f;
                canvas.DrawRoundRect(rect, r, r, _stroke);

                // High-tech top gold visor bar + holographic cyan corner ticks
                _fill.Color = secCol.WithAlpha(235);
                canvas.DrawRect(rect.Left + 14f, rect.Top, rect.Width - 28f, 2.2f, _fill);

                _stroke.Color = accentCol.WithAlpha(220);
                _stroke.StrokeWidth = 1.5f;
                canvas.DrawLine(rect.Left + 4f, rect.Bottom - 2f, rect.Left + 18f, rect.Bottom - 2f, _stroke);
                canvas.DrawLine(rect.Right - 18f, rect.Bottom - 2f, rect.Right - 4f, rect.Bottom - 2f, _stroke);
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

    private void DrawMatrixRain(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        float sec = (float)elapsed.TotalSeconds;
        int colStep = 14;
        int cols = (w / colStep) + 1;

        for (int c = 0; c < cols; c++)
        {
            float x = 4f + c * colStep;
            float speed = 34f + ((c * 19) % 42);
            float offset = (c * 53) % Math.Max(1, h);
            float headY = (offset + sec * speed) % (h + 70f) - 20f;

            for (int row = 0; row < 6; row++)
            {
                float gy = headY - row * 12f;
                if (gy < -10f || gy > h + 10f)
                    continue;

                byte alpha = row == 0 ? (byte)150 : (byte)Math.Max(18, 110 - row * 18);
                _fill.Color = row == 0
                    ? new SKColor(0xD8, 0xFF, 0xE2, alpha)
                    : theme.PrimaryAccent.WithAlpha(alpha);

                int glyphIdx = (c * 7 + row * 3 + (int)(sec * 4f)) & 0x0F;
                canvas.DrawText(MatrixGlyphs[glyphIdx], x, gy, SKTextAlign.Left, _matrixFont, _fill);
            }
        }

        // Subtle CRT scanlines
        _fill.Color = new SKColor(0, 0, 0, 32);
        for (int y = 0; y < h; y += 3)
            canvas.DrawRect(0, y, w, 1f, _fill);
    }

    private void DrawAncientRomeMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Subtle vertical marble column fluting
        _stroke.Color = theme.PrimaryAccent.WithAlpha(22);
        _stroke.StrokeWidth = 1.5f;
        for (float x = 12f; x < w; x += 24f)
            canvas.DrawLine(x, 8f, x, h - 8f, _stroke);

        // Imperial purple-gold top & bottom frieze trim
        _fill.Color = theme.SecondaryAccent.WithAlpha(120);
        canvas.DrawRect(0, 0, w, 3f, _fill);
        canvas.DrawRect(0, h - 3f, w, 3f, _fill);

        _stroke.Color = theme.PrimaryAccent.WithAlpha(90);
        _stroke.StrokeWidth = 1f;
        for (float x = 6f; x < w - 10f; x += 16f)
        {
            canvas.DrawRect(x, 4f, 8f, 3f, _stroke);
            canvas.DrawRect(x, h - 7f, 8f, 3f, _stroke);
        }
    }

    private void DrawWesternSaloonMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Horizontal dark wood plank seams
        _stroke.Color = new SKColor(0x0D, 0x08, 0x05, 110);
        _stroke.StrokeWidth = 1.2f;
        for (float y = 26f; y < h; y += 28f)
            canvas.DrawLine(0, y, w, y, _stroke);

        // Subtle vector 6-point sheriff star emblem watermark in center
        DrawSheriffStar(canvas, w * 0.5f, h * 0.5f, 38f, theme.PrimaryAccent.WithAlpha(28));
    }

    private void DrawLovecraftMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        // Arcane concentric geometric circles + undulating abyssal mist
        float cx = w * 0.5f;
        float cy = h * 0.5f;
        _stroke.Color = theme.PrimaryAccent.WithAlpha(28);
        _stroke.StrokeWidth = 1f;
        canvas.DrawCircle(cx, cy, 46f, _stroke);
        canvas.DrawCircle(cx, cy, 74f, _stroke);
        canvas.DrawCircle(cx, cy, 102f, _stroke);

        // Runic octagonal star lines
        _stroke.Color = theme.SecondaryAccent.WithAlpha(32);
        for (int i = 0; i < 8; i++)
        {
            float rad = i * MathF.PI / 4f;
            canvas.DrawLine(cx + MathF.Cos(rad) * 32f, cy + MathF.Sin(rad) * 32f,
                            cx + MathF.Cos(rad) * 112f, cy + MathF.Sin(rad) * 112f, _stroke);
        }

        // Abyssal mist ribbons near bottom
        float drift = MathF.Sin((float)elapsed.TotalSeconds * 0.5f) * 8f;
        _fill.Color = theme.PrimaryAccent.WithAlpha(18);
        canvas.DrawOval(cx + drift, h - 18f, w * 0.55f, 22f, _fill);
    }

    private void DrawComicHalftoneMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Pop comic halftone dot pattern
        _fill.Color = theme.SecondaryAccent.WithAlpha(34);
        for (int y = 6; y < h; y += 12)
        {
            int xOffset = ((y / 12) % 2) * 6;
            for (int x = 6 + xOffset; x < w; x += 12)
            {
                canvas.DrawCircle(x, y, 2.1f, _fill);
            }
        }

        // Bold comic speed-line diagonal accent in upper corner
        _stroke.Color = theme.PrimaryAccent.WithAlpha(38);
        _stroke.StrokeWidth = 2f;
        for (int i = 0; i < 5; i++)
            canvas.DrawLine(0, 18f + i * 16f, 44f + i * 14f, 0, _stroke);
    }

    private void DrawGothamBeamsMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Dramatic diagonal Gotham searchlight cones
        _path.Reset();
        _path.MoveTo(w * 0.15f, h);
        _path.LineTo(w * 0.58f, 0);
        _path.LineTo(w * 0.78f, 0);
        _path.LineTo(w * 0.28f, h);
        _path.Close();
        _fill.Color = theme.PrimaryAccent.WithAlpha(20);
        canvas.DrawPath(_path, _fill);

        _path.Reset();
        _path.MoveTo(w * 0.85f, h);
        _path.LineTo(w * 0.34f, 0);
        _path.LineTo(w * 0.48f, 0);
        _path.LineTo(w * 0.94f, h);
        _path.Close();
        _fill.Color = theme.SecondaryAccent.WithAlpha(18);
        canvas.DrawPath(_path, _fill);
    }

    private void DrawMarvelHudMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Concentric holographic visor HUD arcs & targeting reticles
        float cx = w * 0.5f;
        float cy = h * 0.5f;
        _stroke.Color = theme.PrimaryAccent.WithAlpha(34);
        _stroke.StrokeWidth = 1.2f;
        canvas.DrawArc(new SKRect(cx - 58f, cy - 58f, cx + 58f, cy + 58f), -35f, 120f, false, _stroke);
        canvas.DrawArc(new SKRect(cx - 58f, cy - 58f, cx + 58f, cy + 58f), 145f, 120f, false, _stroke);

        _stroke.Color = theme.SecondaryAccent.WithAlpha(28);
        canvas.DrawArc(new SKRect(cx - 92f, cy - 92f, cx + 92f, cy + 92f), 20f, 95f, false, _stroke);
        canvas.DrawArc(new SKRect(cx - 92f, cy - 92f, cx + 92f, cy + 92f), 200f, 95f, false, _stroke);
    }

    private void DrawPompompurinMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Soft warm polka/sparkle kawaii accents
        _fill.Color = theme.PrimaryAccent.WithAlpha(26);
        for (int i = 0; i < 10; i++)
        {
            float sx = ((i * 67 + 22) % (w - 24)) + 12f;
            float sy = ((i * 43 + 18) % (h - 24)) + 12f;
            if (i % 2 == 0)
                DrawFourPointSparkle(canvas, sx, sy, 4.5f, theme.PrimaryAccent.WithAlpha(48));
            else
                canvas.DrawCircle(sx, sy, 3.2f, _fill);
        }
    }

    private void DrawZeldaHyruleMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        // Subtle golden diamond lattice
        _stroke.Color = theme.PrimaryAccent.WithAlpha(20);
        _stroke.StrokeWidth = 1f;
        for (float x = -h; x < w + h; x += 36f)
        {
            canvas.DrawLine(x, 0, x + h, h, _stroke);
            canvas.DrawLine(x + h, 0, x, h, _stroke);
        }

        // Crisp golden 3-triangle geometric crest watermark in center
        float cx = w * 0.5f;
        float cy = h * 0.5f;
        float s = 22f;
        DrawEquilateralTriangle(canvas, cx, cy - s * 0.55f, s, theme.PrimaryAccent.WithAlpha(34));
        DrawEquilateralTriangle(canvas, cx - s * 0.52f, cy + s * 0.38f, s, theme.PrimaryAccent.WithAlpha(34));
        DrawEquilateralTriangle(canvas, cx + s * 0.52f, cy + s * 0.38f, s, theme.PrimaryAccent.WithAlpha(34));
    }

    private void DrawRetro8BitGridMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme)
    {
        _stroke.IsAntialias = false;
        _stroke.Color = theme.CardBorder.WithAlpha(26);
        _stroke.StrokeWidth = 1f;
        for (int x = 0; x < w; x += 16)
            canvas.DrawLine(x, 0, x, h, _stroke);
        for (int y = 0; y < h; y += 16)
            canvas.DrawLine(0, y, w, y, _stroke);
        _stroke.IsAntialias = true;
    }

    private void DrawCybersecuritySocMotif(SKCanvas canvas, int w, int h, LcdThemeDescriptor theme, TimeSpan elapsed)
    {
        // Subtle hexagonal / grid lattice + SOC radar rings
        _stroke.Color = theme.SecondaryAccent.WithAlpha(24);
        _stroke.StrokeWidth = 0.9f;
        for (float x = 0; x < w; x += 28f)
            canvas.DrawLine(x, 0, x, h, _stroke);
        for (float y = 0; y < h; y += 28f)
            canvas.DrawLine(0, y, w, y, _stroke);

        float cx = w * 0.5f;
        float cy = h * 0.5f;
        _stroke.Color = theme.PrimaryAccent.WithAlpha(34);
        _stroke.StrokeWidth = 1f;
        canvas.DrawCircle(cx, cy, 42f, _stroke);
        canvas.DrawCircle(cx, cy, 80f, _stroke);

        float sweepAngle = (float)((elapsed.TotalSeconds * 45.0) % 360.0);
        _stroke.Color = theme.PrimaryAccent.WithAlpha(65);
        _stroke.StrokeWidth = 1.6f;
        float rad = sweepAngle * MathF.PI / 180f;
        canvas.DrawLine(cx, cy, cx + MathF.Cos(rad) * 84f, cy + MathF.Sin(rad) * 84f, _stroke);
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
        _stroke.StrokeWidth = 1.5f;
        canvas.DrawPath(_path, _stroke);
    }

    private void DrawEquilateralTriangle(SKCanvas canvas, float cx, float cy, float size, SKColor color)
    {
        float h = size * 0.866f;
        _path.Reset();
        _path.MoveTo(cx, cy - h * 0.55f);
        _path.LineTo(cx + size * 0.5f, cy + h * 0.45f);
        _path.LineTo(cx - size * 0.5f, cy + h * 0.45f);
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
        _matrixFont.Dispose();
        _monoTypeface.Dispose();
    }
}
