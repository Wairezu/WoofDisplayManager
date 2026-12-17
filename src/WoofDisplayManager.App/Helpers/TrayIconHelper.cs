using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WoofDisplayManager.App.Helpers;

/// <summary>
/// Generates a crisp 32x32 tray and window icon in memory using WPF vector rendering
/// without requiring System.Drawing or external binary asset files.
/// </summary>
public static class TrayIconHelper
{
    public static BitmapSource CreateAppIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bgBrush = new LinearGradientBrush(
                Color.FromRgb(0x10, 0x18, 0x28),
                Color.FromRgb(0x09, 0x0D, 0x16),
                45);
            var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF)), 2.2);
            dc.DrawRoundedRectangle(bgBrush, borderPen, new Rect(2, 2, 28, 28), 6, 6);

            // Stylized LCD screen inner rectangle
            var innerBrush = new SolidColorBrush(Color.FromRgb(0x00, 0xD4, 0xFF));
            dc.DrawRoundedRectangle(null, new Pen(innerBrush, 1.5), new Rect(7, 8, 18, 12), 2, 2);

            // Stylized "W" wave bar inside LCD
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(new Point(9.5, 11.5), false, false);
                ctx.LineTo(new Point(12, 17), true, true);
                ctx.LineTo(new Point(16, 12.5), true, true);
                ctx.LineTo(new Point(20, 17), true, true);
                ctx.LineTo(new Point(22.5, 11.5), true, true);
            }
            geo.Freeze();
            dc.DrawGeometry(null, new Pen(Brushes.White, 1.8) { LineJoin = PenLineJoin.Round }, geo);

            // Stand dot
            dc.DrawRoundedRectangle(innerBrush, null, new Rect(12, 23, 8, 2.2), 1, 1);
        }

        var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
