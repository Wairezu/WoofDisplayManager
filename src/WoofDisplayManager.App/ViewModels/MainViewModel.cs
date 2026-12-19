using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WoofDisplayManager.App.Helpers;
using WoofDisplayManager.App.Services;
using WoofDisplayManager.Core.Display;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App.ViewModels;

public sealed record LanguageOption(string Code, string DisplayName);
public sealed record ThemeOption(AppTheme Theme, string DisplayName);
public sealed record DisplayModeOption(DisplayMode Mode, string DisplayName);
public sealed record HudStyleOption(VisualStyle Style, string DisplayName);
public sealed record MusicAmbientStyleOption(MusicAmbientStyle Style, string DisplayName);
public sealed record ScreenCastFitOption(ScreenCastFitMode Mode, string DisplayName);
public sealed record PollIntervalOption(int Milliseconds, string DisplayName);

public sealed partial class AutoSwitchPriorityRuleItem : ObservableObject
{
    private readonly Action<AutoSwitchRuleKind, bool>? _onEnabledChanged;

    public AutoSwitchRuleKind Rule { get; }
    public bool IsToggleable => Rule != AutoSwitchRuleKind.Idle;

    [ObservableProperty] private int _priorityNumber;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    public string PriorityBadge => $"P{PriorityNumber}";

    partial void OnPriorityNumberChanged(int value) => OnPropertyChanged(nameof(PriorityBadge));

    partial void OnIsEnabledChanged(bool value)
    {
        if (IsToggleable)
            _onEnabledChanged?.Invoke(Rule, value);
    }

    public AutoSwitchPriorityRuleItem(
        AutoSwitchRuleKind rule,
        int priorityNumber,
        string title,
        bool isEnabled,
        Action<AutoSwitchRuleKind, bool>? onEnabledChanged)
    {
        Rule = rule;
        _priorityNumber = priorityNumber;
        _title = title;
        _isEnabled = isEnabled;
        _onEnabledChanged = onEnabledChanged;
    }
}

public sealed partial class MainViewModel : ObservableObject
{
    private readonly ConfigService _configService;
    private readonly DisplayService _displayService;
    private readonly HardwareMonitorService _hardwareService;
    private readonly FpsMonitorService _fpsService;
    private readonly MediaSmtcService _mediaService;
    private readonly WeatherService _weatherService;
    private readonly IScreenCaptureService _screenCaptureService;
    private readonly UpdateService _updateService;
    private readonly LocalizationService _localizationService;
    private readonly ThemeService _themeService;
    private readonly Dispatcher _dispatcher;

    private readonly Func<Task> _exitAppAsync;
    private readonly WriteableBitmap _previewLandscapeBitmap;
    private readonly WriteableBitmap _previewPortraitBitmap;
    private readonly byte[] _uiStagingBuffer = new byte[ScsiProtocol.DisplayWidth * ScsiProtocol.DisplayHeight * 4];
    private readonly object _previewCopyLock = new();
    private int _stagingWidth = ScsiProtocol.DisplayWidth;
    private int _stagingHeight = ScsiProtocol.DisplayHeight;
    private volatile bool _previewUpdatePending;
    private bool _isLoadingConfig;
    private string? _pendingUpdateDownloadUrl;
    private string? _pendingUpdateVersion;
    private DisplayDeviceInfo _lastDeviceInfo = DisplayDeviceInfo.Disconnected();

    [ObservableProperty] private WriteableBitmap _previewImage;
    [ObservableProperty] private int _themeVersion;

    public BitmapSource AppLogoImage { get; } = TrayIconHelper.LoadAppIcon();
    public FansViewModel Fans { get; }
    public ArgbViewModel Argb { get; }
    public string AppVersionRaw { get; } = GetAppVersionRaw();
    public string AppVersionShort { get; } = $"v{GetAppVersionRaw()}";
    public string AppVersionDisplay { get; } = $"WoofDisplayHub v{GetAppVersionRaw()}";

    private static string GetAppVersionRaw()
    {
        var ver = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        return ver is not null ? $"{ver.Major}.{ver.Minor}.{ver.Build}" : "0.8.0";
    }

    public ObservableCollection<LanguageOption> AvailableLanguages { get; } =
    [
        new("it", "Italiano"),
        new("en", "English")
    ];

    public ObservableCollection<DisplayModeOption> AvailableDisplayModes { get; } =
    [
        new(DisplayMode.GamingResources, "Gaming Stats"),
        new(DisplayMode.MusicNowPlaying, "Music"),
        new(DisplayMode.AmbientWeather, "Ambient Weather")
    ];

    public ObservableCollection<DisplayModeOption> AvailableManualDisplayModes { get; } =
    [
        new(DisplayMode.GamingResources, "Gaming Stats"),
        new(DisplayMode.MusicNowPlaying, "Music"),
        new(DisplayMode.AmbientWeather, "Ambient Weather"),
        new(DisplayMode.ScreenCast, "Screen Cast")
    ];

    public ObservableCollection<ThemeOption> AvailableThemes { get; } = new();
    public ObservableCollection<HudStyleOption> AvailableHudStyles { get; } = new();
    public ObservableCollection<MusicAmbientStyleOption> AvailableMusicAmbientStyles { get; } = new();
    public ObservableCollection<ScreenCastFitOption> AvailableScreenCastFits { get; } = new();
    public ObservableCollection<ScreenMonitorInfo> AvailableMonitors { get; } = new();
    public ObservableCollection<ScreenWindowInfo> AvailableWindows { get; } = new();

    public ObservableCollection<PollIntervalOption> AvailableSensorIntervals { get; } =
    [
        new(500, "500 ms"),
        new(1000, "1000 ms (1 s)"),
        new(2000, "2000 ms (2 s)")
    ];

    public ObservableCollection<AutoSwitchPriorityRuleItem> AutoSwitchRules { get; } = new();

    [ObservableProperty] private LanguageOption? _selectedLanguageOption;
    [ObservableProperty] private ThemeOption? _selectedThemeOption;
    [ObservableProperty] private DisplayModeOption? _selectedManualModeOption;
    [ObservableProperty] private DisplayModeOption? _selectedFallbackModeOption;
    [ObservableProperty] private HudStyleOption? _selectedHudStyleOption;
    [ObservableProperty] private MusicAmbientStyleOption? _selectedMusicAmbientStyleOption;
    [ObservableProperty] private ScreenCastFitOption? _selectedScreenCastFitOption;
    [ObservableProperty] private PollIntervalOption? _selectedSensorIntervalOption;

    [ObservableProperty] private int _selectedSectionIndex;
    [ObservableProperty] private string _connectionStatusText = string.Empty;
    [ObservableProperty] private string _hardwareProtocolBarText = "FBL: --  •  RGB565: LE  •  Wire: 240×320";
    [ObservableProperty] private string _testPatternButtonText = string.Empty;
    [ObservableProperty] private bool _isDisplayConnected;
    [ObservableProperty] private bool _isMockMode;
    [ObservableProperty] private DisplayMode _selectedManualMode;
    [ObservableProperty] private DisplayMode _activeDisplayMode;
    public string ActiveDisplayModeName => FormatDisplayModeName(ActiveDisplayMode);
    public bool IsScreenCastActive => ActiveDisplayMode == DisplayMode.ScreenCast;
    [ObservableProperty] private VisualStyle _selectedVisualStyle;
    [ObservableProperty] private string _accentColorHex = "#F4F738";
    [ObservableProperty] private int _brightnessPercent = 100;
    [ObservableProperty] private DisplayRotation _selectedRotation = DisplayRotation.Rotate90;
    [ObservableProperty] private bool _swapWireAxes = true;
    [ObservableProperty] private bool _invertRgb565ByteOrder;
    [ObservableProperty] private int _gifFps = 15;
    [ObservableProperty] private bool _showRamInGb = true;
    [ObservableProperty] private bool _enableRtssFpsFallback = true;
    [ObservableProperty] private string _gamingBackgroundPath = string.Empty;
    [ObservableProperty] private string _ambientBackgroundPath = string.Empty;
    [ObservableProperty] private int _backgroundOverlayOpacity = 45;
    [ObservableProperty] private bool _isDropTargetGaming;
    [ObservableProperty] private bool _isDropTargetAmbient = true;
    [ObservableProperty] private string _backgroundFeedbackMessage = string.Empty;
    [ObservableProperty] private bool _isBackgroundFeedbackError;

