using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App;

/// <summary>
/// Non-intrusive, focus-safe (WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW) bottom-right toast popup
/// warning when a wireless controller, mouse, keyboard, or headset drops below the configured threshold.
/// Inherits colors and corner style from the active unified Theme &amp; Style + user accent/LED color.
/// </summary>
public partial class BatteryAlertWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExNoActivate = 0x08000000L;
    private const long WsExToolWindow = 0x00000080L;

    private readonly DispatcherTimer _autoCloseTimer;
    private bool _isClosingWithFade;

    public BatteryAlertWindow(
        WirelessDeviceBatteryInfo device,
        BatteryAlertPopupStyle style,
        string headerLabel,
        string messageText)
    {
        InitializeComponent();

        ApplyThemeStyle(device, style, headerLabel, messageText);

        Loaded += OnWindowLoaded;

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            FadeOutAndClose();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            long exStyle = GetWindowLongPtrCompat(hwnd, GwlExStyle).ToInt64();
            exStyle |= WsExNoActivate | WsExToolWindow;
            SetWindowLongPtrCompat(hwnd, GwlExStyle, new IntPtr(exStyle));
        }
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - ActualWidth - 14;
        Top = workArea.Bottom - ActualHeight - 14;

        Opacity = 0;
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(OpacityProperty, fadeIn);
        _autoCloseTimer.Start();
    }

    private void ApplyThemeStyle(
        WirelessDeviceBatteryInfo device,
        BatteryAlertPopupStyle style,
        string headerLabel,
        string messageText)
    {
        var cardBrush = BrushFromHex(style.CardBackgroundHex, "#1C152B");
        var borderBrush = BrushFromHex(style.BorderHex, "#F4F738");
        var accentBrush = BrushFromHex(style.PrimaryAccentHex, "#F4F738");
        var secondaryBrush = BrushFromHex(style.SecondaryAccentHex, "#B56BFF");
        var textBrush = BrushFromHex(style.TextPrimaryHex, "#F7F5FF");
        var mutedBrush = BrushFromHex(style.TextMutedHex, "#B6ACD0");
        var trackBrush = BrushFromHex(style.TrackHex, "#2B1F44");
        var badgeFgBrush = BrushFromHex(style.BadgeForegroundHex, "#120E1B");

        var fontFamily = !string.IsNullOrWhiteSpace(style.PrimaryFontFamily)
            ? new FontFamily($"{style.PrimaryFontFamily}, Segoe UI")
            : (style.UseMonospace
                ? new FontFamily("Consolas, Courier New, Segoe UI")
                : new FontFamily("Segoe UI"));

        OuterCard.Background = cardBrush;
        OuterCard.BorderBrush = borderBrush;
        OuterCard.CornerRadius = new CornerRadius(style.CornerRadius);

        IconCircle.Background = BrushFromHex(style.BackgroundHex, "#120E1B");
        IconCircle.BorderBrush = secondaryBrush;
        DeviceIconText.Text = device.KindGlyph;

        HeaderTagText.Text = headerLabel.ToUpperInvariant();
        HeaderTagText.Foreground = secondaryBrush;
        HeaderTagText.FontFamily = fontFamily;

        DeviceNameText.Text = device.Name;
        DeviceNameText.Foreground = textBrush;
        DeviceNameText.FontFamily = fontFamily;

        PercentBadge.Background = device.BatteryPercent <= 10
            ? BrushFromHex("#EF4444", "#EF4444")
            : accentBrush;
        PercentBadgeText.Text = $"{Math.Clamp(device.BatteryPercent, 0, 100)}%";
        PercentBadgeText.Foreground = device.BatteryPercent <= 10 ? Brushes.White : badgeFgBrush;
        PercentBadgeText.FontFamily = fontFamily;

        ProgressTrack.Background = trackBrush;
        ProgressFill.Background = device.BatteryPercent <= 10
            ? BrushFromHex("#EF4444", "#EF4444")
            : accentBrush;

        // Calculate fill width relative to inner track width (~308px)
        double frac = Math.Clamp(device.BatteryPercent, 0, 100) / 100.0;
        ProgressFill.Width = Math.Max(8.0, 308.0 * frac);

        MessageText.Text = messageText;
        MessageText.Foreground = mutedBrush;
        MessageText.FontFamily = fontFamily;
    }

    private void OnCardClicked(object sender, MouseButtonEventArgs e)
    {
        _autoCloseTimer.Stop();
        FadeOutAndClose();
    }

    private void FadeOutAndClose()
    {
        if (_isClosingWithFade)
            return;
        _isClosingWithFade = true;

        var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(260));
        fadeOut.Completed += (_, _) =>
        {
            try { Close(); } catch { /* ignore */ }
        };
        BeginAnimation(OpacityProperty, fadeOut);
    }

    private static SolidColorBrush BrushFromHex(string hex, string fallback)
    {
        try
        {
            var col = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(col);
            b.Freeze();
            return b;
        }
        catch
        {
            var col = (Color)ColorConverter.ConvertFromString(fallback);
            var b = new SolidColorBrush(col);
            b.Freeze();
            return b;
        }
    }

    private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex) =>
        IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
        IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
