using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering.Themes;

/// <summary>
/// Structural gauge painter implementing 12 visually and geometrically distinct thermal gauges
/// (distinguishable even in grayscale — not mere color swaps).
/// Reuses internal SKPaint/SKPath instances for zero per-frame heap churn.
/// </summary>
public sealed class WoofGaugePainter : IGaugePainter, IDisposable
{
    private readonly SKPaint _fill = new() { IsAntialias = true, Style = SKPaintStyle.Fill };
    private readonly SKPaint _stroke = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPath _path = new();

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

        // Top row: label top-left, usage % top-right
        textPaint.Color = tokens.SegmentedArcs ? tokens.SecondaryAccent : tokens.TextMuted;
        canvas.DrawText(displayLabel, cardRect.Left + 10f, cardRect.Top + 16f, SKTextAlign.Left, fontLabel, textPaint);

        textPaint.Color = tokens.PrimaryAccent;
        canvas.DrawText($"{clampedLoad:0}%", cardRect.Right - 10f, cardRect.Top + 16f, SKTextAlign.Right, fontLabel, textPaint);

        float cx = cardRect.MidX;
        float cy = cardRect.Top + cardRect.Height * 0.655f;
        float clampedRadius = Math.Min(radius, Math.Min(cardRect.Width * 0.5f - strokeWidth - 5f, cy - cardRect.Top - 21f));
        var arcRect = new SKRect(cx - clampedRadius, cy - clampedRadius, cx + clampedRadius, cy + clampedRadius);

