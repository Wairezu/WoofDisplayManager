using System.ComponentModel;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using WoofDisplayManager.App.ViewModels;
using WoofDisplayManager.Core.Display;
using WoofDisplayManager.Core.Services;
using Wpf.Ui.Controls;

namespace WoofDisplayManager.App;

public partial class MainWindow : FluentWindow
{
    private readonly ConfigService _configService;
    private readonly DisplayService _displayService;
    private readonly Func<bool> _isExitingProvider;

    public MainWindow(
        MainViewModel viewModel,
        ConfigService configService,
        DisplayService displayService,
        Func<bool> isExitingProvider)
    {
        InitializeComponent();
        DataContext = viewModel;
        _configService = configService;
        _displayService = displayService;
        _isExitingProvider = isExitingProvider;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // Prevent WPF ScrollViewer/ListBox from consuming Home/End when the user is not editing text,
        // avoiding interference with external global hotkeys (e.g. Discord Mute/Deafen on Home).
        if (e.Key == Key.Home && Keyboard.FocusedElement is not TextBoxBase)
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExitingProvider() && _configService.Current.General.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            _displayService.IsPreviewActive = false;
            Hide();
            GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized)
        {
            _displayService.IsPreviewActive = false;
        }
        else if (IsVisible)
        {
            _displayService.IsPreviewActive = true;
        }
    }
}
