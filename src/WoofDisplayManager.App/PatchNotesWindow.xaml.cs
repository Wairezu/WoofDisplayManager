using System.Windows;
using WoofDisplayManager.App.Controls;
using WoofDisplayManager.App.Helpers;
using Wpf.Ui.Controls;

namespace WoofDisplayManager.App;

public partial class PatchNotesWindow : FluentWindow
{
    public PatchNotesWindow(string version, string title, string notesBody)
    {
        InitializeComponent();
        Icon = TrayIconHelper.LoadAppIcon();
        Title = title;
        ModalTitleBar.Title = title;
        VersionBadgeText.Text = $"v{version}";
        HeaderTitleText.Text = title;

        MarkdownNotesViewer.RenderInto(NotesContentPanel, notesBody, compact: false);
        Loaded += (_, _) => NotesScrollViewer.ScrollToTop();
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }
}