        switch (tokens.GaugeStyle)
        {
            case ThemeGaugeStyle.CyberpunkSegmentedNeon:
                DrawCyberpunkSegmentedNeonGauge(canvas, cardRect, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.SpqrLaurelArch:
                DrawSpqrLaurelArchGauge(canvas, cardRect, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.DigitalRainMatrixBar:
                DrawDigitalRainMatrixGauge(canvas, cardRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.WesternDialCompass:
                DrawWesternDialCompassGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.EldritchRuneRing:
                DrawEldritchRuneRingGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.ComicHalftoneBurst:
                DrawComicHalftoneBurstGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.NoirSpotlightArc:
                DrawNoirSpotlightGauge(canvas, cardRect, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.HeroicConcentricReactor:
                DrawHeroicConcentricReactorGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.PastelPawsBubbleRing:
                DrawPastelPawsBubbleGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.EnchantedTriforceCrest:
                DrawEnchantedTriforceGauge(canvas, arcRect, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            case ThemeGaugeStyle.Retro8BitPixelBlocks:
                DrawRetro8BitPixelGauge(canvas, cx, cy, clampedRadius, strokeWidth, fraction, fillColor, tokens);
                break;

            default:
                DrawCleanSmoothArcGauge(canvas, arcRect, strokeWidth, fraction, fillColor, tokens);
                break;
        }

        // Centered bold temperature readout + sub-label
        string tempText = tempC > 0 ? $"{tempC:0}°" : "--°";
        textPaint.Color = tokens.TextPrimary;
        canvas.DrawText(tempText, cx + 2f, cy + (clampedRadius >= 44f ? 7f : 5f), SKTextAlign.Center, fontTemp, textPaint);

        string subLabel = tokens.GaugeStyle == ThemeGaugeStyle.SpqrLaurelArch ? "GRADVS C" : "CELSIUS";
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
        // Capital & base plinth
        _fill.Color = tokens.CardBorder.WithAlpha(175);
        canvas.DrawRect(x - 2f, y, w + 4f, 3f, _fill);
        canvas.DrawRect(x - 2f, y + h - 3f, w + 4f, 3f, _fill);

        // Shaft with 3 vertical flutes
        _fill.Color = tokens.TextMuted.WithAlpha(95);
        canvas.DrawRect(x, y + 3f, w, h - 6f, _fill);
        _stroke.Color = tokens.Background.WithAlpha(180);
        _stroke.StrokeWidth = 1f;
        canvas.DrawLine(x + w * 0.33f, y + 4f, x + w * 0.33f, y + h - 4f, _stroke);
        canvas.DrawLine(x + w * 0.66f, y + 4f, x + w * 0.66f, y + h - 4f, _stroke);
    }

    // 3. Digital Rain — Octagonal CRT terminal meter + dual vertical load columns
    private void DrawDigitalRainMatrixGauge(
        SKCanvas canvas, SKRect cardRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        float boxW = radius * 1.9f;
        float boxH = radius * 1.35f;
        var meter = new SKRect(cx - boxW * 0.5f, cy - boxH * 0.58f, cx + boxW * 0.5f, cy + boxH * 0.48f);

        // Terminal corner brackets
        _stroke.IsAntialias = false;
        _stroke.StrokeWidth = 1.6f;
        _stroke.Color = tokens.PrimaryAccent.WithAlpha(180);
        float b = 9f;
        canvas.DrawLine(meter.Left, meter.Top + b, meter.Left, meter.Top, _stroke);
        canvas.DrawLine(meter.Left, meter.Top, meter.Left + b, meter.Top, _stroke);
        canvas.DrawLine(meter.Right - b, meter.Top, meter.Right, meter.Top, _stroke);
        canvas.DrawLine(meter.Right, meter.Top, meter.Right, meter.Top + b, _stroke);
        canvas.DrawLine(meter.Left, meter.Bottom - b, meter.Left, meter.Bottom, _stroke);
        canvas.DrawLine(meter.Left, meter.Bottom, meter.Left + b, meter.Bottom, _stroke);
        canvas.DrawLine(meter.Right - b, meter.Bottom, meter.Right, meter.Bottom, _stroke);
        canvas.DrawLine(meter.Right, meter.Bottom, meter.Right, meter.Bottom - b, _stroke);

        // Left & right vertical LED bar ladders (8 discrete cells each)
        const int cells = 8;
        int litCells = (int)Math.Round(fraction * cells);
        float cellH = (meter.Height - 16f) / cells;
        for (int i = 0; i < cells; i++)
        {
            float cellY = meter.Bottom - 8f - (i + 1) * cellH;
            bool lit = i < litCells;
            _fill.Color = lit ? fillColor : tokens.TrackColor;
            canvas.DrawRect(meter.Left + 5f, cellY + 1.5f, 8f, cellH - 3f, _fill);
            canvas.DrawRect(meter.Right - 13f, cellY + 1.5f, 8f, cellH - 3f, _fill);
        }

        // Top segmented binary rail
        const int topCols = 10;
        int topLit = (int)Math.Round(fraction * topCols);
        float segW = (meter.Width - 36f) / topCols;
        for (int i = 0; i < topCols; i++)
        {
            _fill.Color = i < topLit ? tokens.SecondaryAccent : tokens.TrackColor;
            canvas.DrawRect(meter.Left + 18f + i * segW, meter.Top + 4f, segW - 2f, 4f, _fill);
        }

        _stroke.IsAntialias = true;
    }

    // 4. Western — Pocket-watch compass dial with brass rivets & 12-hour tick marks
    private void DrawWesternDialCompassGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 150f;
        const float totalSweep = 240f;

        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        _stroke.StrokeWidth = 2f;
        _stroke.Color = tokens.CardBorder;
        canvas.DrawCircle(cx, cy, radius + 5f, _stroke);
        _stroke.StrokeWidth = 1f;
        _stroke.Color = tokens.CardBorder.WithAlpha(120);
        canvas.DrawCircle(cx, cy, radius - strokeWidth * 0.6f - 2f, _stroke);

        // Track + fill arc
        _stroke.StrokeWidth = strokeWidth - 2.5f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);
        if (fraction > 0.01f)
        {
            _stroke.Color = fillColor;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }

        // 9 compass ticks + brass rivets at N, W, E
        for (int i = 0; i <= 8; i++)
        {
            float a = (startAngle + i * (totalSweep / 8f)) * MathF.PI / 180f;
            float r1 = radius - 3f;
            float r2 = radius + 4f;
            _stroke.Color = tokens.SecondaryAccent;
            _stroke.StrokeWidth = i % 2 == 0 ? 1.8f : 1f;
            canvas.DrawLine(cx + MathF.Cos(a) * r1, cy + MathF.Sin(a) * r1, cx + MathF.Cos(a) * r2, cy + MathF.Sin(a) * r2, _stroke);
        }

        // Pointer arrowhead at current load angle
        float needleRad = (startAngle + totalSweep * fraction) * MathF.PI / 180f;
        float px = cx + MathF.Cos(needleRad) * (radius + 1f);
        float py = cy + MathF.Sin(needleRad) * (radius + 1f);
        _fill.Color = tokens.SecondaryAccent;
        canvas.DrawCircle(px, py, 3.5f, _fill);
    }

    // 5. Eldritch — Twin runic rings with radial sigil spikes & apex abyssal eye
    private void DrawEldritchRuneRingGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 155f;
        const float totalSweep = 230f;

        // Outer dashed sigil circle
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeWidth = 1.4f;
        _stroke.Color = tokens.SecondaryAccent.WithAlpha(160);
        for (int i = 0; i < 12; i++)
        {
            float deg = startAngle + i * (totalSweep / 11f);
            float rad = deg * MathF.PI / 180f;
            float x1 = cx + MathF.Cos(rad) * (radius + 2f);
            float y1 = cy + MathF.Sin(rad) * (radius + 2f);
            float x2 = cx + MathF.Cos(rad) * (radius + 7f);
            float y2 = cy + MathF.Sin(rad) * (radius + 7f);
            canvas.DrawLine(x1, y1, x2, y2, _stroke);
        }

        // Twin arcs (main + offset inner orbit)
        _stroke.StrokeWidth = strokeWidth - 2f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        var innerOrbit = new SKRect(arcRect.Left + 8f, arcRect.Top + 8f, arcRect.Right - 8f, arcRect.Bottom - 8f);
        _stroke.StrokeWidth = 1.6f;
        _stroke.Color = tokens.SecondaryAccent.WithAlpha(135);
        canvas.DrawArc(innerOrbit, startAngle, totalSweep, false, _stroke);

        if (fraction > 0.01f)
        {
            _stroke.StrokeWidth = strokeWidth - 2f;
            _stroke.Color = fillColor.WithAlpha(70);
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
            _stroke.StrokeWidth = strokeWidth - 4f;
            _stroke.Color = fillColor;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }

        // Stylized geometric sigil eye at the top apex
        float eyeY = cy - radius - 2f;
        _path.Reset();
        _path.MoveTo(cx - 8f, eyeY);
        _path.QuadTo(cx, eyeY - 5.5f, cx + 8f, eyeY);
        _path.QuadTo(cx, eyeY + 5.5f, cx - 8f, eyeY);
        _path.Close();
        _fill.Color = tokens.Background;
        canvas.DrawPath(_path, _fill);
        _stroke.Color = tokens.PrimaryAccent;
        _stroke.StrokeWidth = 1.4f;
        canvas.DrawPath(_path, _stroke);
        _fill.Color = tokens.PrimaryAccent;
        canvas.DrawCircle(cx, eyeY, 2.2f, _fill);
    }

    // 6. Comic Book — Heavy black-inked pop arc + hard drop offset + starburst speed rays
    private void DrawComicHalftoneBurstGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;

        // Pop starburst speed lines behind gauge
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        _stroke.Color = tokens.SecondaryAccent.WithAlpha(140);
        _stroke.StrokeWidth = 2.2f;
        for (int i = 0; i < 9; i++)
        {
            float rad = (170f + i * 25f) * MathF.PI / 180f;
            canvas.DrawLine(
                cx + MathF.Cos(rad) * (radius + 3f),
                cy + MathF.Sin(rad) * (radius + 3f),
                cx + MathF.Cos(rad) * (radius + 10f),
                cy + MathF.Sin(rad) * (radius + 10f),
                _stroke);
        }

        // Heavy comic black ink outline underneath arc (+2px drop shadow)
        var shadowRect = new SKRect(arcRect.Left + 2.5f, arcRect.Top + 2.5f, arcRect.Right + 2.5f, arcRect.Bottom + 2.5f);
        _stroke.Color = SKColors.Black;
        _stroke.StrokeWidth = strokeWidth + 4.5f;
        canvas.DrawArc(shadowRect, startAngle, totalSweep, false, _stroke);
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        // Track inside black ink border
        _stroke.Color = tokens.TrackColor;
        _stroke.StrokeWidth = strokeWidth - 0.5f;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        if (fraction > 0.01f)
        {
            _stroke.Color = fillColor;
            _stroke.StrokeWidth = strokeWidth - 0.5f;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }
    }

