using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using WoofDisplayManager.App.Helpers;
using WoofDisplayManager.Core.Services;
using Wpf.Ui.Controls;

namespace WoofDisplayManager.App;

public partial class CloseConfirmWindow : FluentWindow
{
    public CloseDialogChoice SelectedChoice { get; private set; } = CloseDialogChoice.Cancel;
    public bool DontAskAgain => DontAskAgainCheckBox.IsChecked == true;

    public CloseConfirmWindow()
    {
        InitializeComponent();
        var icon = TrayIconHelper.LoadAppIcon();
        Icon = icon;
        AppLogoImage.Source = icon;
        Loaded += (_, _) =>
        {
            Activate();
            MinimizeButton.Focus();
        };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            FinishDialog(CloseDialogChoice.Cancel, dialogResult: false);
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnExitClicked(object sender, RoutedEventArgs e)
        => FinishDialog(CloseDialogChoice.Exit, dialogResult: true);

    private void OnMinimizeClicked(object sender, RoutedEventArgs e)
        => FinishDialog(CloseDialogChoice.MinimizeToTray, dialogResult: true);

    private void OnCancelClicked(object sender, RoutedEventArgs e)
        => FinishDialog(CloseDialogChoice.Cancel, dialogResult: false);

    private void FinishDialog(CloseDialogChoice choice, bool dialogResult)
    {
        SelectedChoice = choice;
        if (ComponentDispatcher.IsThreadModal)
        {
            DialogResult = dialogResult;
        }
        else
        {
            Close();
        }
    }
}