    // Screen Cast (Monitor / Window / Cropped Region)
    [ObservableProperty] private bool _isAutoSwitchPausedForScreenCast;
    [ObservableProperty] private ScreenCastSourceKind _screenCastSourceKind = ScreenCastSourceKind.Monitor;
    [ObservableProperty] private ScreenMonitorInfo? _selectedMonitor;
    [ObservableProperty] private ScreenWindowInfo? _selectedWindow;
    [ObservableProperty] private int _screenCastFps = 15;
    [ObservableProperty] private bool _screenCastShowCursor;
    [ObservableProperty] private bool _screenCastLockAspect4By3 = true;
    [ObservableProperty] private string _screenCastRegionSummary = "0, 0 — 640×480";

    // Auto-Switch (3 priorities + debounce + live status)
    [ObservableProperty] private bool _autoSwitchEnabled = true;
    [ObservableProperty] private bool _switchToGamingWhenGameActive = true;
    [ObservableProperty] private bool _switchToMusicWhenPlaying = true;
    [ObservableProperty] private DisplayMode _autoSwitchFallbackMode = DisplayMode.AmbientWeather;
    [ObservableProperty] private int _gameIdleGraceSeconds = 4;
    [ObservableProperty] private string _autoSwitchLiveStatusText = string.Empty;

    // Weather
    [ObservableProperty] private string _weatherCityQuery = string.Empty;
    [ObservableProperty] private string _weatherCurrentSummary = string.Empty;
    [ObservableProperty] private GeoCityResult? _selectedGeoCity;
    public ObservableCollection<GeoCityResult> CitySearchResults { get; } = new();

    // Live Telemetry Summary in UI
    [ObservableProperty] private string _liveTelemetrySummary = "CPU --°C | GPU --°C | RAM -- | FPS --";

    // General & Diagnostics
    [ObservableProperty] private bool _minimizeToTrayOnClose = true;
    [ObservableProperty] private bool _clearDisplayOnExit = true;
    [ObservableProperty] private bool _clearDisplayOnSleep = true;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private bool _startMinimizedToTray = true;
    [ObservableProperty] private bool _autoCheckUpdates = true;
    [ObservableProperty] private string _configFilePath = string.Empty;
    [ObservableProperty] private string _startupStatusMessage = string.Empty;
    [ObservableProperty] private string _diagnosticsSummary = "RAM: -- MB • LCD: -- FPS";

    // Auto-Updater state
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private double _updateDownloadProgress;
    [ObservableProperty] private string _updateStatusText = string.Empty;
    [ObservableProperty] private string _updateReleaseNotes = string.Empty;
    [ObservableProperty] private string _updateBannerText = string.Empty;

    public DisplayMode[] AvailableModes { get; } = Enum.GetValues<DisplayMode>();
    public VisualStyle[] AvailableStyles { get; } = Enum.GetValues<VisualStyle>();
    public DisplayRotation[] AvailableRotations { get; } = Enum.GetValues<DisplayRotation>();

    public string[] PresetAccentColors { get; } =
    [
        "#F4F738", "#9D4EDD", "#00D4FF", "#FF2E97", "#10B981", "#F59E0B", "#EF4444", "#F8FAFC"
    ];

    public MainViewModel(
        ConfigService configService,
        DisplayService displayService,
        HardwareMonitorService hardwareService,
        FpsMonitorService fpsService,
        MediaSmtcService mediaService,
        WeatherService weatherService,
        FanControllerService fanControllerService,
        OpenRgbService openRgbService,
        IScreenCaptureService screenCaptureService,
        UpdateService updateService,
        LocalizationService localizationService,
        ThemeService themeService,
        Func<Task> exitAppAsync,
        Dispatcher dispatcher)
    {
        _configService = configService;
        _displayService = displayService;
        _hardwareService = hardwareService;
        _fpsService = fpsService;
        _mediaService = mediaService;
        _weatherService = weatherService;
        _screenCaptureService = screenCaptureService;
        _updateService = updateService;
        _localizationService = localizationService;
        _themeService = themeService;
        _exitAppAsync = exitAppAsync;
        _dispatcher = dispatcher;

        Fans = new FansViewModel(configService, fanControllerService, dispatcher);
        Argb = new ArgbViewModel(configService, openRgbService, dispatcher);

        _previewLandscapeBitmap = new WriteableBitmap(
            ScsiProtocol.DisplayWidth,
            ScsiProtocol.DisplayHeight,
            96,
            96,
            PixelFormats.Bgra32,
            null);

        _previewPortraitBitmap = new WriteableBitmap(
            ScsiProtocol.DisplayHeight,
            ScsiProtocol.DisplayWidth,
            96,
            96,
            PixelFormats.Bgra32,
            null);

        _previewImage = _previewPortraitBitmap;

        RebuildLocalizedThemeOptions(_configService.Current.General.Theme);
        RebuildLocalizedHudStyleOptions(_configService.Current.Display.Style);
        RebuildLocalizedMusicAmbientStyleOptions(_configService.Current.Display.MusicAmbientStyle);
        RebuildLocalizedScreenCastFitOptions(_configService.Current.ScreenCast.FitMode);
        LoadFromConfig(_configService.Current);
        RefreshMonitors();
        RefreshWindows();
        RefreshLocalizedDynamicStrings();

        _displayService.DeviceInfoChanged += OnDeviceInfoChanged;
        _displayService.ActiveModeChanged += OnActiveModeChanged;
        _displayService.PreviewFrameReady += OnPreviewFrameReady;
        _hardwareService.SnapshotUpdated += OnHardwareSnapshotUpdated;
        _weatherService.WeatherUpdated += OnWeatherUpdated;
        _localizationService.LanguageChanged += (_, _) => _dispatcher.BeginInvoke(OnLanguageChangedUi);
        _themeService.ThemeChanged += (_, _) => _dispatcher.BeginInvoke(() => ThemeVersion++);

        OnDeviceInfoChanged(this, _displayService.DeviceInfo);
        OnWeatherUpdated(this, _weatherService.Current);
    }

