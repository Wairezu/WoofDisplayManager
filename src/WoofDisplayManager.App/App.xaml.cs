using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using WoofDisplayManager.App.Helpers;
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
    private HardwareMonitorService? _hardwareService;
    private FanControllerService? _fanControllerService;
    private OpenRgbService? _openRgbService;
    private FpsMonitorService? _fpsService;
    private MediaSmtcService? _mediaService;
    private WeatherService? _weatherService;
    private UpdateService? _updateService;
    private IFrameRenderer? _renderer;
    private DisplayService? _displayService;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private TaskbarIcon? _trayIcon;
    private bool _isExiting;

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
        _hardwareService = new HardwareMonitorService();
        _fanControllerService = new FanControllerService(_configService, _hardwareService);
        _fpsService = new FpsMonitorService(_configService);
        _mediaService = new MediaSmtcService();
        _weatherService = new WeatherService(_configService);
        _openRgbService = new OpenRgbService(_configService, _hardwareService, _mediaService);
        _updateService = new UpdateService();

        _renderer = new LcdFrameRenderer(_hardwareService, _fpsService, _mediaService, _weatherService);
        _displayService = new DisplayService(
            _configService,
            _renderer,
            () => AutoSwitchService.ResolveEffectiveMode(
                _configService.Current,
                _fpsService.Current,
                _mediaService.Current,
                DateTime.UtcNow));

        _mediaService.MediaChanged += (_, _) => _displayService.RequestImmediateRefresh();
        _weatherService.WeatherUpdated += (_, _) => _displayService.RequestImmediateRefresh();

        _mainViewModel = new MainViewModel(
            _configService,
            _displayService,
            _hardwareService,
            _fpsService,
            _mediaService,
            _weatherService,
            _fanControllerService,
            _openRgbService,
            _updateService,
            ExitApplicationAsync,
            Dispatcher);

        _mainWindow = new MainWindow(_mainViewModel, _configService, _displayService, () => _isExiting);
        _mainWindow.Icon = TrayIconHelper.CreateAppIcon();

        InitializeTrayIcon();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _hardwareService.Start();
        _fanControllerService.Start();
        _fpsService.Start();
        _weatherService.Start();
        await _mediaService.StartAsync();
        _openRgbService.Start();
        _displayService.Start();

        bool startMinimized = e.Args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-m", StringComparison.OrdinalIgnoreCase));

        if (startMinimized)
        {
            _displayService.IsPreviewActive = false;
        }
        else
        {
            ShowMainWindow();
        }

        if (_configService.Current.General.AutoCheckUpdates)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(6));
                if (!_isExiting && _mainViewModel is not null)
                {
                    await Dispatcher.InvokeAsync(() => _mainViewModel.CheckForUpdatesAsync());
                }
            });
        }
    }

    private void InitializeTrayIcon()
    {
        var contextMenu = new ContextMenu();

        var openItem = new MenuItem { Header = "Apri WoofDisplayManager", FontWeight = FontWeights.SemiBold };
        openItem.Click += (_, _) => ShowMainWindow();
        contextMenu.Items.Add(openItem);
        contextMenu.Items.Add(new Separator());

        var autoItem = new MenuItem { Header = "Modalità: Auto-Switch" };
        autoItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("Auto");
        contextMenu.Items.Add(autoItem);

        var gamingItem = new MenuItem { Header = "Modalità: Gaming & Risorse" };
        gamingItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("GamingResources");
        contextMenu.Items.Add(gamingItem);

        var musicItem = new MenuItem { Header = "Modalità: Musica (Now Playing)" };
        musicItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("MusicNowPlaying");
        contextMenu.Items.Add(musicItem);

        var ambientItem = new MenuItem { Header = "Modalità: Ambient & Meteo" };
        ambientItem.Click += (_, _) => _mainViewModel?.SetQuickModeCommand.Execute("AmbientWeather");
        contextMenu.Items.Add(ambientItem);

        contextMenu.Items.Add(new Separator());

        var exitItem = new MenuItem { Header = "Esci" };
        exitItem.Click += async (_, _) => await ExitApplicationAsync();
        contextMenu.Items.Add(exitItem);

        _trayIcon = new TaskbarIcon
        {
            IconSource = TrayIconHelper.CreateAppIcon(),
            ToolTipText = "WoofDisplayManager — Thermalright 360 LCD",
            ContextMenu = contextMenu
        };

        _trayIcon.TrayMouseDoubleClick += (_, _) => ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null || _displayService is null)
            return;

        if (!_mainWindow.IsVisible)
            _mainWindow.Show();

        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

        _mainWindow.Activate();
        _displayService.IsPreviewActive = true;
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
        if (_isExiting)
            return;

        _isExiting = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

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

        _mediaService?.Dispose();
        _weatherService?.Dispose();
        _updateService?.Dispose();
        _renderer?.Dispose();
        _trayIcon?.Dispose();
        _mainWindow?.Close();

        try { _singleInstanceMutex?.ReleaseMutex(); } catch { /* ignore */ }
        _singleInstanceMutex?.Dispose();

        Shutdown(0);
    }
}
