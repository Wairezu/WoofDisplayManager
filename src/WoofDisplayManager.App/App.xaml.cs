using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using WoofDisplayManager.App.Helpers;
using WoofDisplayManager.App.Services;
using WoofDisplayManager.App.ViewModels;
using WoofDisplayManager.Core.Display;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Global\WoofDisplayManager_SingleInstance_v1";

    private Mutex? _singleInstanceMutex;
    private ConfigService? _configService;
    private LocalizationService? _localizationService;
    private ThemeService? _themeService;
    private HardwareMonitorService? _hardwareService;
    private FanControllerService? _fanControllerService;
    private OpenRgbService? _openRgbService;
    private FpsMonitorService? _fpsService;
    private MediaSmtcService? _mediaService;
    private AudioSpectrumService? _audioSpectrumService;
    private ScreenCaptureService? _screenCaptureService;
    private WirelessBatteryService? _wirelessBatteryService;
    private WirelessSmartNotificationService? _wirelessNotificationService;
    private WeatherService? _weatherService;
    private UpdateService? _updateService;
    private IFrameRenderer? _renderer;
    private DisplayService? _displayService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private TaskbarIcon? _trayIcon;
    private BatteryAlertWindow? _activeBatteryPopup;
    private int _isExitingFlag;
    private bool _isExiting => Volatile.Read(ref _isExitingFlag) != 0;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }

        _configService = new ConfigService();
        _localizationService = new LocalizationService();
        _themeService = new ThemeService();

        // Automatically keep Windows Task Scheduler auto-start synced after updates & clean legacy tasks
        _ = Task.Run(() => StartupTaskService.EnsureStartupTaskSynced(_configService.Current.General.StartWithWindows));

        // Apply saved language and app color mode (WOOF Original by default, or Follow LCD Theme)
        _localizationService.ApplyLanguage(_configService.Current.General.Language);
        _themeService.ApplyAppColorMode(
            _configService.Current.General.ColorMode,
            _configService.Current.Display.ThemeStyle,
            _configService.Current.Display.AccentColorHex);

        _hardwareService = new HardwareMonitorService(() => _configService.Current.General.SensorPollIntervalMs);
        _fpsService = new FpsMonitorService(_configService);
        _fanControllerService = new FanControllerService(_configService, _hardwareService, () => _fpsService.Current);
        _mediaService = new MediaSmtcService();
        _audioSpectrumService = new AudioSpectrumService();
        _screenCaptureService = new ScreenCaptureService();
        _wirelessBatteryService = new WirelessBatteryService(_configService);
        _wirelessNotificationService = new WirelessSmartNotificationService(
            _configService,
            _wirelessBatteryService,
            () => _fpsService.Current.IsGameActive);
        _weatherService = new WeatherService(_configService);
        _openRgbService = new OpenRgbService(_configService, _hardwareService, _mediaService);
        _updateService = new UpdateService();

        _renderer = new LcdFrameRenderer(
            _hardwareService,
            _fpsService,
            _mediaService,
            _weatherService,
            _audioSpectrumService,
            _screenCaptureService);

        _displayService = new DisplayService(
            _configService,
            _renderer,
            () => AutoSwitchService.ResolveEffectiveMode(
                _configService.Current,
                _fpsService.Current,
                _mediaService.Current,
                DateTime.UtcNow),
            isMusicPlayingProvider: () => _mediaService.Current.IsPlaying,
            onAudioCaptureActiveChanged: active => _audioSpectrumService.SetCaptureActive(active),
            onScreenCaptureActiveChanged: active => _screenCaptureService.SetCaptureActive(active));

        _mediaService.MediaChanged += (_, _) => _displayService.RequestImmediateRefresh();
        _weatherService.WeatherUpdated += (_, _) => _displayService.RequestImmediateRefresh();
        _wirelessNotificationService.NotificationRaised += (_, notif) => ShowWirelessSmartNotificationPopup(notif);

        _mainViewModel = new MainViewModel(
            _configService,
            _displayService,
            _hardwareService,
            _fpsService,
            _mediaService,
            _weatherService,
            _fanControllerService,
            _openRgbService,
            _screenCaptureService,
            _wirelessBatteryService,
            _updateService,
            _localizationService,
            _themeService,
            ShowBatteryAlertPopup,
            ExitApplicationAsync,
            Dispatcher);

        _mainWindow = new MainWindow(
            _mainViewModel,
            _configService,
            _displayService,
            () => Volatile.Read(ref _isExitingFlag) != 0,
            ExitApplicationAsync);
        _mainWindow.Icon = TrayIconHelper.LoadAppIcon();

        InitializeTrayIcon();
        _localizationService.LanguageChanged += (_, _) => RebuildTrayMenu();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SessionEnding += OnSessionEnding;

        _hardwareService.Start();
        _fpsService.Start();
        _fanControllerService.Start();
        _weatherService.Start();
        await _mediaService.StartAsync();
        _openRgbService.Start();
        _wirelessNotificationService.Start();
        _wirelessBatteryService.Start();
        _displayService.Start();

        bool startMinimized = e.Args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-m", StringComparison.OrdinalIgnoreCase));

        if (startMinimized)
        {
            _mainWindow.ShowInTaskbar = false;
            _displayService.IsPreviewActive = false;
        }
        else
        {
            ShowMainWindow();
            _ = TryShowPostUpdatePatchNotesAsync();
        }

        if (_configService.Current.General.AutoCheckUpdates)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(6));
                if (!_isExiting && _mainViewModel is not null)
                {
                    await Dispatcher.InvokeAsync(() => _mainViewModel.CheckForUpdatesAutomaticAsync());
                }
            });
        }
    }

    public void ShowWirelessSmartNotificationPopup(WirelessSmartNotification notification)
    {
        if (_isExiting || _configService is null || _localizationService is null)
            return;

        string lang = _configService.Current.General.Language;
        var info = new WirelessDeviceBatteryInfo(
            DeviceId: notification.StableDeviceId,
            Name: notification.DeviceDisplayName,
            Kind: notification.DeviceKind,
            BatteryPercent: notification.BatteryPercent ?? (notification.Kind == WirelessNotificationKind.ChargeComplete ? 100 : 0),
            IsCharging: notification.Kind == WirelessNotificationKind.ChargeComplete,
            Source: "WOOF Wireless");

        ShowToastWindowCore(info, notification.GetTitle(lang), notification.GetBody(lang));
    }

    public void ShowBatteryAlertPopup(WirelessDeviceBatteryInfo device)
    {
        if (_isExiting || _configService is null || _localizationService is null)
            return;

        string header = _localizationService.GetString("Str_BatteryPopupHeader", "Batteria Wireless Scarica");
        string msgFmt = _localizationService.GetString(
            "Str_BatteryPopupBodyFormat",
            "Batteria al {0}% — Ricordati di metterlo in carica.");
        string body = string.Format(msgFmt, Math.Clamp(device.BatteryPercent, 0, 100));
        ShowToastWindowCore(device, header, body);
    }

    private void ShowToastWindowCore(WirelessDeviceBatteryInfo device, string header, string body)
    {
        if (_isExiting || _configService is null)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            if (_isExiting)
                return;

            try
            {
                if (_activeBatteryPopup is not null)
                {
                    try { _activeBatteryPopup.Close(); } catch { /* ignore */ }
                    _activeBatteryPopup = null;
                }

                var cfg = _configService.Current;
                var style = BatteryAlertPopupStyle.Resolve(
                    cfg.Display.ThemeStyle,
                    cfg.Display.AccentColorHex,
                    cfg.Argb.StaticColorHex);

                var popup = new BatteryAlertWindow(device, style, header, body);
                popup.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_activeBatteryPopup, popup))
                        _activeBatteryPopup = null;
                };
                _activeBatteryPopup = popup;
                popup.Show();
            }
            catch
            {
                // Never crash UI on optional toast failure
            }
        });
    }

    private bool _patchNotesCheckedThisSession;

    private async Task TryShowPostUpdatePatchNotesAsync()
    {
        if (_patchNotesCheckedThisSession || _configService is null || _mainViewModel is null || _updateService is null || _localizationService is null)
            return;

        string currentVersion = _mainViewModel.AppVersionRaw;
        string lastSeen = _configService.Current.General.LastSeenAppVersion;

        if (!UpdateService.ShouldShowPatchNotesModal(currentVersion, lastSeen))
        {
            _patchNotesCheckedThisSession = true;
            return;
        }

        _patchNotesCheckedThisSession = true;

        // 1. Prefer release notes saved locally right before auto-update restart
        string? notes = null;
        if (string.Equals(
                UpdateService.NormalizeVersion(_configService.Current.General.PendingPatchNotesVersion),
                UpdateService.NormalizeVersion(currentVersion),
                StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(_configService.Current.General.PendingPatchNotes))
        {
            notes = _configService.Current.General.PendingPatchNotes;
        }

        // 2. Fallback: fetch the exact tag's GitHub Release notes
        if (string.IsNullOrWhiteSpace(notes))
        {
            notes = await _updateService.FetchReleaseNotesForVersionAsync(currentVersion);
        }

        if (string.IsNullOrWhiteSpace(notes))
        {
            notes = _localizationService.GetString(
                "Str_PatchNotesFallback",
                "Aggiornamento completato con successo! Consulta il CHANGELOG o GitHub Releases per tutti i dettagli.");
        }

        if (_isExiting || _mainWindow is null || !_mainWindow.IsVisible)
            return;

        await Dispatcher.InvokeAsync(() =>
        {
            string titleFmt = _localizationService.GetString("Str_PatchNotesTitleFormat", "Novità della versione v{0}");
            string title = string.Format(titleFmt, currentVersion);
            var modal = new PatchNotesWindow(currentVersion, title, notes)
            {
                Owner = _mainWindow
            };
            modal.ShowDialog();

            _configService.Update(c =>
            {
                c.General.LastSeenAppVersion = currentVersion;
                c.General.PendingPatchNotes = string.Empty;
                c.General.PendingPatchNotesVersion = string.Empty;
            });
        });
    }

    private void InitializeTrayIcon()
    {
        if (_trayIcon is not null)
            return;

        _trayIcon = new TaskbarIcon
        {
            IconSource = TrayIconHelper.LoadAppIcon(),
            ToolTipText = _localizationService?.GetString("Str_TrayTooltip", "WOOF Display Hub")
        };

        _trayIcon.TrayMouseDoubleClick += (_, _) => ShowMainWindow();
        RebuildTrayMenu();
    }

    private void RebuildTrayMenu()
    {
        if (_trayIcon is null || _localizationService is null)
            return;

        _trayIcon.ToolTipText = _localizationService.GetString("Str_TrayTooltip", "WOOF Display Hub");

        var contextMenu = new ContextMenu();

        var openItem = new MenuItem
        {
            Header = _localizationService.GetString("Str_TrayOpen", "Apri WOOF Display Hub"),
            FontWeight = FontWeights.SemiBold
        };
        openItem.Click += (_, _) => ShowMainWindow();
        contextMenu.Items.Add(openItem);
        contextMenu.Items.Add(new Separator());

        var autoItem = new MenuItem { Header = _localizationService.GetString("Str_TrayModeAuto", "Modalità: Display automatico") };
        autoItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("Auto");
        contextMenu.Items.Add(autoItem);

        var gamingItem = new MenuItem { Header = _localizationService.GetString("Str_TrayModeGaming", "Modalità: Gaming Stats") };
        gamingItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("GamingResources");
        contextMenu.Items.Add(gamingItem);

        var musicItem = new MenuItem { Header = _localizationService.GetString("Str_TrayModeMusic", "Modalità: Music") };
        musicItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("MusicNowPlaying");
        contextMenu.Items.Add(musicItem);

        var ambientItem = new MenuItem { Header = _localizationService.GetString("Str_TrayModeAmbient", "Modalità: Ambient Weather") };
        ambientItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("AmbientWeather");
        contextMenu.Items.Add(ambientItem);

        var screenCastItem = new MenuItem { Header = _localizationService.GetString("Str_TrayModeScreenCast", "Modalità: Screen Cast") };
        screenCastItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("ScreenCast");
        contextMenu.Items.Add(screenCastItem);

        contextMenu.Items.Add(new Separator());

        var settingsItem = new MenuItem { Header = _localizationService.GetString("Str_TraySettings", "Impostazioni") };
        settingsItem.Click += (_, _) =>
        {
            ShowMainWindow();
            _mainViewModel?.SelectSectionCommand.Execute("5");
        };
        contextMenu.Items.Add(settingsItem);

        var exitItem = new MenuItem { Header = _localizationService.GetString("Str_TrayExit", "Esci") };
        exitItem.Click += async (_, _) => await ExitApplicationAsync();
        contextMenu.Items.Add(exitItem);

        _trayIcon.ContextMenu = contextMenu;
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null || _displayService is null || _isExiting)
            return;

        _mainWindow.ShowInTaskbar = true;

        if (!_mainWindow.IsVisible)
            _mainWindow.Show();

        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

        // Reliable foreground activation on Windows 10/11 when restoring from System Tray
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Activate();
        _mainWindow.Focus();
        _displayService.IsPreviewActive = true;
        _mainViewModel?.OnWindowRestored();

        if (!_patchNotesCheckedThisSession)
        {
            _ = TryShowPostUpdatePatchNotesAsync();
        }
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        // Never block Windows shutdown/logoff with a confirmation dialog.
        // Execute fast, safe hardware cleanup (BIOS fan restore, LCD clear, tray dispose).
        e.Cancel = false;
        SafeShutdownSyncForSessionEnding();
    }

    private void SafeShutdownSyncForSessionEnding()
    {
        if (Interlocked.Exchange(ref _isExitingFlag, 1) != 0)
            return;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SessionEnding -= OnSessionEnding;

        try { _fanControllerService?.RestoreDefaultFanControl(); } catch { /* ignore */ }
        try { _displayService?.HandleSystemSuspend(); } catch { /* ignore */ }
        try { _trayIcon?.Dispose(); } catch { /* ignore */ }
        try { _singleInstanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
        try { _singleInstanceMutex?.Dispose(); } catch { /* ignore */ }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        switch (e.Mode)
        {
            case PowerModes.Suspend:
                _displayService?.HandleSystemSuspend();
                _fanControllerService?.HandleSystemSuspend();
                _openRgbService?.HandleSystemSuspend();
                break;
            case PowerModes.Resume:
                _displayService?.HandleSystemResume();
                _fanControllerService?.HandleSystemResume();
                _openRgbService?.HandleSystemResume();
                break;
        }
    }

    public async Task ExitApplicationAsync()
    {
        if (Interlocked.Exchange(ref _isExitingFlag, 1) != 0)
            return;

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SessionEnding -= OnSessionEnding;

        if (_activeBatteryPopup is not null)
        {
            try { _activeBatteryPopup.Close(); } catch { /* ignore */ }
            _activeBatteryPopup = null;
        }

        _wirelessNotificationService?.Dispose();

        if (_wirelessBatteryService is not null)
        {
            await _wirelessBatteryService.StopAsync();
            _wirelessBatteryService.Dispose();
        }

        if (_fanControllerService is not null)
        {
            // Mandatory BIOS fail-safe restore BEFORE closing hardware monitor
            await _fanControllerService.StopAsync();
            _fanControllerService.Dispose();
        }

        if (_openRgbService is not null)
        {
            await _openRgbService.StopAsync();
            _openRgbService.Dispose();
        }

        if (_displayService is not null)
        {
            _displayService.IsPreviewActive = false;
            await _displayService.StopAsync();
            _displayService.Dispose();
        }

        if (_fpsService is not null)
        {
            await _fpsService.StopAsync();
            _fpsService.Dispose();
        }

        if (_hardwareService is not null)
        {
            await _hardwareService.StopAsync();
            _hardwareService.Dispose();
        }

        _screenCaptureService?.Dispose();
        _audioSpectrumService?.Dispose();
        _mediaService?.Dispose();
        _weatherService?.Dispose();
        _updateService?.Dispose();
        _themeService?.Dispose();
        _renderer?.Dispose();
        _trayIcon?.Dispose();
        _trayIcon = null;
        _mainWindow?.Close();

        try { _singleInstanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
        _singleInstanceMutex?.Dispose();

        Shutdown(0);
    }
}