    private void RebuildLocalizedThemeOptions(AppTheme selectedTheme)
    {
        _isLoadingConfig = true;
        try
        {
            AvailableThemes.Clear();
            AvailableThemes.Add(new ThemeOption(AppTheme.LemonViolet, _localizationService.GetString("Str_ThemeLemonViolet", "Lemon & Viola")));
            AvailableThemes.Add(new ThemeOption(AppTheme.Dark, _localizationService.GetString("Str_ThemeDark", "Scuro (Dark)")));
            AvailableThemes.Add(new ThemeOption(AppTheme.Light, _localizationService.GetString("Str_ThemeLight", "Chiaro (Light)")));
            AvailableThemes.Add(new ThemeOption(AppTheme.System, _localizationService.GetString("Str_ThemeSystem", "Sistema (Windows)")));
            AvailableThemes.Add(new ThemeOption(AppTheme.Amoled, _localizationService.GetString("Str_ThemeAmoled", "AMOLED (Pitch Black)")));
            AvailableThemes.Add(new ThemeOption(AppTheme.Midnight, _localizationService.GetString("Str_ThemeMidnight", "Midnight (Blu Notte)")));
            AvailableThemes.Add(new ThemeOption(AppTheme.WoofCyber, _localizationService.GetString("Str_ThemeWoofCyber", "Woof Cyber")));

            SelectedThemeOption = AvailableThemes.FirstOrDefault(t => t.Theme == selectedTheme) ?? AvailableThemes[0];
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    private void RebuildLocalizedHudStyleOptions(VisualStyle selectedStyle)
    {
        _isLoadingConfig = true;
        try
        {
            AvailableHudStyles.Clear();
            AvailableHudStyles.Add(new HudStyleOption(
                VisualStyle.CleanModern,
                _localizationService.GetString("Str_HudStyleClean", "Clean & Modern")));
            AvailableHudStyles.Add(new HudStyleOption(
                VisualStyle.GamingCyberpunk,
                _localizationService.GetString("Str_HudStyleCyberpunk", "Gaming / Cyberpunk")));

            SelectedHudStyleOption = AvailableHudStyles.FirstOrDefault(s => s.Style == selectedStyle)
                ?? AvailableHudStyles[0];
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    private void RebuildLocalizedMusicAmbientStyleOptions(MusicAmbientStyle selectedStyle)
    {
        _isLoadingConfig = true;
        try
        {
            AvailableMusicAmbientStyles.Clear();
            AvailableMusicAmbientStyles.Add(new MusicAmbientStyleOption(
                MusicAmbientStyle.CyberTerminal,
                _localizationService.GetString("Str_StyleCyberTerminal", "Cyber Terminal (Lemon & Violet)")));
            AvailableMusicAmbientStyles.Add(new MusicAmbientStyleOption(
                MusicAmbientStyle.OutrunSunset,
                _localizationService.GetString("Str_StyleOutrunSunset", "Outrun Sunset (Synthwave '80)")));
            AvailableMusicAmbientStyles.Add(new MusicAmbientStyleOption(
                MusicAmbientStyle.VaporNeon,
                _localizationService.GetString("Str_StyleVaporNeon", "Vapor Neon (Vinile & Neon)")));

            SelectedMusicAmbientStyleOption = AvailableMusicAmbientStyles.FirstOrDefault(s => s.Style == selectedStyle)
                ?? AvailableMusicAmbientStyles[0];
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    private void RebuildLocalizedScreenCastFitOptions(ScreenCastFitMode selectedMode)
    {
        _isLoadingConfig = true;
        try
        {
            AvailableScreenCastFits.Clear();
            AvailableScreenCastFits.Add(new ScreenCastFitOption(
                ScreenCastFitMode.Letterbox,
                _localizationService.GetString("Str_ScreenCastFitLetterbox", "Adatta (Letterbox)")));
            AvailableScreenCastFits.Add(new ScreenCastFitOption(
                ScreenCastFitMode.Crop,
                _localizationService.GetString("Str_ScreenCastFitCrop", "Riempi (Crop)")));
            AvailableScreenCastFits.Add(new ScreenCastFitOption(
                ScreenCastFitMode.Stretch,
                _localizationService.GetString("Str_ScreenCastFitStretch", "Stira (Stretch)")));

            SelectedScreenCastFitOption = AvailableScreenCastFits.FirstOrDefault(f => f.Mode == selectedMode)
                ?? AvailableScreenCastFits[1];
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    private void OnLanguageChangedUi()
    {
        RebuildLocalizedThemeOptions(_configService.Current.General.Theme);
        RebuildLocalizedHudStyleOptions(_configService.Current.Display.Style);
        RebuildLocalizedMusicAmbientStyleOptions(_configService.Current.Display.MusicAmbientStyle);
        RebuildLocalizedScreenCastFitOptions(_configService.Current.ScreenCast.FitMode);
        RebuildAutoSwitchRules(_configService.Current.AutoSwitch);
        RefreshLocalizedDynamicStrings();
    }

    private void RebuildAutoSwitchRules(AutoSwitchConfig cfg)
    {
        var ordered = AutoSwitchService.GetOrderedRules(cfg);
        AutoSwitchRules.Clear();

        for (int i = 0; i < ordered.Count; i++)
        {
            var rule = ordered[i];
            bool enabled = rule switch
            {
                AutoSwitchRuleKind.Gaming => cfg.SwitchToGamingWhenGameActive,
                AutoSwitchRuleKind.Music => cfg.SwitchToMusicWhenPlaying,
                _ => true
            };

            var item = new AutoSwitchPriorityRuleItem(
                rule,
                priorityNumber: i + 1,
                title: GetLocalizedRuleTitle(rule, cfg.FallbackMode),
                isEnabled: enabled,
                onEnabledChanged: OnAutoSwitchRuleToggled)
            {
                CanMoveUp = i > 0,
                CanMoveDown = i < ordered.Count - 1
            };

            AutoSwitchRules.Add(item);
        }
    }

    private string GetLocalizedRuleTitle(AutoSwitchRuleKind rule, DisplayMode fallbackMode) => rule switch
    {
        AutoSwitchRuleKind.Gaming => _localizationService.GetString("Str_AutoSwitchRuleGaming", "Gioco in esecuzione → Gaming Stats"),
        AutoSwitchRuleKind.Music => _localizationService.GetString("Str_AutoSwitchRuleMusic", "Musica in riproduzione (SMTC) → Music"),
        _ => $"{_localizationService.GetString("Str_AutoSwitchRuleIdle", "Idle / Fallback →")} {FormatDisplayModeName(fallbackMode)}"
    };

    private static string FormatDisplayModeName(DisplayMode mode) => mode switch
    {
        DisplayMode.GamingResources => "Gaming Stats",
        DisplayMode.MusicNowPlaying => "Music",
        DisplayMode.AmbientWeather => "Ambient Weather",
        DisplayMode.ScreenCast => "Screen Cast",
        _ => mode.ToString()
    };

    private void OnAutoSwitchRuleToggled(AutoSwitchRuleKind rule, bool isEnabled)
    {
        if (_isLoadingConfig)
            return;

        if (rule == AutoSwitchRuleKind.Gaming)
            SwitchToGamingWhenGameActive = isEnabled;
        else if (rule == AutoSwitchRuleKind.Music)
            SwitchToMusicWhenPlaying = isEnabled;

        RefreshAutoSwitchLiveStatus();
        _displayService.RequestImmediateRefresh();
    }

    [RelayCommand]
    private void MoveAutoSwitchRuleUp(AutoSwitchPriorityRuleItem? item)
    {
        if (item is null) return;
        int idx = AutoSwitchRules.IndexOf(item);
        if (idx <= 0) return;

        AutoSwitchRules.Move(idx, idx - 1);
        PersistAutoSwitchRuleOrder();
    }

    [RelayCommand]
    private void MoveAutoSwitchRuleDown(AutoSwitchPriorityRuleItem? item)
    {
        if (item is null) return;
        int idx = AutoSwitchRules.IndexOf(item);
        if (idx < 0 || idx >= AutoSwitchRules.Count - 1) return;

        AutoSwitchRules.Move(idx, idx + 1);
        PersistAutoSwitchRuleOrder();
    }

    private void PersistAutoSwitchRuleOrder()
    {
        for (int i = 0; i < AutoSwitchRules.Count; i++)
        {
            AutoSwitchRules[i].PriorityNumber = i + 1;
            AutoSwitchRules[i].CanMoveUp = i > 0;
            AutoSwitchRules[i].CanMoveDown = i < AutoSwitchRules.Count - 1;
        }

        var ordered = AutoSwitchRules.Select(r => r.Rule).ToArray();
        UpdateConfig(c => AutoSwitchService.ApplyOrderedRules(c.AutoSwitch, ordered));
        RefreshAutoSwitchLiveStatus();
        _displayService.RequestImmediateRefresh();
    }

    private string BuildAutoSwitchLiveStatusText()
    {
        var decision = AutoSwitchService.ResolveDecision(
            _configService.Current,
            _fpsService.Current,
            _mediaService.Current,
            DateTime.UtcNow);

        return decision.TriggeredRule switch
        {
            AutoSwitchRuleKind.ScreenCastOverride => _localizationService.GetString(
                "Str_AutoSwitchPausedScreenCast",
                "Auto-Switch in pausa (Screen Cast attivo)"),
            AutoSwitchRuleKind.Gaming => string.Format(
                _localizationService.GetString("Str_AutoSwitchLiveGame", "Attivo: Priorità {0} — Gioco ({1})"),
                decision.ActivePrioritySlot,
                decision.Detail),
            AutoSwitchRuleKind.Music => string.Format(
                _localizationService.GetString("Str_AutoSwitchLiveMusic", "Attivo: Priorità {0} — Musica ({1})"),
                decision.ActivePrioritySlot,
                decision.Detail),
            AutoSwitchRuleKind.Idle => string.Format(
                _localizationService.GetString("Str_AutoSwitchLiveIdle", "Attivo: Priorità {0} — Idle ({1})"),
                decision.ActivePrioritySlot,
                decision.Detail),
            _ => string.Format(
                _localizationService.GetString("Str_AutoSwitchLiveManual", "Modalità manuale — {0}"),
                decision.Detail)
        };
    }

    private void RefreshAutoSwitchLiveStatus()
    {
        AutoSwitchLiveStatusText = BuildAutoSwitchLiveStatusText();
    }

    private void RefreshLocalizedDynamicStrings()
    {
        TestPatternButtonText = _displayService.IsTestPatternActive
            ? _localizationService.GetString("Str_StopTestPattern", "Ferma Test Pattern")
            : _localizationService.GetString("Str_SendTestPattern", "Invia Test Pattern");

        if (string.IsNullOrEmpty(UpdateStatusText))
            UpdateStatusText = _localizationService.GetString("Str_UpdateReady", "Pronto per verificare aggiornamenti.");

        if (string.IsNullOrEmpty(StartupStatusMessage))
            StartupStatusMessage = _localizationService.GetString("Str_StartupNotConfigured", "Task Scheduler non configurato.");

        if (string.IsNullOrEmpty(ConnectionStatusText))
            ConnectionStatusText = _localizationService.GetString("Str_UsbSearching", "Ricerca dispositivo 0402:3922...");

        RefreshAutoSwitchLiveStatus();
    }

    private void LoadFromConfig(AppConfig cfg)
    {
        _isLoadingConfig = true;
        try
        {
            ConfigFilePath = _configService.ConfigFilePath;
            IsMockMode = cfg.Display.UseMockDisplay;
            SelectedManualMode = cfg.Display.ManualMode;
            ActiveDisplayMode = cfg.AutoSwitch.Enabled && cfg.AutoSwitch.PausedForScreenCast
                ? DisplayMode.ScreenCast
                : cfg.Display.ManualMode;
            SelectedVisualStyle = cfg.Display.Style;
            AccentColorHex = cfg.Display.AccentColorHex;
            BrightnessPercent = cfg.Display.BrightnessPercent;
            SelectedRotation = cfg.Display.Rotation;
            SwapWireAxes = cfg.Display.SwapWireAxes;
            InvertRgb565ByteOrder = cfg.Display.InvertRgb565ByteOrder;
            GifFps = cfg.Display.GifFps;
            ShowRamInGb = cfg.Display.ShowRamInGb;
            EnableRtssFpsFallback = cfg.Display.EnableRtssFpsFallback;
            GamingBackgroundPath = cfg.Display.GamingBackgroundPath ?? string.Empty;
            AmbientBackgroundPath = cfg.Display.AmbientBackgroundPath ?? string.Empty;
            BackgroundOverlayOpacity = cfg.Display.BackgroundOverlayOpacity;

            AutoSwitchEnabled = cfg.AutoSwitch.Enabled;
            IsAutoSwitchPausedForScreenCast = cfg.AutoSwitch.Enabled && cfg.AutoSwitch.PausedForScreenCast;
            SwitchToGamingWhenGameActive = cfg.AutoSwitch.SwitchToGamingWhenGameActive;
            SwitchToMusicWhenPlaying = cfg.AutoSwitch.SwitchToMusicWhenPlaying;
            AutoSwitchFallbackMode = cfg.AutoSwitch.FallbackMode;
            GameIdleGraceSeconds = cfg.AutoSwitch.GameIdleGraceSeconds;
            RebuildAutoSwitchRules(cfg.AutoSwitch);

            ScreenCastSourceKind = cfg.ScreenCast.SourceKind;
            ScreenCastFps = cfg.ScreenCast.TargetFps is 10 or 15 or 20 ? cfg.ScreenCast.TargetFps : 15;
            ScreenCastShowCursor = cfg.ScreenCast.ShowCursor;
            ScreenCastLockAspect4By3 = cfg.ScreenCast.LockAspect4By3;
            ScreenCastRegionSummary = FormatRegionSummary(
                cfg.ScreenCast.RegionX,
                cfg.ScreenCast.RegionY,
                cfg.ScreenCast.RegionWidth,
                cfg.ScreenCast.RegionHeight);

            WeatherCityQuery = cfg.Weather.CityName;

            MinimizeToTrayOnClose = cfg.General.MinimizeToTrayOnClose;
            ClearDisplayOnExit = cfg.General.ClearDisplayOnExit;
            ClearDisplayOnSleep = cfg.General.ClearDisplayOnSleep;
            StartWithWindows = cfg.General.StartWithWindows;
            StartMinimizedToTray = cfg.General.StartMinimizedToTray;
            AutoCheckUpdates = cfg.General.AutoCheckUpdates;

            SelectedLanguageOption = AvailableLanguages.FirstOrDefault(
                l => l.Code.Equals(cfg.General.Language, StringComparison.OrdinalIgnoreCase)) ?? AvailableLanguages[0];
            SelectedThemeOption = AvailableThemes.FirstOrDefault(
                t => t.Theme == cfg.General.Theme) ?? AvailableThemes[0];
            SelectedManualModeOption = AvailableManualDisplayModes.FirstOrDefault(
                m => m.Mode == cfg.Display.ManualMode) ?? AvailableManualDisplayModes[0];
            SelectedFallbackModeOption = AvailableDisplayModes.FirstOrDefault(
                m => m.Mode == cfg.AutoSwitch.FallbackMode) ?? AvailableDisplayModes[2];
            SelectedHudStyleOption = AvailableHudStyles.FirstOrDefault(
                s => s.Style == cfg.Display.Style) ?? AvailableHudStyles[0];
            SelectedMusicAmbientStyleOption = AvailableMusicAmbientStyles.FirstOrDefault(
                s => s.Style == cfg.Display.MusicAmbientStyle) ?? AvailableMusicAmbientStyles[0];
            SelectedScreenCastFitOption = AvailableScreenCastFits.FirstOrDefault(
                f => f.Mode == cfg.ScreenCast.FitMode) ?? AvailableScreenCastFits[1];
            SelectedSensorIntervalOption = AvailableSensorIntervals.FirstOrDefault(
                i => i.Milliseconds == cfg.General.SensorPollIntervalMs) ?? AvailableSensorIntervals[1];
        }
        finally
        {
            _isLoadingConfig = false;
        }

        RefreshHardwareProtocolBar();
        RefreshAutoSwitchLiveStatus();
    }

    private static string FormatRegionSummary(int x, int y, int width, int height)
        => $"{x}, {y} — {width}×{height}";

    private void RefreshHardwareProtocolBar()
    {
        bool effectiveBe = _lastDeviceInfo.DetectedBigEndian ^ InvertRgb565ByteOrder;
        string fblStr = _lastDeviceInfo.FblCode > 0
            ? $"0x{_lastDeviceInfo.FblCode:X2} ({_lastDeviceInfo.FblCode})"
            : "--";
        string wireStr = SwapWireAxes ? "240×320 (Portrait GRAM)" : "320×240 (Landscape GRAM)";
        string endStr = effectiveBe ? "BE" : "LE";
        HardwareProtocolBarText = $"FBL: {fblStr}  •  RGB565: {endStr}  •  Wire: {wireStr}  •  Rot: {(int)SelectedRotation}°";
    }

    private void OnHardwareSnapshotUpdated(object? sender, HardwareSnapshot hw)
    {
        if (!_displayService.IsPreviewActive)
            return;

        var fps = _fpsService.Current;
        string fpsStr = fps.IsGameActive ? $"{fps.CurrentFps} ({fps.Source})" : "--";
        string text = $"CPU {hw.CpuTempC:0}°C ({hw.CpuLoadPercent:0}%)  •  GPU {hw.GpuTempC:0}°C ({hw.GpuLoadPercent:0}%)  •  RAM {hw.RamUsedGb:0.0}/{hw.RamTotalGb:0} GB ({hw.RamLoadPercent:0}%)  •  FPS {fpsStr}";
        double workingSetMb = Process.GetCurrentProcess().WorkingSet64 / (1024.0 * 1024.0);
        string diag = $"RAM: {workingSetMb:0.0} MB  •  LCD: {_displayService.CurrentFps:0.0} FPS  •  Poll: {_configService.Current.General.SensorPollIntervalMs} ms";
        string btnText = _displayService.IsTestPatternActive
            ? _localizationService.GetString("Str_StopTestPattern", "Ferma Test Pattern")
            : _localizationService.GetString("Str_SendTestPattern", "Invia Test Pattern");
        string autoSwitchLive = BuildAutoSwitchLiveStatusText();

        _dispatcher.BeginInvoke(() =>
        {
            LiveTelemetrySummary = text;
            DiagnosticsSummary = diag;
            TestPatternButtonText = btnText;
            AutoSwitchLiveStatusText = autoSwitchLive;
        }, DispatcherPriority.Background);
    }

    private void OnWeatherUpdated(object? sender, WeatherSnapshot w)
    {
        string summary = w.HasData
            ? $"{w.CityName}: {w.TemperatureC:0.0}°C — {w.Description}"
            : $"{w.CityName}: Open-Meteo...";
        _dispatcher.BeginInvoke(() => WeatherCurrentSummary = summary, DispatcherPriority.Background);
    }

    private void OnDeviceInfoChanged(object? sender, DisplayDeviceInfo info)
    {
        _lastDeviceInfo = info;
        _dispatcher.BeginInvoke(() =>
        {
            ConnectionStatusText = info.StatusMessage;
            IsDisplayConnected = info.State is DisplayConnectionState.Connected or DisplayConnectionState.MockConnected;
            RefreshHardwareProtocolBar();
        }, DispatcherPriority.Background);
    }

    private void OnActiveModeChanged(object? sender, DisplayMode mode)
    {
        string autoSwitchLive = BuildAutoSwitchLiveStatusText();
        _dispatcher.BeginInvoke(() =>
        {
            ActiveDisplayMode = mode;
            AutoSwitchLiveStatusText = autoSwitchLive;
        }, DispatcherPriority.Background);
    }

    private void OnPreviewFrameReady(byte[] bgraBuffer, int width, int height)
    {
        int byteCount = width * height * 4;
        lock (_previewCopyLock)
        {
            Buffer.BlockCopy(bgraBuffer, 0, _uiStagingBuffer, 0, Math.Min(byteCount, _uiStagingBuffer.Length));
            _stagingWidth = width;
            _stagingHeight = height;
        }

        if (_previewUpdatePending)
            return;

        _previewUpdatePending = true;
        _dispatcher.BeginInvoke(() =>
        {
            try
            {
                int w, h;
                lock (_previewCopyLock)
                {
                    w = _stagingWidth;
                    h = _stagingHeight;
                    var target = h > w ? _previewPortraitBitmap : _previewLandscapeBitmap;
                    target.WritePixels(new Int32Rect(0, 0, w, h), _uiStagingBuffer, w * 4, 0);
                    if (!ReferenceEquals(PreviewImage, target))
                    {
                        PreviewImage = target;
                    }
                }
            }
            finally
            {
                _previewUpdatePending = false;
            }
        }, DispatcherPriority.Render);
    }

    private void UpdateConfig(Action<AppConfig> mutator)
    {
        if (_isLoadingConfig)
            return;
        _configService.Update(mutator);
    }

    partial void OnActiveDisplayModeChanged(DisplayMode value)
    {
        OnPropertyChanged(nameof(ActiveDisplayModeName));
        OnPropertyChanged(nameof(IsScreenCastActive));
    }

    partial void OnSelectedLanguageOptionChanged(LanguageOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c => c.General.Language = value.Code);
        _localizationService.ApplyLanguage(value.Code);
    }

    partial void OnSelectedThemeOptionChanged(ThemeOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c => c.General.Theme = value.Theme);
        _themeService.ApplyTheme(value.Theme);
    }

    partial void OnSelectedManualModeOptionChanged(DisplayModeOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        if (SelectedManualMode != value.Mode)
            SelectedManualMode = value.Mode;
    }

    partial void OnSelectedFallbackModeOptionChanged(DisplayModeOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        if (AutoSwitchFallbackMode != value.Mode)
            AutoSwitchFallbackMode = value.Mode;
    }

    partial void OnSelectedHudStyleOptionChanged(HudStyleOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        SelectedVisualStyle = value.Style;
        UpdateConfig(c => c.Display.Style = value.Style);
        _displayService.RequestImmediateRefresh();
    }

    partial void OnSelectedMusicAmbientStyleOptionChanged(MusicAmbientStyleOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c => c.Display.MusicAmbientStyle = value.Style);
        _displayService.RequestImmediateRefresh();
    }

    partial void OnSelectedScreenCastFitOptionChanged(ScreenCastFitOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c => c.ScreenCast.FitMode = value.Mode);
        _displayService.RequestImmediateRefresh();
    }

    partial void OnScreenCastSourceKindChanged(ScreenCastSourceKind value)
    {
        if (_isLoadingConfig) return;
        UpdateConfig(c => c.ScreenCast.SourceKind = value);
        if (value == ScreenCastSourceKind.Monitor)
            RefreshMonitors();
        else if (value == ScreenCastSourceKind.Window)
            RefreshWindows();
        _displayService.RequestImmediateRefresh();
    }

    partial void OnSelectedMonitorChanged(ScreenMonitorInfo? value)
    {
        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c => c.ScreenCast.MonitorDeviceName = value.DeviceName);
        _displayService.RequestImmediateRefresh();
    }

    partial void OnSelectedWindowChanged(ScreenWindowInfo? value)
    {
        if (value is not null)
        {
            _screenCaptureService.SelectedWindowHandle = value.Handle;
        }

        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c =>
        {
            c.ScreenCast.WindowTitleHint = value.Title;
            c.ScreenCast.WindowProcessHint = value.ProcessName;
        });
        _displayService.RequestImmediateRefresh();
    }

    partial void OnScreenCastFpsChanged(int value)
    {
        if (_isLoadingConfig) return;
        int clamped = value is 10 or 15 or 20 ? value : Math.Clamp(value, 10, 20);
        UpdateConfig(c => c.ScreenCast.TargetFps = clamped);
        _displayService.RequestImmediateRefresh();
    }

    partial void OnScreenCastShowCursorChanged(bool value)
    {
        if (_isLoadingConfig) return;
        UpdateConfig(c => c.ScreenCast.ShowCursor = value);
        _displayService.RequestImmediateRefresh();
    }

    partial void OnScreenCastLockAspect4By3Changed(bool value)
    {
        if (_isLoadingConfig) return;
        UpdateConfig(c => c.ScreenCast.LockAspect4By3 = value);
    }

    partial void OnSelectedSensorIntervalOptionChanged(PollIntervalOption? value)
    {
        if (_isLoadingConfig || value is null) return;
        UpdateConfig(c => c.General.SensorPollIntervalMs = value.Milliseconds);
    }

    partial void OnIsMockModeChanged(bool value) => UpdateConfig(c => c.Display.UseMockDisplay = value);
    partial void OnSelectedManualModeChanged(DisplayMode value)
    {
        UpdateConfig(c => c.Display.ManualMode = value);
        if (!_isLoadingConfig)
        {
            var match = AvailableManualDisplayModes.FirstOrDefault(m => m.Mode == value);
            if (match is not null && !Equals(SelectedManualModeOption, match))
                SelectedManualModeOption = match;

            if (value == DisplayMode.ScreenCast)
            {
                if (AutoSwitchEnabled)
                {
                    IsAutoSwitchPausedForScreenCast = true;
                    UpdateConfig(c => c.AutoSwitch.PausedForScreenCast = true);
                }

                ActiveDisplayMode = DisplayMode.ScreenCast;
                if (ScreenCastSourceKind == ScreenCastSourceKind.Monitor)
                    RefreshMonitors();
                else if (ScreenCastSourceKind == ScreenCastSourceKind.Window)
                    RefreshWindows();
            }
            else if (IsAutoSwitchPausedForScreenCast)
            {
                IsAutoSwitchPausedForScreenCast = false;
                UpdateConfig(c => c.AutoSwitch.PausedForScreenCast = false);
            }

            RefreshAutoSwitchLiveStatus();
            _displayService.RequestImmediateRefresh();
        }
    }
    partial void OnSelectedVisualStyleChanged(VisualStyle value)
    {
        UpdateConfig(c => c.Display.Style = value);
        if (!_isLoadingConfig)
        {
            var match = AvailableHudStyles.FirstOrDefault(s => s.Style == value);
            if (match is not null && !Equals(SelectedHudStyleOption, match))
                SelectedHudStyleOption = match;
            _displayService.RequestImmediateRefresh();
        }
    }
    partial void OnAccentColorHexChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            UpdateConfig(c => c.Display.AccentColorHex = value.Trim());
    }
    partial void OnBrightnessPercentChanged(int value) => UpdateConfig(c => c.Display.BrightnessPercent = value);
    partial void OnSelectedRotationChanged(DisplayRotation value)
    {
        UpdateConfig(c => c.Display.Rotation = value);
        RefreshHardwareProtocolBar();
    }
    partial void OnSwapWireAxesChanged(bool value)
    {
        UpdateConfig(c => c.Display.SwapWireAxes = value);
        RefreshHardwareProtocolBar();
        _displayService.RequestImmediateRefresh();
    }
    partial void OnInvertRgb565ByteOrderChanged(bool value)
    {
        UpdateConfig(c => c.Display.InvertRgb565ByteOrder = value);
        RefreshHardwareProtocolBar();
        _displayService.RequestImmediateRefresh();
    }
    partial void OnGifFpsChanged(int value) => UpdateConfig(c => c.Display.GifFps = value);
    partial void OnShowRamInGbChanged(bool value)
    {
        UpdateConfig(c => c.Display.ShowRamInGb = value);
        _displayService.RequestImmediateRefresh();
    }
    partial void OnEnableRtssFpsFallbackChanged(bool value) => UpdateConfig(c => c.Display.EnableRtssFpsFallback = value);
    partial void OnBackgroundOverlayOpacityChanged(int value) => UpdateConfig(c => c.Display.BackgroundOverlayOpacity = value);

    partial void OnAutoSwitchEnabledChanged(bool value)
    {
        if (!_isLoadingConfig)
        {
            IsAutoSwitchPausedForScreenCast = false;
            UpdateConfig(c =>
            {
                c.AutoSwitch.Enabled = value;
                c.AutoSwitch.PausedForScreenCast = false;
            });

            if (value && SelectedManualMode == DisplayMode.ScreenCast)
            {
                SelectedManualMode = DisplayMode.GamingResources;
            }
        }
        else
        {
            UpdateConfig(c => c.AutoSwitch.Enabled = value);
        }

        RefreshAutoSwitchLiveStatus();
        _displayService.RequestImmediateRefresh();
    }
    partial void OnSwitchToGamingWhenGameActiveChanged(bool value) => UpdateConfig(c => c.AutoSwitch.SwitchToGamingWhenGameActive = value);
    partial void OnSwitchToMusicWhenPlayingChanged(bool value) => UpdateConfig(c => c.AutoSwitch.SwitchToMusicWhenPlaying = value);
    partial void OnGameIdleGraceSecondsChanged(int value) => UpdateConfig(c => c.AutoSwitch.GameIdleGraceSeconds = Math.Clamp(value, 0, 15));
    partial void OnAutoSwitchFallbackModeChanged(DisplayMode value)
    {
        UpdateConfig(c => c.AutoSwitch.FallbackMode = value);
        if (!_isLoadingConfig)
        {
            var match = AvailableDisplayModes.FirstOrDefault(m => m.Mode == value);
            if (match is not null && !Equals(SelectedFallbackModeOption, match))
                SelectedFallbackModeOption = match;
            var idleRule = AutoSwitchRules.FirstOrDefault(r => r.Rule == AutoSwitchRuleKind.Idle);
            if (idleRule is not null)
                idleRule.Title = GetLocalizedRuleTitle(AutoSwitchRuleKind.Idle, value);
            RefreshAutoSwitchLiveStatus();
            _displayService.RequestImmediateRefresh();
        }
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value) => UpdateConfig(c => c.General.MinimizeToTrayOnClose = value);
    partial void OnClearDisplayOnExitChanged(bool value) => UpdateConfig(c => c.General.ClearDisplayOnExit = value);
    partial void OnClearDisplayOnSleepChanged(bool value) => UpdateConfig(c => c.General.ClearDisplayOnSleep = value);
    partial void OnStartMinimizedToTrayChanged(bool value) => UpdateConfig(c => c.General.StartMinimizedToTray = value);
    partial void OnAutoCheckUpdatesChanged(bool value) => UpdateConfig(c => c.General.AutoCheckUpdates = value);

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_isLoadingConfig)
            return;

