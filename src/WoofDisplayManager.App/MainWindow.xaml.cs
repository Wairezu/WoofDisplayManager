using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using WoofDisplayManager.App.ViewModels;
using WoofDisplayManager.Core.Display;
using WoofDisplayManager.Core.Services;
using Wpf.Ui.Controls;

namespace WoofDisplayManager.App;

public partial class MainWindow : FluentWindow
{
    private const uint WmDropFiles = 0x0233;
    private const uint WmDeviceChange = 0x0219;
    private const uint WmCopyData = 0x004A;
    private const uint WmCopyGlobalData = 0x0049;
    private const uint MsgFltAllow = 1;

    private readonly MainViewModel _viewModel;
    private readonly ConfigService _configService;
    private readonly DisplayService _displayService;
    private readonly Func<bool> _isExitingProvider;
    private readonly Func<Task> _exitAppAsync;
    private HwndSource? _hwndSource;

    public MainWindow(
        MainViewModel viewModel,
        ConfigService configService,
        DisplayService displayService,
        Func<bool> isExitingProvider,
        Func<Task> exitAppAsync)
    {
        InitializeComponent();
        DataContext = viewModel;
        _viewModel = viewModel;
        _configService = configService;
        _displayService = displayService;
        _isExitingProvider = isExitingProvider;
        _exitAppAsync = exitAppAsync;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
        if (_hwndSource is null)
            return;

        IntPtr hwnd = _hwndSource.Handle;
        if (hwnd != IntPtr.Zero)
        {
            // Allow Drag & Drop messages from medium-integrity Explorer into elevated WoofDisplayHub (UIPI bypass)
            ChangeWindowMessageFilterEx(hwnd, WmDropFiles, MsgFltAllow, IntPtr.Zero);
            ChangeWindowMessageFilterEx(hwnd, WmCopyData, MsgFltAllow, IntPtr.Zero);
            ChangeWindowMessageFilterEx(hwnd, WmCopyGlobalData, MsgFltAllow, IntPtr.Zero);
            DragAcceptFiles(hwnd, true);
        }

        _hwndSource.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)WmDropFiles && wParam != IntPtr.Zero)
        {
            var files = ExtractDroppedFiles(wParam);
            if (files.Count > 0)
            {
                _viewModel.ApplyDroppedFiles(files);
            }

            handled = true;
        }
        else if (msg == (int)WmDeviceChange)
        {
            _viewModel.NotifyHardwareDeviceChanged();
        }

        return IntPtr.Zero;
    }

    private static List<string> ExtractDroppedFiles(IntPtr hDrop)
    {
        var results = new List<string>();
        try
        {
            uint fileCount = DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
            for (uint i = 0; i < fileCount; i++)
            {
                uint charLen = DragQueryFile(hDrop, i, null, 0);
                if (charLen == 0)
                    continue;

                var sb = new StringBuilder((int)charLen + 1);
                if (DragQueryFile(hDrop, i, sb, (uint)sb.Capacity) > 0)
                {
                    results.Add(sb.ToString());
                }
            }
        }
        finally
        {
            DragFinish(hDrop);
        }

        return results;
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

    private bool _isCloseDialogOpen;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_isExitingProvider())
        {
            base.OnClosing(e);
            return;
        }

        // Always cancel raw WM_CLOSE first and evaluate/open the confirmation dialog
        // on the next dispatcher frame so WPF-UI FluentWindow is not mid-WM_CLOSE when ShowDialog runs.
        e.Cancel = true;

        if (_isCloseDialogOpen)
            return;

        Dispatcher.BeginInvoke(HandleCloseRequest, System.Windows.Threading.DispatcherPriority.Normal);
    }

    private void HandleCloseRequest()
    {
        if (_isExitingProvider() || _isCloseDialogOpen)
            return;

        var decision = CloseDecisionHandler.EvaluateWindowCloseRequest(
            _configService.Current.General.CloseBehavior,
            isExplicitExit: false);

        if (decision.ShowConfirmationDialog)
        {
            _isCloseDialogOpen = true;
            try
            {
                if (!IsVisible)
                    Show();
                if (WindowState == WindowState.Minimized)
                    WindowState = WindowState.Normal;
                Activate();

                var dialog = new CloseConfirmWindow
                {
                    Owner = IsVisible ? this : null,
                    WindowStartupLocation = IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
                };
                dialog.ShowDialog();

                decision = CloseDecisionHandler.ResolveDialogChoice(dialog.SelectedChoice, dialog.DontAskAgain);
                if (decision.PersistedBehaviorUpdate.HasValue)
                {
                    var updated = decision.PersistedBehaviorUpdate.Value;
                    _configService.Update(c => c.General.CloseBehavior = updated);
                }
            }
            finally
            {
                _isCloseDialogOpen = false;
            }
        }

        if (decision.MinimizeToTray)
        {
            MinimizeToBackground();
        }
        else if (decision.ExitApplication)
        {
            _ = _exitAppAsync();
        }
    }

    public void MinimizeToBackground()
    {
        _displayService.IsPreviewActive = false;
        ShowInTaskbar = false;
        Hide();
        GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_hwndSource is not null)
        {
            if (_hwndSource.Handle != IntPtr.Zero)
                DragAcceptFiles(_hwndSource.Handle, false);

            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        base.OnClosed(e);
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
            _viewModel.OnWindowRestored();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeWindowMessageFilterEx(
        IntPtr hWnd,
        uint msg,
        uint action,
        IntPtr changeInfo);

    [DllImport("shell32.dll")]
    private static extern void DragAcceptFiles(
        IntPtr hWnd,
        [MarshalAs(UnmanagedType.Bool)] bool fAccept);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint DragQueryFile(
        IntPtr hDrop,
        uint iFile,
        StringBuilder? lpszFile,
        uint cch);

    [DllImport("shell32.dll")]
    private static extern void DragFinish(IntPtr hDrop);
}