    // 7. Noir Vigilante — Faceted angular polygon gauge (7 sharp flat segments + diagonal spotlight cone)
    private void DrawNoirSpotlightGauge(
        SKCanvas canvas, SKRect cardRect, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        // Dramatic diagonal spotlight cone across card
        _path.Reset();
        _path.MoveTo(cardRect.Left + 6f, cardRect.Bottom - 4f);
        _path.LineTo(cx - 6f, cardRect.Top + 8f);
        _path.LineTo(cx + 24f, cardRect.Top + 8f);
        _path.LineTo(cardRect.Left + 34f, cardRect.Bottom - 4f);
        _path.Close();
        _fill.Color = tokens.PrimaryAccent.WithAlpha(24);
        canvas.DrawPath(_path, _fill);

        // 7 sharp polygonal chords instead of curved arc
        const int facets = 7;
        const float startDeg = 172f;
        const float totalDeg = 196f;
        float step = totalDeg / facets;
        int active = (int)Math.Round(fraction * facets);

        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;
        for (int i = 0; i < facets; i++)
        {
            float a1 = (startDeg + i * step + 2f) * MathF.PI / 180f;
            float a2 = (startDeg + (i + 1) * step - 2f) * MathF.PI / 180f;
            float x1 = cx + MathF.Cos(a1) * radius;
            float y1 = cy + MathF.Sin(a1) * radius;
            float x2 = cx + MathF.Cos(a2) * radius;
            float y2 = cy + MathF.Sin(a2) * radius;

            _stroke.StrokeWidth = strokeWidth;
            _stroke.Color = i < active ? fillColor : tokens.TrackColor;
            canvas.DrawLine(x1, y1, x2, y2, _stroke);
        }

        // Sharp horizon bar under temperature
        _stroke.StrokeWidth = 2f;
        _stroke.Color = tokens.PrimaryAccent.WithAlpha(180);
        canvas.DrawLine(cx - radius * 0.72f, cy + 25f, cx + radius * 0.72f, cy + 25f, _stroke);
    }

