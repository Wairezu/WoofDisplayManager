using System.Windows.Controls;
using System.Windows.Input;
using WoofDisplayManager.App.ViewModels;

namespace WoofDisplayManager.App.Views;

public partial class FansView : UserControl
{
    public FansView()
    {
        InitializeComponent();
    }

    private void OnCurveModified(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel mainVm)
        {
            mainVm.Fans.NotifyCurvePointsEdited();
        }
    }

    private void OnRenameTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel mainVm)
            return;

        if (e.Key == Key.Enter)
        {
            mainVm.Fans.ConfirmRenameChannelCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            mainVm.Fans.CancelRenameChannelCommand.Execute(null);
            e.Handled = true;
        }
    }
}
