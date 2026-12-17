using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.App.Controls;

/// <summary>
/// Interactive native WPF fan curve graph (20°C–100°C vs 0%–100% PWM) fully theme-aware via DynamicResource lookup.
/// Supports dragging control points, double-clicking to add points, right-clicking to delete points,
/// live sensor crosshair overlay, and emergency temperature threshold marker.
/// </summary>
public sealed class FanCurveEditorControl : FrameworkElement
{
    private const double MinTemp = 20.0;
    private const double MaxTemp = 100.0;
    private const double PadLeft = 42.0;
    private const double PadRight = 18.0;
    private const double PadTop = 16.0;
    private const double PadBottom = 30.0;
    private const double HandleRadius = 6.5;

    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(
        nameof(Points), typeof(IList<FanCurvePoint>), typeof(FanCurveEditorControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CurrentTemperatureProperty = DependencyProperty.Register(
        nameof(CurrentTemperature), typeof(double), typeof(FanCurveEditorControl),
        new FrameworkPropertyMetadata(40.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CurrentPwmProperty = DependencyProperty.Register(
        nameof(CurrentPwm), typeof(double), typeof(FanCurveEditorControl),
        new FrameworkPropertyMetadata(40.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmergencyTemperatureProperty = DependencyProperty.Register(
        nameof(EmergencyTemperature), typeof(double), typeof(FanCurveEditorControl),
        new FrameworkPropertyMetadata(85.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThemeVersionProperty = DependencyProperty.Register(
        nameof(ThemeVersion), typeof(int), typeof(FanCurveEditorControl),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public IList<FanCurvePoint>? Points
    {
        get => (IList<FanCurvePoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public double CurrentTemperature
    {
        get => (double)GetValue(CurrentTemperatureProperty);
        set => SetValue(CurrentTemperatureProperty, value);
    }

    public double CurrentPwm
    {
        get => (double)GetValue(CurrentPwmProperty);
        set => SetValue(CurrentPwmProperty, value);
    }

    public double EmergencyTemperature
    {
        get => (double)GetValue(EmergencyTemperatureProperty);
        set => SetValue(EmergencyTemperatureProperty, value);
    }

    public int ThemeVersion
    {
        get => (int)GetValue(ThemeVersionProperty);
        set => SetValue(ThemeVersionProperty, value);
    }

    public event EventHandler? CurveModified;

    private int _draggedIndex = -1;
    private int _hoveredIndex = -1;

    private static readonly Brush FallbackBgBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x12, 0x0E, 0x1B)));
    private static readonly Brush FallbackAreaBrush = Freeze(new SolidColorBrush(Color.FromArgb(46, 0x9D, 0x4E, 0xDD)));
    private static readonly Brush FallbackAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF4, 0xF7, 0x38)));
    private static readonly Brush FallbackSecondaryAccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x9D, 0x4E, 0xDD)));
    private static readonly Brush FallbackGridBrush = Freeze(new SolidColorBrush(Color.FromArgb(61, 0x9D, 0x4E, 0xDD)));
    private static readonly Brush FallbackTextBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF7, 0xF5, 0xFF)));
    private static readonly Brush FallbackLabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xB6, 0xAC, 0xD0)));
    private static readonly Brush FallbackTooltipBgBrush = Freeze(new SolidColorBrush(Color.FromArgb(238, 0x1C, 0x15, 0x2B)));
    private static readonly Pen EmergencyPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(190, 0xEF, 0x44, 0x44)), 1.5)
    {
        DashStyle = DashStyles.Dash
    });
    private static readonly Typeface LabelTypeface = new("Segoe UI");

    public FanCurveEditorControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Cross;
    }

    private Brush ResolveBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private static Brush WithAlpha(Brush source, byte alpha)
    {
        if (source is SolidColorBrush scb)
        {
            var c = scb.Color;
            var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            b.Freeze();
            return b;
        }
        return source;
    }

    private Rect PlotRect => new(
        PadLeft,
        PadTop,
        Math.Max(10, ActualWidth - PadLeft - PadRight),
        Math.Max(10, ActualHeight - PadTop - PadBottom));

    private Point ToCanvas(double tempC, double pwmPercent)
    {
        var r = PlotRect;
        double nx = Math.Clamp((tempC - MinTemp) / (MaxTemp - MinTemp), 0, 1);
        double ny = Math.Clamp(pwmPercent / 100.0, 0, 1);
        return new Point(r.Left + nx * r.Width, r.Bottom - ny * r.Height);
    }

    private (float TempC, float PwmPercent) FromCanvas(Point p)
    {
        var r = PlotRect;
        double nx = Math.Clamp((p.X - r.Left) / r.Width, 0, 1);
        double ny = Math.Clamp((r.Bottom - p.Y) / r.Height, 0, 1);
        float temp = (float)Math.Round(MinTemp + nx * (MaxTemp - MinTemp));
        float pwm = (float)Math.Round(ny * 100.0);
        return (temp, pwm);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var r = PlotRect;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        var bgBrush = ResolveBrush("AppGraphBgBrush", FallbackBgBrush);
        var gridBrush = ResolveBrush("AppGraphGridBrush", FallbackGridBrush);
        var areaBrush = ResolveBrush("AppGraphAreaBrush", FallbackAreaBrush);
        var accentBrush = ResolveBrush("AppAccentBrush", FallbackAccentBrush);
        var secondaryBrush = ResolveBrush("AppSecondaryAccentBrush", FallbackSecondaryAccentBrush);
        var textBrush = ResolveBrush("AppTextBrush", FallbackTextBrush);
        var labelBrush = ResolveBrush("AppMutedTextBrush", FallbackLabelBrush);
        var tooltipBgBrush = ResolveBrush("AppGraphTooltipBgBrush", FallbackTooltipBgBrush);

        var gridPen = new Pen(gridBrush, 1.0);
        var curveGlowPen = new Pen(WithAlpha(secondaryBrush, 76), 6.0)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var curvePen = new Pen(accentBrush, 2.6)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        var handleOutlinePen = new Pen(bgBrush, 2.0);
        var activeHaloBrush = WithAlpha(secondaryBrush, 110);

        // Background
        dc.DrawRoundedRectangle(bgBrush, gridPen, new Rect(0, 0, ActualWidth, ActualHeight), 8, 8);

        // Horizontal grid lines (0..100% PWM)
        for (int pwm = 0; pwm <= 100; pwm += 20)
        {
            double y = ToCanvas(MinTemp, pwm).Y;
            dc.DrawLine(gridPen, new Point(r.Left, y), new Point(r.Right, y));
            var txt = CreateText($"{pwm}%", 10.5, labelBrush, dpi);
            dc.DrawText(txt, new Point(r.Left - txt.Width - 6, y - txt.Height / 2));
        }

        // Vertical grid lines (20..100°C)
        for (int temp = 20; temp <= 100; temp += 10)
        {
            double x = ToCanvas(temp, 0).X;
            dc.DrawLine(gridPen, new Point(x, r.Top), new Point(x, r.Bottom));
            var txt = CreateText($"{temp}°", 10.5, labelBrush, dpi);
            dc.DrawText(txt, new Point(x - txt.Width / 2, r.Bottom + 6));
        }

        // Emergency threshold vertical dashed line
        double emX = ToCanvas(EmergencyTemperature, 0).X;
        dc.DrawLine(EmergencyPen, new Point(emX, r.Top), new Point(emX, r.Bottom));
        var emTxt = CreateText($"MAX {EmergencyTemperature:0}°C", 9.5, Brushes.IndianRed, dpi);
        dc.DrawText(emTxt, new Point(Math.Min(emX - emTxt.Width - 4, r.Right - emTxt.Width), r.Top + 2));

        var pts = Points;
        if (pts is not null && pts.Count > 0)
        {
            var ordered = pts.OrderBy(p => p.TemperatureC).ToList();
            var screenPts = new List<Point>(ordered.Count + 2)
            {
                ToCanvas(MinTemp, ordered[0].SpeedPercent)
            };
            foreach (var pt in ordered)
                screenPts.Add(ToCanvas(pt.TemperatureC, pt.SpeedPercent));
            screenPts.Add(ToCanvas(MaxTemp, ordered[^1].SpeedPercent));

            // Filled area under curve
            var areaGeo = new StreamGeometry();
            using (var ctx = areaGeo.Open())
            {
                ctx.BeginFigure(new Point(r.Left, r.Bottom), true, true);
                foreach (var sp in screenPts)
                    ctx.LineTo(sp, false, false);
                ctx.LineTo(new Point(r.Right, r.Bottom), false, false);
            }
            areaGeo.Freeze();
            dc.DrawGeometry(areaBrush, null, areaGeo);

            // Curve polyline with subtle secondary glow + crisp primary accent stroke
            var lineGeo = new StreamGeometry();
            using (var ctx = lineGeo.Open())
            {
                ctx.BeginFigure(screenPts[0], false, false);
                for (int i = 1; i < screenPts.Count; i++)
                    ctx.LineTo(screenPts[i], true, true);
            }
            lineGeo.Freeze();
            dc.DrawGeometry(null, curveGlowPen, lineGeo);
            dc.DrawGeometry(null, curvePen, lineGeo);

            // Draggable handles
            for (int i = 0; i < pts.Count; i++)
            {
                var p = ToCanvas(pts[i].TemperatureC, pts[i].SpeedPercent);
                bool active = i == _draggedIndex || i == _hoveredIndex;
                double radius = active ? HandleRadius + 1.5 : HandleRadius;

                if (active)
                {
                    dc.DrawEllipse(activeHaloBrush, null, p, radius + 4.5, radius + 4.5);
                }

                dc.DrawEllipse(active ? textBrush : accentBrush, handleOutlinePen, p, radius, radius);

                if (active)
                {
                    var tip = CreateText($"{pts[i].TemperatureC:0}°C → {pts[i].SpeedPercent:0}%", 11, textBrush, dpi);
                    double tx = Math.Clamp(p.X - tip.Width / 2, r.Left + 4, r.Right - tip.Width - 8);
                    double ty = p.Y - tip.Height - 14;
                    if (ty < r.Top + 2) ty = p.Y + 12;

                    dc.DrawRoundedRectangle(tooltipBgBrush, curvePen, new Rect(tx - 5, ty - 2, tip.Width + 10, tip.Height + 4), 4, 4);
                    dc.DrawText(tip, new Point(tx, ty));
                }
            }
        }

        // Live sensor operating dot (secondary violet outer glow + accent lemon inner glow & core)
        if (CurrentTemperature > 0)
        {
            var livePos = ToCanvas(CurrentTemperature, CurrentPwm);
            dc.DrawEllipse(WithAlpha(secondaryBrush, 95), null, livePos, 11.5, 11.5);
            dc.DrawEllipse(WithAlpha(accentBrush, 75), null, livePos, 7.5, 7.5);
            dc.DrawEllipse(accentBrush, new Pen(bgBrush, 1.8), livePos, 4.8, 4.8);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pts = Points;
        if (pts is null)
            return;

        var pos = e.GetPosition(this);
        int hit = HitTestPoint(pos);

        if (hit >= 0)
        {
            _draggedIndex = hit;
            CaptureMouse();
            InvalidateVisual();
            return;
        }

        if (e.ClickCount == 2 && pts.Count < 8 && PlotRect.Contains(pos))
        {
            var (temp, pwm) = FromCanvas(pos);
            pts.Add(new FanCurvePoint(temp, pwm));
            SortPointsInPlace(pts);
            CurveModified?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pts = Points;
        if (pts is null)
            return;

        var pos = e.GetPosition(this);

        if (_draggedIndex >= 0 && _draggedIndex < pts.Count)
        {
            var (temp, pwm) = FromCanvas(pos);

            float minAllowed = _draggedIndex > 0 ? pts[_draggedIndex - 1].TemperatureC + 2f : (float)MinTemp;
            float maxAllowed = _draggedIndex < pts.Count - 1 ? pts[_draggedIndex + 1].TemperatureC - 2f : (float)MaxTemp;

            pts[_draggedIndex].TemperatureC = Math.Clamp(temp, minAllowed, maxAllowed);
            pts[_draggedIndex].SpeedPercent = Math.Clamp(pwm, 0f, 100f);

            InvalidateVisual();
            return;
        }

        int hovered = HitTestPoint(pos);
        if (hovered != _hoveredIndex)
        {
            _hoveredIndex = hovered;
            Cursor = hovered >= 0 ? Cursors.Hand : Cursors.Cross;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_draggedIndex >= 0)
        {
            _draggedIndex = -1;
            ReleaseMouseCapture();
            CurveModified?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        var pts = Points;
        if (pts is null || pts.Count <= 2)
            return;

        int hit = HitTestPoint(e.GetPosition(this));
        if (hit >= 0)
        {
            pts.RemoveAt(hit);
            _hoveredIndex = -1;
            CurveModified?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    private int HitTestPoint(Point mousePos)
    {
        var pts = Points;
        if (pts is null)
            return -1;

        for (int i = 0; i < pts.Count; i++)
        {
            var p = ToCanvas(pts[i].TemperatureC, pts[i].SpeedPercent);
            if ((p - mousePos).Length <= HandleRadius + 6)
                return i;
        }

        return -1;
    }

    private static void SortPointsInPlace(IList<FanCurvePoint> pts)
    {
        var sorted = pts.OrderBy(p => p.TemperatureC).ToList();
        pts.Clear();
        foreach (var item in sorted)
            pts.Add(item);
    }

    private static FormattedText CreateText(string text, double size, Brush brush, double dpi) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, size, brush, dpi);

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
