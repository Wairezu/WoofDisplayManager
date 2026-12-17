using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WoofDisplayManager.App.ViewModels;

namespace WoofDisplayManager.App.Views;

public partial class DisplayView : UserControl
{
    private static readonly SolidColorBrush LemonDropHighlightBrush = new(Color.FromRgb(0xF4, 0xF7, 0x38));

    public DisplayView()
    {
        InitializeComponent();
    }

    private void OnBgDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            SetDropZoneHighlight(true);
        }
        else
        {
            e.Effects = DragDropEffects.None;
            SetDropZoneHighlight(false);
        }

        e.Handled = true;
    }

    private void OnBgDragLeave(object sender, DragEventArgs e)
    {
        SetDropZoneHighlight(false);
    }

    private void OnBgDrop(object sender, DragEventArgs e)
    {
        SetDropZoneHighlight(false);

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && DataContext is MainViewModel vm)
        {
            string target = vm.IsDropTargetGaming ? "Gaming" : "Ambient";
            vm.ApplyBackgroundFile(target, files[0]);
        }

        e.Handled = true;
    }

    private void SetDropZoneHighlight(bool active)
    {
        if (active)
        {
            BgDropZone.BorderBrush = LemonDropHighlightBrush;
            BgDropZoneText.Foreground = LemonDropHighlightBrush;
            BgDropZoneText.Text = Application.Current?.TryFindResource("Str_DropZoneHover") as string
                ?? "Rilascia qui immagine, GIF o video";
        }
        else
        {
            BgDropZone.SetResourceReference(Border.BorderBrushProperty, "AppBorderBrush");
            BgDropZoneText.SetResourceReference(TextBlock.ForegroundProperty, "AppMutedTextBrush");
            BgDropZoneText.SetResourceReference(TextBlock.TextProperty, "Str_DropZoneHint");
        }
    }
}