        UpdateConfig(c => c.General.StartWithWindows = value);
        var (_, msg) = StartupTaskService.SetStartupEnabled(value, startMinimized: StartMinimizedToTray);
        StartupStatusMessage = msg;
    }

    partial void OnSelectedGeoCityChanged(GeoCityResult? value)
    {
        if (value is null)
            return;

        UpdateConfig(c =>
        {
            c.Weather.CityName = value.Name;
            c.Weather.Latitude = value.Latitude;
            c.Weather.Longitude = value.Longitude;
        });
        _weatherService.RequestRefresh();
    }

    [RelayCommand]
    private async Task ExitAppAsync()
    {
        await _exitAppAsync();
    }

    [RelayCommand]
    private void OpenConfigFolder()
    {
        try
        {
            string dir = _configService.ConfigDirectory;
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo
                {
                    FileName = dir,
                    UseShellExecute = true
                });
            }
        }
        catch
        {
            // Ignore shell launch errors
        }
    }

    [RelayCommand]
    public async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdates || IsDownloadingUpdate)
            return;

        IsCheckingUpdates = true;
        UpdateStatusText = _localizationService.GetString("Str_UpdateChecking", "Controllo aggiornamenti su GitHub in corso...");

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(AppVersionRaw);
            _pendingUpdateDownloadUrl = result.DownloadUrl;
            _pendingUpdateVersion = result.LatestVersion;
            IsUpdateAvailable = result.IsUpdateAvailable;
            UpdateStatusText = result.StatusMessage;
            UpdateReleaseNotes = result.ReleaseNotes;
            string bannerFmt = _localizationService.GetString("Str_UpdateAvailableBanner", "Nuova versione v{0} disponibile!");
            UpdateBannerText = result.IsUpdateAvailable
                ? string.Format(bannerFmt, result.LatestVersion)
                : string.Empty;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (IsDownloadingUpdate || string.IsNullOrWhiteSpace(_pendingUpdateDownloadUrl))
            return;

        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateStatusText = _localizationService.GetString("Str_UpdateDownloading", "Download aggiornamento in corso...");

        try
        {
            // Persist release notes before restart so the Patch Notes modal displays them immediately after launch
            if (!string.IsNullOrWhiteSpace(_pendingUpdateVersion))
            {
                _configService.Update(c =>
                {
                    c.General.PendingPatchNotesVersion = _pendingUpdateVersion;
                    c.General.PendingPatchNotes = UpdateReleaseNotes;
                });
            }

            var progress = new Progress<double>(pct =>
            {
                UpdateDownloadProgress = pct;
                UpdateStatusText = $"Download: {pct:0}%";
            });

            var (ok, message) = await _updateService.DownloadAndLaunchUpdateAsync(_pendingUpdateDownloadUrl, progress);
            UpdateStatusText = message;

            if (ok)
            {
                await _exitAppAsync();
            }
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private void SelectSection(string sectionIndex)
    {
        if (int.TryParse(sectionIndex, out int idx))
            SelectedSectionIndex = idx;
    }

    [RelayCommand]
    private void SetAccentColor(string hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
            AccentColorHex = hex;
    }

    [RelayCommand]
    private void SetQuickMode(string modeName)
    {
        if (modeName == "Auto")
        {
            IsAutoSwitchPausedForScreenCast = false;
            UpdateConfig(c =>
            {
                c.AutoSwitch.Enabled = true;
                c.AutoSwitch.PausedForScreenCast = false;
            });

            if (SelectedManualMode == DisplayMode.ScreenCast)
            {
                SelectedManualMode = DisplayMode.GamingResources;
            }

            AutoSwitchEnabled = true;
            RefreshAutoSwitchLiveStatus();
            _displayService.RequestImmediateRefresh();
            return;
        }

        if (Enum.TryParse<DisplayMode>(modeName, out var mode))
        {
            if (mode == DisplayMode.ScreenCast)
            {
                // Manual override: temporarily pause Auto-Switch without overwriting user's AutoSwitch.Enabled preference
                if (AutoSwitchEnabled)
                {
                    IsAutoSwitchPausedForScreenCast = true;
                    UpdateConfig(c => c.AutoSwitch.PausedForScreenCast = true);
                }

                SelectedManualMode = DisplayMode.ScreenCast;
                ActiveDisplayMode = DisplayMode.ScreenCast;
                if (ScreenCastSourceKind == ScreenCastSourceKind.Monitor)
                    RefreshMonitors();
                else if (ScreenCastSourceKind == ScreenCastSourceKind.Window)
                    RefreshWindows();

                RefreshAutoSwitchLiveStatus();
                _displayService.RequestImmediateRefresh();
                return;
            }

            IsAutoSwitchPausedForScreenCast = false;
            UpdateConfig(c => c.AutoSwitch.PausedForScreenCast = false);
            AutoSwitchEnabled = false;
            SelectedManualMode = mode;
            RefreshAutoSwitchLiveStatus();
            _displayService.RequestImmediateRefresh();
        }
    }

    [RelayCommand]
    private void ResumeAutoSwitch()
    {
        SetQuickMode("Auto");
    }

    [RelayCommand]
    private void SetScreenCastSource(string sourceName)
    {
        if (Enum.TryParse<ScreenCastSourceKind>(sourceName, out var kind))
        {
            ScreenCastSourceKind = kind;
        }
    }

    [RelayCommand]
    private void SetScreenCastFps(string fpsText)
    {
        if (int.TryParse(fpsText, out int fps) && fps is 10 or 15 or 20)
        {
            ScreenCastFps = fps;
        }
    }

    [RelayCommand]
    private void RefreshMonitors()
    {
        var monitors = _screenCaptureService.EnumerateMonitors();
        string desiredDevice = _configService.Current.ScreenCast.MonitorDeviceName;

        _isLoadingConfig = true;
        try
        {
            AvailableMonitors.Clear();
            foreach (var m in monitors)
                AvailableMonitors.Add(m);

            SelectedMonitor = AvailableMonitors.FirstOrDefault(
                    m => !string.IsNullOrWhiteSpace(desiredDevice)
                         && string.Equals(m.DeviceName, desiredDevice, StringComparison.OrdinalIgnoreCase))
                ?? AvailableMonitors.FirstOrDefault(m => m.IsPrimary)
                ?? AvailableMonitors.FirstOrDefault();
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    [RelayCommand]
    private void RefreshWindows()
    {
        var windows = _screenCaptureService.EnumerateWindows();
        nint currentHandle = _screenCaptureService.SelectedWindowHandle;
        string titleHint = _configService.Current.ScreenCast.WindowTitleHint;
        string procHint = _configService.Current.ScreenCast.WindowProcessHint;

        _isLoadingConfig = true;
        try
        {
            AvailableWindows.Clear();
            foreach (var w in windows)
                AvailableWindows.Add(w);

            var match = AvailableWindows.FirstOrDefault(w => currentHandle != 0 && w.Handle == currentHandle)
                ?? AvailableWindows.FirstOrDefault(w =>
                    !string.IsNullOrWhiteSpace(titleHint)
                    && string.Equals(w.Title, titleHint, StringComparison.OrdinalIgnoreCase))
                ?? AvailableWindows.FirstOrDefault(w =>
                    !string.IsNullOrWhiteSpace(procHint)
                    && string.Equals(w.ProcessName, procHint, StringComparison.OrdinalIgnoreCase))
                ?? AvailableWindows.FirstOrDefault();

            SelectedWindow = match;
            if (match is not null)
            {
                _screenCaptureService.SelectedWindowHandle = match.Handle;
            }
        }
        finally
        {
            _isLoadingConfig = false;
        }
    }

    [RelayCommand]
    private void SelectScreenRegion()
    {
        var overlay = new RegionSelectorWindow(ScreenCastLockAspect4By3);
        if (overlay.ShowDialog() == true && overlay.SelectedPhysicalRegion is { } r)
        {
            ScreenCastLockAspect4By3 = overlay.LockAspect4By3Result;
            ScreenCastRegionSummary = FormatRegionSummary(r.X, r.Y, r.Width, r.Height);

            UpdateConfig(c =>
            {
                c.ScreenCast.SourceKind = ScreenCastSourceKind.Region;
                c.ScreenCast.RegionX = r.X;
                c.ScreenCast.RegionY = r.Y;
                c.ScreenCast.RegionWidth = r.Width;
                c.ScreenCast.RegionHeight = r.Height;
                c.ScreenCast.LockAspect4By3 = overlay.LockAspect4By3Result;
            });

            ScreenCastSourceKind = ScreenCastSourceKind.Region;
            _displayService.RequestImmediateRefresh();
        }
    }

    [RelayCommand]
    private void RotateDisplayNext()
    {
        SelectedRotation = SelectedRotation switch
        {
            DisplayRotation.Rotate0 => DisplayRotation.Rotate90,
            DisplayRotation.Rotate90 => DisplayRotation.Rotate180,
            DisplayRotation.Rotate180 => DisplayRotation.Rotate270,
            _ => DisplayRotation.Rotate0
        };
    }

    [RelayCommand]
    private void SetRotation(string degreesText)
    {
        SelectedRotation = degreesText switch
        {
            "0" => DisplayRotation.Rotate0,
            "90" => DisplayRotation.Rotate90,
            "180" => DisplayRotation.Rotate180,
            "270" => DisplayRotation.Rotate270,
            _ => SelectedRotation
        };
    }

    [RelayCommand]
    private void ToggleTestPattern()
    {
        bool active = _displayService.ToggleTestPattern(durationSeconds: 10);
        TestPatternButtonText = active
            ? _localizationService.GetString("Str_StopTestPattern", "Ferma Test Pattern")
            : _localizationService.GetString("Str_SendTestPattern", "Invia Test Pattern");
    }

    [RelayCommand]
    private void BrowseBackground(string target)
    {
        var dialog = new OpenFileDialog
        {
            Title = "WoofDisplayHub — Image / GIF / Video",
            Filter = "Images, GIF & Video (*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif;*.mp4;*.webm;*.mov)|*.png;*.jpg;*.jpeg;*.bmp;*.webp;*.gif;*.mp4;*.webm;*.mov|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true)
            return;

        ApplyBackgroundFile(target, dialog.FileName);
    }

    /// <summary>
    /// Handles files received via elevated Win32 WM_DROPFILES or standard WPF Drag &amp; Drop.
    /// Applies the background immediately to the active/selected display mode and surfaces clear UI feedback.
    /// </summary>
    public bool ApplyDroppedFiles(IReadOnlyList<string> droppedFiles)
    {
        string? candidate = BackgroundMediaHelper.PickDropCandidate(droppedFiles);
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        bool isOnDisplayTab = SelectedSectionIndex == 0;
        string target = BackgroundMediaHelper.ResolveDropTarget(ActiveDisplayMode, IsDropTargetGaming, isOnDisplayTab);

        IsDropTargetGaming = string.Equals(target, "Gaming", StringComparison.OrdinalIgnoreCase);
        IsDropTargetAmbient = !IsDropTargetGaming;

        bool ok = ApplyBackgroundFile(target, candidate);
        if (!isOnDisplayTab)
            SelectedSectionIndex = 0;

        return ok;
    }

    public bool ApplyBackgroundFile(string target, string filePath)
    {
        var validation = BackgroundMediaHelper.ValidateFile(filePath);
        if (!validation.IsSupported)
        {
            string extDisplay = string.IsNullOrEmpty(validation.Extension) ? "?" : validation.Extension;
            string fmt = _localizationService.GetString(
                "Str_BgUnsupportedFormat",
                "Formato non supportato ({0}). Usa .png, .jpg, .bmp, .webp, .gif, .mp4, .webm o .mov.");
            IsBackgroundFeedbackError = true;
            BackgroundFeedbackMessage = string.Format(fmt, extDisplay);
            return false;
        }

        if (validation.Kind == BackgroundMediaKind.MiniVideo && BackgroundMediaHelper.FindFfmpegExecutable() is null)
        {
            IsBackgroundFeedbackError = true;
            BackgroundFeedbackMessage = _localizationService.GetString(
                "Str_BgFfmpegMissing",
                "Mini-video selezionato, ma FFmpeg non trovato sul PC. Installa FFmpeg (es. winget install Gyan.FFmpeg) oppure usa una GIF animata.");
            return false;
        }

        if (string.Equals(target, "Gaming", StringComparison.OrdinalIgnoreCase))
        {
            GamingBackgroundPath = filePath;
            UpdateConfig(c => c.Display.GamingBackgroundPath = filePath);
        }
        else
        {
            AmbientBackgroundPath = filePath;
            UpdateConfig(c => c.Display.AmbientBackgroundPath = filePath);
        }

        string targetLabel = string.Equals(target, "Gaming", StringComparison.OrdinalIgnoreCase)
            ? _localizationService.GetString("Str_DropTargetGaming", "Gaming Stats")
            : _localizationService.GetString("Str_DropTargetAmbient", "Ambient Weather");
        string okFmt = _localizationService.GetString("Str_BgAppliedOk", "Sfondo {0} aggiornato: {1}");
        IsBackgroundFeedbackError = false;
        BackgroundFeedbackMessage = string.Format(okFmt, targetLabel, Path.GetFileName(filePath));
        _displayService.RequestImmediateRefresh();
        return true;
    }

    [RelayCommand]
    private void ClearBackground(string target)
    {
        if (target == "Gaming")
        {
            GamingBackgroundPath = string.Empty;
            UpdateConfig(c => c.Display.GamingBackgroundPath = null);
        }
        else
        {
            AmbientBackgroundPath = string.Empty;
            UpdateConfig(c => c.Display.AmbientBackgroundPath = null);
        }

        IsBackgroundFeedbackError = false;
        BackgroundFeedbackMessage = string.Empty;
        _displayService.RequestImmediateRefresh();
    }

    [RelayCommand]
    private async Task SearchCityAsync()
    {
        var results = await _weatherService.SearchCitiesAsync(WeatherCityQuery);
        CitySearchResults.Clear();
        foreach (var r in results)
            CitySearchResults.Add(r);

        if (CitySearchResults.Count > 0)
            SelectedGeoCity = CitySearchResults[0];
    }
}