    // 8. Heroic Pulse — Triple concentric visor reactor rings + 8 radial HUD spokes
    private void DrawHeroicConcentricReactorGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 150f;
        const float totalSweep = 240f;

        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Butt;

        // Outer holographic thin ring
        var outerR = new SKRect(arcRect.Left - 5f, arcRect.Top - 5f, arcRect.Right + 5f, arcRect.Bottom + 5f);
        _stroke.StrokeWidth = 1.6f;
        _stroke.Color = tokens.SecondaryAccent.WithAlpha(185);
        canvas.DrawArc(outerR, 145f, 70f, false, _stroke);
        canvas.DrawArc(outerR, 235f, 70f, false, _stroke);
        canvas.DrawArc(outerR, 325f, 70f, false, _stroke);

        // Inner reactor ring
        var innerR = new SKRect(arcRect.Left + 8f, arcRect.Top + 8f, arcRect.Right - 8f, arcRect.Bottom - 8f);
        _stroke.StrokeWidth = 2.2f;
        _stroke.Color = tokens.PrimaryAccent.WithAlpha(110);
        canvas.DrawArc(innerR, startAngle, totalSweep, false, _stroke);

        // 8 radial visor spokes
        for (int i = 0; i < 8; i++)
        {
            float rad = (startAngle + i * (totalSweep / 7f)) * MathF.PI / 180f;
            _stroke.StrokeWidth = 1.3f;
            _stroke.Color = tokens.PrimaryAccent.WithAlpha(140);
            canvas.DrawLine(
                cx + MathF.Cos(rad) * (radius - 9f),
                cy + MathF.Sin(rad) * (radius - 9f),
                cx + MathF.Cos(rad) * (radius + 6f),
                cy + MathF.Sin(rad) * (radius + 6f),
                _stroke);
        }

