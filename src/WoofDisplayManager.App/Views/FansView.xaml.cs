using System.Windows.Controls;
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
}
