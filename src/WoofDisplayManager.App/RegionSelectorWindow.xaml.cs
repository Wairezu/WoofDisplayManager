using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WoofDisplayManager.Core.Rendering;

namespace WoofDisplayManager.App;

/// <summary>
/// Transparent multi-monitor Windows Snipping Tool style overlay that lets the user drag
/// a Lemon Yellow rectangle (with optional 4:3 aspect-ratio lock) and converts WPF DIPs
/// accurately into physical desktop pixel coordinates for Win32 BitBlt capture.
/// </summary>
public partial class RegionSelectorWindow : Window
{
    private Point _dragAnchorDip;
    private bool _isDragging;
    private ScreenRegionRect _currentRegionDip;

    public ScreenRegionRect? SelectedPhysicalRegion { get; private set; }
    public bool LockAspect4By3Result => Lock4By3CheckBox.IsChecked == true;

    public RegionSelectorWindow(bool initialLockAspect4By3)
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        FullScreenRectGeometry.Rect = new Rect(0, 0, Width, Height);
        Lock4By3CheckBox.IsChecked = initialLockAspect4By3;

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
        };
    }

    private void OnToolbarMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Keep clicks on the top floating toolbar from starting a selection drag
        e.Handled = true;
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            SelectedPhysicalRegion = null;
            DialogResult = false;
            Close();
            e.Handled = true;
        }
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        SelectedPhysicalRegion = null;
        DialogResult = false;
        Close();
    }

    private void OnCanvasMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragAnchorDip = e.GetPosition(RootGrid);
        _isDragging = true;
        RootGrid.CaptureMouse();

        SelectionBorderRect.Visibility = Visibility.Visible;
        CoordsBadge.Visibility = Visibility.Visible;
        UpdateSelectionVisual(_dragAnchorDip);
    }

    private void OnCanvasMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
            return;

        UpdateSelectionVisual(e.GetPosition(RootGrid));
    }

    private void OnCanvasMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
            return;

        _isDragging = false;
        RootGrid.ReleaseMouseCapture();
        UpdateSelectionVisual(e.GetPosition(RootGrid));

        var physical = ConvertLocalDipRectToPhysicalScreen(_currentRegionDip);
        if (physical.Width >= 16 && physical.Height >= 16)
        {
            SelectedPhysicalRegion = physical;
            DialogResult = true;
            Close();
        }
        else
        {
            SelectionBorderRect.Visibility = Visibility.Collapsed;
            CoordsBadge.Visibility = Visibility.Collapsed;
            SelectionCutoutGeometry.Rect = new Rect(0, 0, 0, 0);
        }
    }

    private void UpdateSelectionVisual(Point currentDip)
    {
        bool lock43 = Lock4By3CheckBox.IsChecked == true;
        _currentRegionDip = ScreenCastGeometry.ComputeSelectionRegion(
            _dragAnchorDip.X,
            _dragAnchorDip.Y,
            currentDip.X,
            currentDip.Y,
            lock43,
            0,
            0,
            RootGrid.ActualWidth > 0 ? RootGrid.ActualWidth : Width,
            RootGrid.ActualHeight > 0 ? RootGrid.ActualHeight : Height);

        var rect = new Rect(_currentRegionDip.X, _currentRegionDip.Y, _currentRegionDip.Width, _currentRegionDip.Height);
        SelectionCutoutGeometry.Rect = rect;

        Canvas.SetLeft(SelectionBorderRect, rect.Left);
        Canvas.SetTop(SelectionBorderRect, rect.Top);
        SelectionBorderRect.Width = rect.Width;
        SelectionBorderRect.Height = rect.Height;

        var phys = ConvertLocalDipRectToPhysicalScreen(_currentRegionDip);
        CoordsBadgeText.Text = $"{phys.X}, {phys.Y} — {phys.Width}×{phys.Height}";

        double badgeX = Math.Clamp(rect.Left, 8, Math.Max(8, Width - 190));
        double badgeY = rect.Top >= 36 ? rect.Top - 30 : Math.Min(Height - 34, rect.Bottom + 8);
        Canvas.SetLeft(CoordsBadge, badgeX);
        Canvas.SetTop(CoordsBadge, badgeY);
    }

    private ScreenRegionRect ConvertLocalDipRectToPhysicalScreen(ScreenRegionRect localDip)
    {
        Point topLeftScreen = RootGrid.PointToScreen(new Point(localDip.X, localDip.Y));
        Point bottomRightScreen = RootGrid.PointToScreen(new Point(localDip.X + localDip.Width, localDip.Y + localDip.Height));

        int px = (int)Math.Round(topLeftScreen.X);
        int py = (int)Math.Round(topLeftScreen.Y);
        int pw = Math.Max(0, (int)Math.Round(bottomRightScreen.X - topLeftScreen.X));
        int ph = Math.Max(0, (int)Math.Round(bottomRightScreen.Y - topLeftScreen.Y));

        return new ScreenRegionRect(px, py, pw, ph);
    }
}