        // Main reactor fill track + glowing arc
        _stroke.StrokeWidth = strokeWidth - 2f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);
        if (fraction > 0.01f)
        {
            _stroke.Color = fillColor.WithAlpha(75);
            _stroke.StrokeWidth = strokeWidth + 3f;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
            _stroke.Color = fillColor;
            _stroke.StrokeWidth = strokeWidth - 2f;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }
    }

    // 9. Pastel Paws — Plush beaded bubble ring + decorative paw print motif
    private void DrawPastelPawsBubbleGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;
        const int beads = 11;
        int litBeads = (int)Math.Round(fraction * beads);

        // Soft thick plush background ring
        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeWidth = strokeWidth + 2f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        // Circular beads placed along the arc
        for (int i = 0; i < beads; i++)
        {
            float t = (float)i / (beads - 1);
            float rad = (startAngle + t * totalSweep) * MathF.PI / 180f;
            float bx = cx + MathF.Cos(rad) * radius;
            float by = cy + MathF.Sin(rad) * radius;
            bool lit = i < litBeads;

            _fill.Color = lit ? fillColor : tokens.SecondaryAccent.WithAlpha(80);
            canvas.DrawCircle(bx, by, lit ? 5.2f : 3.4f, _fill);

            if (lit)
            {
                _fill.Color = tokens.TextPrimary.WithAlpha(180);
                canvas.DrawCircle(bx - 1.3f, by - 1.3f, 1.4f, _fill);
            }
        }

        // Cute tiny paw print at top apex
        float py = cy - radius - 8f;
        _fill.Color = tokens.PrimaryAccent.WithAlpha(200);
        canvas.DrawCircle(cx, py + 2f, 2.4f, _fill);
        canvas.DrawCircle(cx - 3.6f, py - 1f, 1.3f, _fill);
        canvas.DrawCircle(cx, py - 2.3f, 1.3f, _fill);
        canvas.DrawCircle(cx + 3.6f, py - 1f, 1.3f, _fill);
    }

    // 10. Enchanted Realms — Diamond-studded runic ring + triple-triangle golden crest at apex
    private void DrawEnchantedTriforceGauge(
        SKCanvas canvas, SKRect arcRect, float cx, float cy, float radius, float strokeWidth,
        float fraction, SKColor fillColor, ThemeDesignTokens tokens)
    {
        const float startAngle = 165f;
        const float totalSweep = 210f;

        _stroke.IsAntialias = true;
        _stroke.StrokeCap = SKStrokeCap.Round;
        _stroke.StrokeWidth = strokeWidth - 2.5f;
        _stroke.Color = tokens.TrackColor;
        canvas.DrawArc(arcRect, startAngle, totalSweep, false, _stroke);

        if (fraction > 0.01f)
        {
            _stroke.Color = fillColor;
            canvas.DrawArc(arcRect, startAngle, totalSweep * fraction, false, _stroke);
        }

        // Diamond runes around perimeter
        for (int i = 0; i <= 6; i++)
        {
            float rad = (startAngle + i * (totalSweep / 6f)) * MathF.PI / 180f;
            float dx = cx + MathF.Cos(rad) * (radius + 5.5f);
            float dy = cy + MathF.Sin(rad) * (radius + 5.5f);
            _path.Reset();
            _path.MoveTo(dx, dy - 3f);
            _path.LineTo(dx + 3f, dy);
            _path.LineTo(dx, dy + 3f);
            _path.LineTo(dx - 3f, dy);
            _path.Close();
            _fill.Color = i % 2 == 0 ? tokens.PrimaryAccent : tokens.SecondaryAccent;
            canvas.DrawPath(_path, _fill);
        }

        // Triple-triangle golden crest crowning the top
        float crestY = cy - radius + 1f;
        DrawMiniTriangle(canvas, cx, crestY - 6f, 5.5f, tokens.PrimaryAccent);
        DrawMiniTriangle(canvas, cx - 4.2f, crestY + 1f, 5.5f, tokens.PrimaryAccent);
        DrawMiniTriangle(canvas, cx + 4.2f, crestY + 1f, 5.5f, tokens.PrimaryAccent);
    }

    // 11. 8-Bit Retro — Crisp un-antialiased stepped pixel blocks arranged in arcade arch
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

    private void DrawMiniTriangle(SKCanvas canvas, float cx, float cy, float size, SKColor color)
    {
        float half = size * 0.5f;
        float h = size * 0.866f;
        _path.Reset();
        _path.MoveTo(cx, cy - h * 0.55f);
        _path.LineTo(cx + half, cy + h * 0.45f);
        _path.LineTo(cx - half, cy + h * 0.45f);
        _path.Close();
        _fill.Color = color;
        canvas.DrawPath(_path, _fill);
    }

    public void Dispose()
    {
        _fill.Dispose();
        _stroke.Dispose();
        _path.Dispose();
    }
}

