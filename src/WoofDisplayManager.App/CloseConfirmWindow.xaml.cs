using System.Windows;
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
        Loaded += (_, _) => MinimizeButton.Focus();
    }

    private void OnExitClicked(object sender, RoutedEventArgs e)
    {
        SelectedChoice = CloseDialogChoice.Exit;
        DialogResult = true;
        Close();
    }

    private void OnMinimizeClicked(object sender, RoutedEventArgs e)
    {
        SelectedChoice = CloseDialogChoice.MinimizeToTray;
        DialogResult = true;
        Close();
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e)
    {
        SelectedChoice = CloseDialogChoice.Cancel;
        DialogResult = false;
        Close();
    }
}
