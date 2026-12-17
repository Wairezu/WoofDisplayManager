using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WoofDisplayManager.App.Helpers;

/// <summary>
/// Loads the official WoofDisplayHub rounded PNG/ICO resource for window, System Tray, and sidebar branding,
/// falling back to a crisp in-memory vector icon if resource assets are not yet present.
/// </summary>
public static class TrayIconHelper
{
    private static BitmapSource? _cachedLogo;

    public static BitmapSource LoadAppIcon()
    {
        if (_cachedLogo is not null)
            return _cachedLogo;

        try
        {
            var uri = new Uri("pack://application:,,,/Assets/WoofDisplayHub.png", UriKind.Absolute);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = uri;
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            _cachedLogo = bmp;
            return bmp;
        }
        catch
        {
            _cachedLogo = CreateFallbackVectorIcon();
            return _cachedLogo;
        }
    }

    public static BitmapSource CreateFallbackVectorIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bgBrush = new LinearGradientBrush(
                Color.FromRgb(0x10, 0x18, 0x28),
                Color.FromRgb(0x09, 0x0D, 0x16),
                45);
            var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF)), 2.2);
            dc.DrawRoundedRectangle(bgBrush, borderPen, new Rect(2, 2, 28, 28), 7, 7);

            var innerBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x2E, 0x97));
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(0x00, 0xE5, 0xFF)), 1.5), new Rect(7, 8, 18, 12), 2, 2);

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
            dc.DrawRoundedRectangle(innerBrush, null, new Rect(12, 23, 8, 2.2), 1, 1);
        }

        var rtb = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }
}
