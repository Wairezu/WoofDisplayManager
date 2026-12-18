using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using WoofDisplayManager.App.ViewModels;

namespace WoofDisplayManager.App.Views;

public partial class FansView : UserControl
{
    private FansViewModel? _wiredFansVm;

    public FansView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_wiredFansVm is not null)
        {
            _wiredFansVm.RenameEditorOpened -= OnRenameEditorOpened;
            _wiredFansVm = null;
        }

        if (DataContext is MainViewModel mainVm)
        {
            _wiredFansVm = mainVm.Fans;
            _wiredFansVm.RenameEditorOpened += OnRenameEditorOpened;
        }
    }

    private void OnRenameEditorOpened(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            FanRenameTextBox.Focus();
            FanRenameTextBox.SelectAll();
        }, DispatcherPriority.Input);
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