/// <summary>
/// Structural equalizer spectrum painter implementing 12 distinct bar geometries for Music mode.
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
                    // Discrete neon blocks with glowing cap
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
                    // Classical marble column with capital & plinth
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(bx, baselineY - bh, barW, bh, _fill);
                    _fill.Color = tokens.CardBorder.WithAlpha(235);
                    canvas.DrawRect(bx - 1f, baselineY - bh - 2f, barW + 2f, 2.5f, _fill);
                    canvas.DrawRect(bx - 1f, baselineY - 2f, barW + 2f, 2f, _fill);
                    break;
                }

                case ThemeSpectrumStyle.MatrixAsciiColumns:
                {
                    _fill.IsAntialias = false;
                    int rows = Math.Max(1, (int)(bh / 4f));
                    for (int r = 0; r < rows; r++)
                    {
                        float ry = baselineY - (r + 1) * 4f + 1f;
                        _fill.Color = (r == rows - 1 ? tokens.TextPrimary : barColor).WithAlpha(alpha);
                        canvas.DrawRect(bx, ry, barW, 2.5f, _fill);
                    }
                    _fill.IsAntialias = true;
                    break;
                }

                case ThemeSpectrumStyle.ComicBoldStripes:
                {
                    var rect = new SKRect(bx, baselineY - bh, bx + barW, baselineY);
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(rect, _fill);
                    _stroke.Color = SKColors.Black;
                    _stroke.StrokeWidth = 1.6f;
                    canvas.DrawRect(rect, _stroke);
                    break;
                }

                case ThemeSpectrumStyle.NoirAngledSlats:
                {
                    _path.Reset();
                    _path.MoveTo(bx, baselineY);
                    _path.LineTo(bx + 2f, baselineY - bh);
                    _path.LineTo(bx + barW + 2f, baselineY - bh);
                    _path.LineTo(bx + barW, baselineY);
                    _path.Close();
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawPath(_path, _fill);
                    break;
                }

                case ThemeSpectrumStyle.HeroicMirroredHud:
                {
                    float midY = baselineY - maxHeight * 0.5f;
                    float halfH = Math.Max(2f, bh * 0.5f);
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(bx, midY - halfH, barW, halfH * 2f, _fill);
                    _fill.Color = tokens.TextPrimary.WithAlpha(220);
                    canvas.DrawRect(bx, midY - 0.8f, barW, 1.6f, _fill);
                    break;
                }

                case ThemeSpectrumStyle.PastelDotCapsules:
                {
                    float r = barW * 0.5f;
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRoundRect(new SKRect(bx, baselineY - bh, bx + barW, baselineY), r, r, _fill);
                    _fill.Color = tokens.TextPrimary.WithAlpha(220);
                    canvas.DrawCircle(bx + r, baselineY - bh - 3.5f, Math.Max(1.6f, r * 0.45f), _fill);
                    break;
                }

                case ThemeSpectrumStyle.EnchantedRuneCrystals:
                {
                    _path.Reset();
                    _path.MoveTo(bx + barW * 0.5f, baselineY - bh - 2.5f);
                    _path.LineTo(bx + barW, baselineY - bh + 2f);
                    _path.LineTo(bx + barW, baselineY);
                    _path.LineTo(bx, baselineY);
                    _path.LineTo(bx, baselineY - bh + 2f);
                    _path.Close();
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawPath(_path, _fill);
                    break;
                }

                case ThemeSpectrumStyle.Retro8BitLedBlocks:
                {
                    _fill.IsAntialias = false;
                    float step = Math.Max(4f, barW);
                    int blocks = Math.Max(1, (int)(bh / (step + 1.5f)));
                    for (int b = 0; b < blocks; b++)
                    {
                        float by = baselineY - (b + 1) * (step + 1.5f) + 1.5f;
                        _fill.Color = barColor.WithAlpha(alpha);
                        canvas.DrawRect(MathF.Round(bx), MathF.Round(by), MathF.Round(barW), MathF.Round(step), _fill);
                    }
                    _fill.IsAntialias = true;
                    break;
                }

                case ThemeSpectrumStyle.EldritchWaveSpikes:
                {
                    _path.Reset();
                    _path.MoveTo(bx, baselineY);
                    _path.LineTo(bx + barW * 0.5f, baselineY - bh);
                    _path.LineTo(bx + barW, baselineY);
                    _path.Close();
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawPath(_path, _fill);
                    break;
                }

                case ThemeSpectrumStyle.WesternNotchedBars:
                {
                    _fill.Color = barColor.WithAlpha(alpha);
                    canvas.DrawRect(bx, baselineY - bh, barW, bh, _fill);
                    _fill.Color = tokens.SecondaryAccent;
                    canvas.DrawCircle(bx + barW * 0.5f, baselineY - bh + 2.5f, 1.5f, _fill);
                    break;
                }

                default:
                {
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
