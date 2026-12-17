using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.App.Controls;

/// <summary>
/// Interactive native WPF fan curve graph (20°C–100°C vs 0%–100% PWM).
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

    public event EventHandler? CurveModified;

    private int _draggedIndex = -1;
    private int _hoveredIndex = -1;

    private static readonly Brush BgBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x0E, 0x13, 0x1C)));
    private static readonly Brush AreaBrush = Freeze(new SolidColorBrush(Color.FromArgb(45, 0x00, 0xD4, 0xFF)));
    private static readonly Brush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)));
    private static readonly Brush LiveDotBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x10, 0xB9, 0x81)));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x8E, 0x9B, 0xAE)));
    private static readonly Brush TooltipBgBrush = Freeze(new SolidColorBrush(Color.FromArgb(220, 0x15, 0x1D, 0x2B)));
    private static readonly Pen GridPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)), 1.0));
    private static readonly Pen CurvePen = Freeze(new Pen(AccentBrush, 2.4));
    private static readonly Pen EmergencyPen = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(180, 0xEF, 0x44, 0x44)), 1.5)
    {
        DashStyle = DashStyles.Dash
    });
    private static readonly Typeface LabelTypeface = new("Segoe UI");

    public FanCurveEditorControl()
    {
        ClipToBounds = true;
        Cursor = Cursors.Cross;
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

        // Background
        dc.DrawRoundedRectangle(BgBrush, GridPen, new Rect(0, 0, ActualWidth, ActualHeight), 8, 8);

        // Horizontal grid lines (0..100% PWM)
        for (int pwm = 0; pwm <= 100; pwm += 20)
        {
            double y = ToCanvas(MinTemp, pwm).Y;
            dc.DrawLine(GridPen, new Point(r.Left, y), new Point(r.Right, y));
            var txt = CreateText($"{pwm}%", 10.5, LabelBrush, dpi);
            dc.DrawText(txt, new Point(r.Left - txt.Width - 6, y - txt.Height / 2));
        }

        // Vertical grid lines (20..100°C)
        for (int temp = 20; temp <= 100; temp += 10)
        {
            double x = ToCanvas(temp, 0).X;
            dc.DrawLine(GridPen, new Point(x, r.Top), new Point(x, r.Bottom));
            var txt = CreateText($"{temp}°", 10.5, LabelBrush, dpi);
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
            dc.DrawGeometry(AreaBrush, null, areaGeo);

            // Curve polyline
            var lineGeo = new StreamGeometry();
            using (var ctx = lineGeo.Open())
            {
                ctx.BeginFigure(screenPts[0], false, false);
                for (int i = 1; i < screenPts.Count; i++)
                    ctx.LineTo(screenPts[i], true, true);
            }
            lineGeo.Freeze();
            dc.DrawGeometry(null, CurvePen, lineGeo);

            // Draggable handles
            for (int i = 0; i < pts.Count; i++)
            {
                var p = ToCanvas(pts[i].TemperatureC, pts[i].SpeedPercent);
                bool active = i == _draggedIndex || i == _hoveredIndex;
                double radius = active ? HandleRadius + 2 : HandleRadius;

                dc.DrawEllipse(active ? Brushes.White : AccentBrush, new Pen(BgBrush, 2.0), p, radius, radius);

                if (active)
                {
                    var tip = CreateText($"{pts[i].TemperatureC:0}°C → {pts[i].SpeedPercent:0}%", 11, Brushes.White, dpi);
                    double tx = Math.Clamp(p.X - tip.Width / 2, r.Left + 4, r.Right - tip.Width - 8);
                    double ty = p.Y - tip.Height - 14;
                    if (ty < r.Top + 2) ty = p.Y + 12;

                    dc.DrawRoundedRectangle(TooltipBgBrush, CurvePen, new Rect(tx - 5, ty - 2, tip.Width + 10, tip.Height + 4), 4, 4);
                    dc.DrawText(tip, new Point(tx, ty));
                }
            }
        }

        // Live sensor operating dot
        if (CurrentTemperature > 0)
        {
            var livePos = ToCanvas(CurrentTemperature, CurrentPwm);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(60, 0x10, 0xB9, 0x81)), null, livePos, 10, 10);
            dc.DrawEllipse(LiveDotBrush, new Pen(Brushes.White, 1.5), livePos, 4.5, 4.5);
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

        // Double click adds a new control point (up to 8 points)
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

            // Constrain temperature between neighbors to preserve monotonic order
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
