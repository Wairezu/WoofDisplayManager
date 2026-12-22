using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// Structural gauge painter implementing 7 visually and geometrically distinct thermal gauges
/// (distinguishable even in grayscale — not mere color swaps). Clean and Cyberpunk remain unchanged.
/// Reuses internal SKPaint/SKPath instances for zero per-frame heap churn.
/// </summary>
public sealed class WoofGaugePainter : IGaugePainter, IDisposable
{
    private readonly WoofThemeIconPainter? _iconPainter;
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPath _path = new();

    public WoofGaugePainter(WoofThemeIconPainter? iconPainter = null)
    {
        _iconPainter = iconPainter;
    }

    public void DrawThermalGauge(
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
        bool allowDecorativeAnimation)
    {
        string displayLabel = tokens.Typography.UppercaseLabels ? label.ToUpperInvariant() : label;
        float clampedLoad = Math.Clamp(loadPercent, 0f, 100f);
        float fraction = clampedLoad / 100f;

        bool hasCustomIcons = _iconPainter is not null && WoofThemeIconPainter.HasCustomIconSet(tokens.Style);
        bool isComic = tokens.Style == LcdThemeStyle.ComicBook;
        float labelX = cardRect.Left + 10f;
        float topRowY = tokens.Style == LcdThemeStyle.AncientRome
            ? cardRect.Top + 21f
            : (isComic ? cardRect.Top + 15.5f : cardRect.Top + 16f);

        if (hasCustomIcons)
        {
            var iconKind = label.Equals("GPU", StringComparison.OrdinalIgnoreCase) ? HudIconKind.Gpu : HudIconKind.Cpu;
            _iconPainter!.DrawHudIcon(canvas, cardRect.Left + 15f, topRowY - 3.5f, 11f, iconKind, tokens);
            labelX = cardRect.Left + 24f;
        }

        // Top row: label top-left, usage % top-right (in Comics, pure black ink inside the yellow caption strip)
        textPaint.Color = isComic
            ? new SKColor(0x0B, 0x0B, 0x10)
            : (tokens.SegmentedArcs ? tokens.SecondaryAccent : tokens.TextMuted);
        canvas.DrawText(displayLabel, labelX, topRowY, SKTextAlign.Left, fontLabel, textPaint);

        textPaint.Color = isComic ? new SKColor(0xD6, 0x1A, 0x24) : tokens.PrimaryAccent;
        canvas.DrawText($"{clampedLoad:0}%", cardRect.Right - 10f, topRowY, SKTextAlign.Right, fontLabel, textPaint);

        float cx = cardRect.MidX;
        float cy = cardRect.Top + cardRect.Height * (isComic ? 0.69f : 0.655f);
        float clampedRadius = Math.Min(radius, Math.Min(cardRect.Width * 0.5f - strokeWidth - 5f, cy - cardRect.Top - (isComic ? 24f : 21f)));
        var arcRect = new SKRect(cx - clampedRadius, cy - clampedRadius, cx + clampedRadius, cy + clampedRadius);

        switch (tokens.GaugeStyle)
        {
            case ThemeGaugeStyle.CyberpunkSegmentedNeon:
                DrawCyberpunkSegmentedNeonGauge(canvas, cardRect, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.SpqrLaurelArch:
                DrawSpqrLaurelArchGauge(canvas, cardRect, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.WesternDialCompass:
                DrawWesternDialCompassGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.ComicHalftoneBurst:
                DrawComicHalftoneBurstGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.PastelPawsBubbleRing:
                DrawPastelPawsBubbleGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.Retro8BitPixelBlocks:
                DrawRetro8BitPixelGauge(canvas, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            default:
                DrawCleanSmoothArcGauge(canvas, arcRect, strokeWidth, fraction, fillColor, tokens);
                break;
        }

        // Centered bold temperature readout + theme-authentic sub-label
        string tempText = tempC > 0 ? $"{tempC:0}°" : "--°";
        float tempY = cy + (clampedRadius >= 44f ? 7f : 5f);
        if (isComic)
        {
            // Vintage American comic pop offset drop shadow behind big temperature digits
            textPaint.Color = new SKColor(0xFF, 0xE0, 0x2E);
            canvas.DrawText(tempText, cx + 4f, tempY + 2f, SKTextAlign.Center, fontTemp, textPaint);
        }
        textPaint.Color = tokens.TextPrimary;
        canvas.DrawText(tempText, cx + 2f, tempY, SKTextAlign.Center, fontTemp, textPaint);

        string subLabel = tokens.GaugeStyle switch
        {
            ThemeGaugeStyle.SpqrLaurelArch => "OLYMPVS",
            ThemeGaugeStyle.WesternDialCompass => "DEG °C",
            ThemeGaugeStyle.ComicHalftoneBurst => "POW! °C",
            ThemeGaugeStyle.PastelPawsBubbleRing => "PURIN °C",
            ThemeGaugeStyle.Retro8BitPixelBlocks => "TMP C",
            _ => "CELSIUS"
        };
        textPaint.Color = tokens.TextMuted;
        canvas.DrawText(subLabel, cx, cy + (clampedRadius >= 44f ? 21f : 17f), SKTextAlign.Center, fontMicro, textPaint);
    }

    private void DrawCleanSmoothArcGauge(
        SKCanvas canvas, SKRect arcRect, float strokeWidth, float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeWidth = strokeWidth - 1f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        float sweep = totalSweep * fraction;
        if (sweep > 0.5f)
        {
            _stroke.Color = fillColor;
            canvas.DrawArc(arcRect, startAngle, sweep, false, _stroke);
        }
    }

    // Pilot 1: Cyberpunk — 18 segmented neon arcs + outer targeting rail + side brackets + glow
    private void DrawCyberpunkSegmentedNeonGauge(
        SKCanvas canvas, SKRect cardRect, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;
        const int segments = 18;
        const float segGapDeg = 3.2f;
        float segSpan = (totalSweep - segGapDeg * (segments - 1)) / segments;
        int activeSegments = (int)Math.Round(fraction * segments);

        // Outer tech targeting rail + radial ticks
        float outerR = radius + strokeWidth * 0.65f + 3f;
        var outerRect = new SKRect(cx - outerR, cy - outerR, cx + outerR, cy + outerR);
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        _stroke.StrokeWidth = 1.2f;
        _stroke.Color = tokens.CardBorder.WithAlpha(110);
        canvas.DrawArc(outerRect, 165f, 36f, false, _stroke);
        canvas.DrawArc(outerRect, 339f, 36f, false, _stroke);

        for (int t = 0; t <= 6; t++)
        {
            float a = (startAngle + t * (totalSweep / 6f)) * MathF.PI / 180f;
            float r1 = radius + strokeWidth * 0.5f + 1.5f;
            float r2 = r1 + 4.5f;
            _stroke.Color = t % 2 == 0 ? tokens.CardBorder.WithAlpha(185) : tokens.SecondaryAccent.WithAlpha(160);
            _stroke.StrokeWidth = t % 2 == 0 ? 1.5f : 1f;
            canvas.DrawLine(cx + MathF.Cos(a) * r1, cy + MathF.Sin(a) * r1, cx + MathF.Cos(a) * r2, cy + MathF.Sin(a) * r2, _stroke);
        }

        // Inner HUD horizontal scan bar under temperature
        _stroke.Color = tokens.SecondaryAccent.WithAlpha(135);
        _stroke.StrokeWidth = 1.3f;
        canvas.DrawLine(cardRect.Left + 14f, cardRect.Bottom - 8f, cardRect.Left + 34f, cardRect.Bottom - 8f, _stroke);
        canvas.DrawLine(cardRect.Right - 34f, cardRect.Bottom - 8f, cardRect.Right - 14f, cardRect.Bottom - 8f, _stroke);

        for (int i = 0; i < segments; i++)
        {
            float a0 = startAngle + i * (segSpan + segGapDeg);
            bool lit = i < activeSegments;

            if (lit)
            {
                _stroke.Color = fillColor.WithAlpha(76);
                _stroke.StrokeWidth = strokeWidth + 4.5f;
                canvas.DrawArc(arcRect, a0, segSpan, false, _stroke);

                _stroke.Color = fillColor;
                _stroke.StrokeWidth = strokeWidth;
                canvas.DrawArc(arcRect, a0, segSpan, false, _stroke);
            }
            else
            {
                _stroke.Color = tokens.TrackColor;
                _stroke.StrokeWidth = strokeWidth;
                canvas.DrawArc(arcRect, a0, segSpan, false, _stroke);
            }
        }

        _stroke.StrokeCap = SKStrokeCap.Round;
    }

    // Pilot 2: S.P.Q.R. — Classical Roman arch supported by two fluted Doric columns + keystone + laurel wreath leaves
    private void DrawSpqrLaurelArchGauge(
        SKCanvas canvas, SKRect cardRect, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 180f;
        const float totalSweep = 180f;

        // Two miniature fluted Roman columns flanking the arch bases
        float colW = 8f;
        float colTop = cy - 2f;
        float colBottom = cardRect.Bottom - 9f;
        float leftColX = cx - radius - colW * 0.5f;
        float rightColX = cx + radius - colW * 0.5f;

        DrawMiniRomanColumn(canvas, leftColX, colTop, colW, colBottom - colTop, tokens);
        DrawMiniRomanColumn(canvas, rightColX, colTop, colW, colBottom - colTop, tokens);

        // Engraved stone plinth connecting the two columns
        _fill.Color = tokens.CardBorder.WithAlpha(110);
        canvas.DrawRect(leftColX - 3f, colBottom, (rightColX - leftColX) + colW + 6f, 2.5f, _fill);

        // Double stone arch moulding (inner + outer concentric architrave)
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        _stroke.StrokeWidth = 1.6f;
        _stroke.Color = tokens.CardBorder.WithAlpha(155);
        var outerArch = new SKRect(arcRect.Left - 5f, arcRect.Top - 5f, arcRect.Right + 5f, arcRect.Bottom + 5f);
        var innerArch = new SKRect(arcRect.Left + 6f, arcRect.Top + 6f, arcRect.Right - 6f, arcRect.Bottom - 6f);
        canvas.DrawArc(outerArch, startAngle, totalSweep, false, _stroke);
        canvas.DrawArc(innerArch, startAngle, totalSweep, false, _stroke);

        // Background stone track
        _stroke.StrokeWidth = strokeWidth - 2f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        // Active imperial gold fill
        float activeSweep = totalSweep * fraction;
        if (activeSweep > 0.5f)
        {
            _stroke.Color = fillColor;
            canvas.DrawArc(arcRect, startAngle, activeSweep, false, _stroke);
        }

        // Laurel leaf chevrons along the arch (structurally unmistakable even in grayscale)
        const int leafPairs = 9;
        for (int i = 0; i < leafPairs; i++)
        {
            float t = (i + 0.5f) / leafPairs;
            float deg = startAngle + t * totalSweep;
            float rad = deg * MathF.PI / 180f;
            float lx = cx + MathF.Cos(rad) * radius;
            float ly = cy + MathF.Sin(rad) * radius;
            bool lit = t <= fraction;
            _fill.Color = lit ? tokens.TextPrimary : tokens.CardBorder.WithAlpha(115);

            // Small diamond leaf aligned radially
            float nx = MathF.Cos(rad);
            float ny = MathF.Sin(rad);
            float tx = -ny;
            float ty = nx;
            _path.Reset();
            _path.MoveTo(lx + nx * 4.5f, ly + ny * 4.5f);
            _path.LineTo(lx + tx * 2.4f, ly + ty * 2.4f);
            _path.LineTo(lx - nx * 4.5f, ly - ny * 4.5f);
            _path.LineTo(lx - tx * 2.4f, ly - ty * 2.4f);
            _path.Close();
            canvas.DrawPath(_path, _fill);
        }

        // Trapezoidal Roman keystone crowning the apex of the arch
        float apexY = cy - radius;
        _path.Reset();
        _path.MoveTo(cx - 7f, apexY - 7f);
        _path.LineTo(cx + 7f, apexY - 7f);
        _path.LineTo(cx + 4.5f, apexY + 5f);
        _path.LineTo(cx - 4.5f, apexY + 5f);
        _path.Close();
        _fill.Color = tokens.CardBorder;
        canvas.DrawPath(_path, _fill);
        _stroke.Color = tokens.Background;
        _stroke.StrokeWidth = 1f;
        canvas.DrawPath(_path, _stroke);
    }

    private void DrawMiniRomanColumn(SKCanvas canvas, float x, float y, float w, float h, ThemeDesignTokens tokens)
    {
        if (h < 6f) return;
        // Ionic capital with Hercules curly spiral volutes + base plinth
        _fill.Color = tokens.CardBorder.WithAlpha(200);
        canvas.DrawRect(x - 2f, y, w + 4f, 3f, _fill);
        canvas.DrawRect(x - 2f, y + h - 3f, w + 4f, 3f, _fill);

        _stroke.Color = tokens.CardBorder;
        _stroke.StrokeWidth = 1.1f;
        canvas.DrawCircle(x - 1.5f, y + 3f, 2.2f, _stroke);
        canvas.DrawCircle(x + w + 1.5f, y + 3f, 2.2f, _stroke);

        // Shaft with 3 vertical flutes
        _fill.Color = tokens.TextMuted.WithAlpha(110);
        canvas.DrawRect(x, y + 3f, w, h - 6f, _fill);
        _stroke.Color = tokens.Background.WithAlpha(180);
        _stroke.StrokeWidth = 1f;
        canvas.DrawLine(x + w * 0.33f, y + 4f, x + w * 0.33f, y + h - 4f, _stroke);
        canvas.DrawLine(x + w * 0.66f, y + 4f, x + w * 0.66f, y + h - 4f, _stroke);
    }

    // 4. Western — Outlaws-inspired embossed brass compass bezel with crimson gauge fill & golden rivets
    private void DrawWesternDialCompassGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 150f;
        const float totalSweep = 240f;

        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        _stroke.StrokeWidth = 3.2f;
        _stroke.Color = new SKColor(0x36, 0x1E, 0x09);
        canvas.DrawCircle(cx, cy, radius + 5f, _stroke);
        _stroke.StrokeWidth = 1.9f;
        _stroke.Color = tokens.CardBorder;
        canvas.DrawCircle(cx, cy, radius + 5f, _stroke);
        _stroke.StrokeWidth = 1f;
        _stroke.Color = tokens.CardBorder.WithAlpha(145);
        canvas.DrawCircle(cx, cy, radius - strokeWidth * 0.6f - 2f, _stroke);

        // Track + crimson mercury arc
        _stroke.StrokeWidth = strokeWidth - 2.5f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);
        if (fraction > 0.01f)
        {
            _stroke.Color = fillColor;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }

        // 9 brass compass ticks
        for (int i = 0; i <= 8; i++)
        {
            float a = (startAngle + i * (totalSweep / 8f)) * MathF.PI / 180f;
            float r1 = radius - 3f;
            float r2 = radius + 4.2f;
            _stroke.Color = tokens.SecondaryAccent;
            _stroke.StrokeWidth = i % 2 == 0 ? 1.8f : 1f;
            canvas.DrawLine(cx + MathF.Cos(a) * r1, cy + MathF.Sin(a) * r1, cx + MathF.Cos(a) * r2, cy + MathF.Sin(a) * r2, _stroke);
        }

        // Outlaws embossed brass pointer rivet at current load angle
        float needleRad = (startAngle + totalSweep * fraction) * MathF.PI / 180f;
        float px = cx + MathF.Cos(needleRad) * (radius + 1f);
        float py = cy + MathF.Sin(needleRad) * (radius + 1f);
        _fill.Color = new SKColor(0x2E, 0x18, 0x07);
        canvas.DrawCircle(px, py, 4.0f, _fill);
        _fill.Color = tokens.CardBorder;
        canvas.DrawCircle(px, py, 2.7f, _fill);
    }

    // 5. Comics — Vintage American Pop-Art black-inked gauge + black speed rays + solid offset shadow
    private void DrawComicHalftoneBurstGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;

        // Crisp black ink pop speed lines radiating behind gauge
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        _stroke.Color = new SKColor(0x0B, 0x0B, 0x10, 145);
        _stroke.StrokeWidth = 2.0f;
        for (int i = 0; i < 9; i++)
        {
            float rad = (170f + i * 25f) * MathF.PI / 180f;
            canvas.DrawLine(
                cx + MathF.Cos(rad) * (radius + 3.5f),
                cy + MathF.Sin(rad) * (radius + 3.5f),
                cx + MathF.Cos(rad) * (radius + 9.5f),
                cy + MathF.Sin(rad) * (radius + 9.5f),
                _stroke);
        }

        // Heavy pure black comic ink outline underneath arc (+2.5px hard drop shadow)
        var shadowRect = new SKRect(arcRect.Left + 2.5f, arcRect.Top + 2.5f, arcRect.Right + 2.5f, arcRect.Bottom + 2.5f);
        _stroke.Color = new SKColor(0x0A, 0x0A, 0x0E);
        _stroke.StrokeWidth = strokeWidth + 4.5f;
        canvas.DrawArc(shadowRect, startAngle, totalSweep, false, _stroke);
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        // Cream track inside black ink border
        _stroke.Color = tokens.TrackColor;
        _stroke.StrokeWidth = strokeWidth - 0.5f;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        if (fraction > 0.01f)
        {
            _stroke.Color = new SKColor(0xFF, 0x2E, 0x3B);
            _stroke.StrokeWidth = strokeWidth - 0.5f;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }
    }

    // 6. Pompompurin — Plush buttercream beaded ring topped with Pompompurin's signature brown beret!
    private void DrawPastelPawsBubbleGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;
        const int beads = 11;
        int litBeads = (int)Math.Round(fraction * beads);

        // Soft thick buttercream plush background ring
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeWidth = strokeWidth + 2f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        // Circular beads placed along the arc with subtle cocoa outline
        for (int i = 0; i < beads; i++)
        {
            float t = (float)i / (beads - 1);
            float rad = (startAngle + t * totalSweep) * MathF.PI / 180f;
            float bx = cx + MathF.Cos(rad) * radius;
            float by = cy + MathF.Sin(rad) * radius;
            bool lit = i < litBeads;

            _fill.Color = lit ? fillColor : tokens.SecondaryAccent.WithAlpha(95);
            canvas.DrawCircle(bx, by, lit ? 5.1f : 3.3f, _fill);

            if (lit)
            {
                _fill.Color = new SKColor(0xFF, 0xFE, 0xF5, 200);
                canvas.DrawCircle(bx - 1.3f, by - 1.3f, 1.4f, _fill);
            }
        }

        // Signature Pompompurin brown beret perched atop the gauge apex!
        if (_iconPainter is not null)
        {
            _iconPainter.DrawMiniBrownBeret(canvas, cx, cy - radius - 5.5f, 0.72f);
        }
    }

    // 7. 8-Bit — Crisp un-antialiased stepped pixel blocks arranged in arcade arch
    private void DrawRetro8BitPixelGauge(
        SKCanvas canvas, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const int blocks = 13;
        const float startAngle = 175f;
        const float totalSweep = 190f;
        int active = (int)Math.Round(fraction * blocks);

        _fill.IsAntialias = false;
        _stroke.IsAntialias = false;

        float blockSize = Math.Max(6f, MathF.Round(strokeWidth * 0.85f));
        for (int i = 0; i < blocks; i++)
        {
            float t = (float)i / (blocks - 1);
            float rad = (startAngle + t * totalSweep) * MathF.PI / 180f;
            float bx = MathF.Round((cx + MathF.Cos(rad) * radius - blockSize * 0.5f) / 2f) * 2f;
            float by = MathF.Round((cy + MathF.Sin(rad) * radius - blockSize * 0.5f) / 2f) * 2f;

            _fill.Color = i < active ? fillColor : tokens.TrackColor;
            canvas.DrawRect(bx, by, blockSize, blockSize, _fill);

            _stroke.Color = tokens.Background;
            _stroke.StrokeWidth = 1f;
            canvas.DrawRect(bx, by, blockSize, blockSize, _stroke);
        }

        // Pixelated HP-bar under temperature
        float barW = radius * 1.45f;
        float barX = MathF.Round(cx - barW * 0.5f);
        float barY = MathF.Round(cy + 24f);
        _stroke.Color = tokens.CardBorder;
        _stroke.StrokeWidth = 1.5f;
        canvas.DrawRect(barX, barY, barW, 6f, _stroke);
        _fill.Color = tokens.SecondaryAccent;
        canvas.DrawRect(barX + 2f, barY + 2f, MathF.Round((barW - 4f) * fraction), 2f, _fill);

        _fill.IsAntialias = true;
        _stroke.IsAntialias = true;
    }

    public void Dispose()
    {
        _fill.Dispose();
        _stroke.Dispose();
        _path.Dispose();
    }
}

/// <summary>
/// Structural equalizer spectrum painter implementing 7 distinct bar geometries for Music mode.
/// </summary>
public sealed class WoofSpectrumPainter : ISpectrumPainter, IDisposable
{
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
    private readonly SKPath _path = new();

    public void DrawSpectrum(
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
        TimeSpan elapsed)
    {
        float gap = 3f;
        float barW = Math.Max(2f, (width - gap * (bars - 1)) / bars);
        const float minRestHeight = 3f;

        for (int i = 0; i < bars; i++)
        {
            float t = bars > 1 ? (float)i / (bars - 1) : 0f;
            int srcIdx = spectrumBands.Length > 0
                ? Math.Clamp(bars == spectrumBands.Length ? i : (int)Math.Round(t * (spectrumBands.Length - 1)), 0, spectrumBands.Length - 1)
                : 0;
            float level = spectrumBands.Length > 0 ? Math.Clamp(spectrumBands[srcIdx], 0f, 1f) : 0f;
            float bh = minRestHeight + (maxHeight - minRestHeight) * level;
            SKColor barColor = LerpColor(startColor, endColor, t);
            byte alpha = isPlaying ? (byte)(165 + (int)(85 * level)) : (byte)115;
            float bx = x + i * (barW + gap);

            switch (tokens.SpectrumStyle)
            {
                case ThemeSpectrumStyle.CyberNeonSegmented:
                {
                    // Discrete neon blocks with glowing cap (Cyberpunk — UNTOUCHED)
                    int segs = Math.Max(1, (int)(bh / 5f));
                    for (int s = 0; s < segs; s++)
                    {
                        float sy = baselineY - (s + 1) * 5f + 1.5f;
                        _fill.Color = (s == segs - 1 ? tokens.PrimaryAccent : barColor).WithAlpha(alpha);
                        canvas.DrawRect(bx, sy, barW, 3.2f, _fill);
                    }
                    break;
                }

                case ThemeSpectrumStyle.RomanFlutedPillars:
                {
                    // Classical fluted marble column with gilded capital & plinth
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(bx, baselineY - bh, barW, bh, _fill);
                    _stroke.Color = new SKColor(0xFA, 0xF2, 0xE1, 80);
                    _stroke.StrokeWidth = 0.8f;
                    canvas.DrawLine(bx + barW * 0.5f, baselineY - bh + 2f, bx + barW * 0.5f, baselineY - 2f, _stroke);
                    _fill.Color = tokens.CardBorder.WithAlpha(240);
                    canvas.DrawRect(bx - 1f, baselineY - bh - 2.2f, barW + 2f, 2.5f, _fill);
                    canvas.DrawRect(bx - 1f, baselineY - 2f, barW + 2f, 2f, _fill);
                    break;
                }

                case ThemeSpectrumStyle.ComicBoldStripes:
                {
                    // Hard black-inked comic bar with solid offset shadow
                    _fill.Color = new SKColor(0x05, 0x07, 0x0E, 230);
                    canvas.DrawRect(bx + 1.5f, baselineY - bh + 1.5f, barW, bh, _fill);
                    var rect = new SKRect(bx, baselineY - bh, bx + barW, baselineY);
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(rect, _fill);
                    _stroke.Color = SKColors.Black;
                    _stroke.StrokeWidth = 1.8f;
                    canvas.DrawRect(rect, _stroke);
                    break;
                }

                case ThemeSpectrumStyle.PastelDotCapsules:
                {
                    // Plush pastel pill capsule with bouncing blush/cream dot on top
                    float r = barW * 0.5f;
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRoundRect(new SKRect(bx, baselineY - bh, bx + barW, baselineY), r, r, _fill);
                    _fill.Color = tokens.SecondaryAccent.WithAlpha(235);
                    canvas.DrawCircle(bx + r, baselineY - bh - 3.5f, Math.Max(1.8f, r * 0.52f), _fill);
                    break;
                }

                case ThemeSpectrumStyle.Retro8BitLedBlocks:
                {
                    // Crisp zero-antialias 8-bit stacked arcade LED bricks with gold peak cap
                    _fill.IsAntialias = false;
                    float step = Math.Max(4f, barW);
                    int blocks = Math.Max(1, (int)(bh / (step + 1.5f)));
                    for (int b = 0; b < blocks; b++)
                    {
                        float by = baselineY - (b + 1) * (step + 1.5f) + 1.5f;
                        _fill.Color = (b == blocks - 1 && isPlaying ? tokens.PrimaryAccent : barColor).WithAlpha(alpha);
                        canvas.DrawRect(MathF.Round(bx), MathF.Round(by), MathF.Round(barW), MathF.Round(step), _fill);
                    }
                    _fill.IsAntialias = true;
                    break;
                }

                case ThemeSpectrumStyle.WesternNotchedBars:
                {
                    // Frontier wooden saloon picket with dark wood edge & brass nail rivet
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(bx, baselineY - bh, barW, bh, _fill);
                    _stroke.Color = new SKColor(0x28, 0x13, 0x06);
                    _stroke.StrokeWidth = 1.0f;
                    canvas.DrawRect(bx, baselineY - bh, barW, bh, _stroke);
                    _fill.Color = tokens.SecondaryAccent;
                    canvas.DrawCircle(bx + barW * 0.5f, baselineY - bh + 2.5f, 1.5f, _fill);
                    break;
                }

                default:
                {
                    // Clean — UNTOUCHED
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRoundRect(new SKRect(bx, baselineY - bh, bx + barW, baselineY), 1.5f, 1.5f, _fill);
                    break;
                }
            }
        }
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

    public void Dispose()
    {
        _fill.Dispose();
        _stroke.Dispose();
        _path.Dispose();
    }
}
