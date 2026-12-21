using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoofDisplayManager.App.Services;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App.ViewModels;

public sealed partial class WirelessDeviceItemViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private WirelessDeviceState _state;

    public string StableDeviceId => _state.StableDeviceId;

    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _originalName = string.Empty;
    [ObservableProperty] private bool _hasCustomAlias;
    [ObservableProperty] private string _kindGlyph = "🔋";
    [ObservableProperty] private string _kindLabel = string.Empty;
    [ObservableProperty] private string _connectionTypeLabel = string.Empty;
    [ObservableProperty] private bool _isConnected;
    [ObservableProperty] private string _connectionStatusText = string.Empty;
    [ObservableProperty] private bool _hasBatteryLevel;
    [ObservableProperty] private double _batteryPercentValue;
    [ObservableProperty] private string _batteryDisplayText = string.Empty;
    [ObservableProperty] private bool _hasChargingStatus;
    [ObservableProperty] private bool _isActivelyCharging;
    [ObservableProperty] private bool _isLowBattery;
    [ObservableProperty] private string _chargingStatusText = string.Empty;
    [ObservableProperty] private string _supportLevelText = string.Empty;
    [ObservableProperty] private string _manufacturer = string.Empty;
    [ObservableProperty] private string _model = string.Empty;
    [ObservableProperty] private string _source = string.Empty;
    [ObservableProperty] private string _hardwareId = string.Empty;
    [ObservableProperty] private string _lastUpdatedText = string.Empty;
    [ObservableProperty] private string _diagnosticNotes = string.Empty;
    [ObservableProperty] private int _effectiveThresholdPercent = 20;

    // Inline rename state (preserved cleanly across live updates)
    [ObservableProperty] private bool _isRenaming;
    [ObservableProperty] private string _renameDraft = string.Empty;

    public WirelessDeviceState CurrentState => _state;

    public WirelessDeviceItemViewModel(WirelessDeviceState state, LocalizationService loc)
    {
        _loc = loc;
        _state = state;
        ApplyState(state);
    }

    public void ApplyState(WirelessDeviceState state)
    {
        _state = state;
        DisplayName = state.DisplayName;
        OriginalName = state.OriginalName;
        HasCustomAlias = state.HasCustomAlias;
        KindGlyph = state.KindGlyph;
        KindLabel = FormatKind(state.Kind, _loc);
        ConnectionTypeLabel = FormatConnectionType(state.ConnectionType, _loc);
        IsConnected = state.IsConnected;
        ConnectionStatusText = state.IsConnected
            ? _loc.GetString("Str_WirelessConnected", "Connesso")
            : _loc.GetString("Str_WirelessDisconnected", "Disconnesso");
        HasBatteryLevel = state.HasBatteryLevel;
        BatteryPercentValue = state.HasBatteryLevel ? state.BatteryPercent!.Value : 0;
        BatteryDisplayText = state.HasBatteryLevel
            ? $"{state.BatteryPercent!.Value}%"
            : _loc.GetString("Str_WirelessBatteryUnavailable", "Batteria non disponibile.");
        HasChargingStatus = state.HasChargingStatus;
        IsActivelyCharging = state.IsActivelyCharging;
        IsLowBattery = state.IsLowBattery;
        ChargingStatusText = FormatChargingState(state.ChargingState, _loc);
        SupportLevelText = FormatSupportLevel(state.SupportLevel, _loc);
        Manufacturer = string.IsNullOrWhiteSpace(state.Manufacturer) ? "—" : state.Manufacturer;
        Model = string.IsNullOrWhiteSpace(state.Model) ? "—" : state.Model;
        Source = state.Source;
        HardwareId = string.IsNullOrWhiteSpace(state.HardwareId) ? state.StableDeviceId : state.HardwareId;
        LastUpdatedText = state.LastUpdatedUtc.ToLocalTime().ToString("HH:mm:ss");
        DiagnosticNotes = string.IsNullOrWhiteSpace(state.DiagnosticNotes) ? "—" : state.DiagnosticNotes;
        EffectiveThresholdPercent = state.EffectiveLowThresholdPercent;
    }

    public static string FormatKind(WirelessDeviceKind kind, LocalizationService loc) => kind switch
    {
        WirelessDeviceKind.Mouse => loc.GetString("Str_WirelessKindMouse", "Mouse"),
        WirelessDeviceKind.Keyboard => loc.GetString("Str_WirelessKindKeyboard", "Tastiera"),
        WirelessDeviceKind.Headset => loc.GetString("Str_WirelessKindHeadset", "Cuffie"),
        WirelessDeviceKind.Controller => loc.GetString("Str_WirelessKindController", "Controller"),
        _ => loc.GetString("Str_WirelessKindOther", "Altro")
    };

    public static string FormatConnectionType(WirelessConnectionType type, LocalizationService loc) => type switch
    {
        WirelessConnectionType.Bluetooth => "Bluetooth",
        WirelessConnectionType.Ble => "Bluetooth LE (GATT)",
        WirelessConnectionType.XInput => "XInput",
        WirelessConnectionType.UsbHid => "USB / HID",
        _ => loc.GetString("Str_WirelessConnUnknown", "Sconosciuto")
    };

    public static string FormatChargingState(WirelessChargingState state, LocalizationService loc) => state switch
    {
        WirelessChargingState.Charging => loc.GetString("Str_WirelessChargeCharging", "In carica"),
        WirelessChargingState.PluggedNotCharging => loc.GetString("Str_WirelessChargePluggedNotCharging", "Alimentato ma non in carica"),
        WirelessChargingState.FullyCharged => loc.GetString("Str_WirelessChargeFull", "Batteria completamente carica"),
        WirelessChargingState.Discharging => loc.GetString("Str_WirelessChargeDischarging", "Alimentazione da batteria"),
        _ => loc.GetString("Str_WirelessChargeUnknown", "Stato ricarica non disponibile")
    };

    public static string FormatSupportLevel(WirelessSupportLevel level, LocalizationService loc) => level switch
    {
        WirelessSupportLevel.Full => loc.GetString("Str_WirelessSupportFull", "Completo (batteria + ricarica)"),
        WirelessSupportLevel.Partial => loc.GetString("Str_WirelessSupportPartial", "Parziale"),
        _ => loc.GetString("Str_WirelessSupportUnsupported", "Non supportato")
    };
}

public sealed partial class WirelessDevicesViewModel : ObservableObject
{
    private readonly ConfigService _configService;
    private readonly WirelessBatteryService _wirelessService;
    private readonly LocalizationService _localizationService;
    private readonly Action<WirelessDeviceState> _testNotificationCallback;
    private readonly Dispatcher _dispatcher;
    private bool _isLoading;

    public ObservableCollection<WirelessDeviceItemViewModel> Devices { get; } = new();

    [ObservableProperty] private WirelessDeviceItemViewModel? _selectedDevice;
    [ObservableProperty] private bool _hasDevices;
    [ObservableProperty] private bool _isRefreshing;
    [ObservableProperty] private string _summaryStatusText = string.Empty;

    // Global WOOF Wireless Smart Notifications settings
    [ObservableProperty] private bool _notificationsEnabled = true;
    [ObservableProperty] private bool _lowBatteryAlertEnabled = true;
    [ObservableProperty] private int _lowBatteryThresholdPercent = 20;
    [ObservableProperty] private bool _chargeCompleteAlertEnabled = true;
    [ObservableProperty] private bool _disconnectAlertEnabled;
    [ObservableProperty] private bool _connectAlertEnabled;
    [ObservableProperty] private bool _silenceNonUrgentDuringGaming = true;

    // Selected device per-device override settings
    [ObservableProperty] private bool _hasSelectedDevice;
    [ObservableProperty] private bool _selectedDeviceHasCustomRule;
    [ObservableProperty] private int _selectedDeviceThresholdPercent = 20;
    [ObservableProperty] private bool _selectedDeviceLowAlertEnabled = true;
    [ObservableProperty] private bool _selectedDeviceChargeCompleteEnabled = true;
    [ObservableProperty] private bool _selectedDeviceDisconnectEnabled;
    [ObservableProperty] private bool _selectedDeviceConnectEnabled;

    public WirelessDevicesViewModel(
        ConfigService configService,
        WirelessBatteryService wirelessService,
        LocalizationService localizationService,
        Action<WirelessDeviceState> testNotificationCallback,
        Dispatcher dispatcher)
    {
        _configService = configService;
        _wirelessService = wirelessService;
        _localizationService = localizationService;
        _testNotificationCallback = testNotificationCallback;
        _dispatcher = dispatcher;

        LoadGlobalSettingsFromConfig(_configService.Current.Battery);
        ApplyDeviceStatesInPlace(_wirelessService.CurrentDeviceStates);

        _wirelessService.DeviceStatesUpdated += (_, states) =>
            _dispatcher.BeginInvoke(() => ApplyDeviceStatesInPlace(states), DispatcherPriority.Background);

        _localizationService.LanguageChanged += (_, _) =>
            _dispatcher.BeginInvoke(() => ApplyDeviceStatesInPlace(_wirelessService.CurrentDeviceStates));
    }

    public void LoadGlobalSettingsFromConfig(BatteryMonitorConfig cfg)
    {
        _isLoading = true;
        try
        {
            NotificationsEnabled = cfg.Enabled;
            LowBatteryAlertEnabled = cfg.LowBatteryAlertEnabled;
            LowBatteryThresholdPercent = Math.Clamp(cfg.LowBatteryThresholdPercent, 5, 40);
            ChargeCompleteAlertEnabled = cfg.ChargeCompleteAlertEnabled;
            DisconnectAlertEnabled = cfg.DisconnectAlertEnabled;
            ConnectAlertEnabled = cfg.ConnectAlertEnabled;
            SilenceNonUrgentDuringGaming = cfg.SilenceNonUrgentDuringGaming;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void ApplyDeviceStatesInPlace(IReadOnlyList<WirelessDeviceState> states)
    {
        var incomingIds = new HashSet<string>(states.Select(s => s.StableDeviceId), StringComparer.OrdinalIgnoreCase);
        for (int i = Devices.Count - 1; i >= 0; i--)
        {
            if (!incomingIds.Contains(Devices[i].StableDeviceId))
                Devices.RemoveAt(i);
        }

        foreach (var state in states)
        {
            var existing = Devices.FirstOrDefault(
                d => string.Equals(d.StableDeviceId, state.StableDeviceId, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.ApplyState(state);
            }
            else
            {
                Devices.Add(new WirelessDeviceItemViewModel(state, _localizationService));
            }
        }

        HasDevices = Devices.Count > 0;
        if (SelectedDevice is null && Devices.Count > 0)
        {
            SelectedDevice = Devices[0];
        }
        else if (SelectedDevice is not null && !Devices.Contains(SelectedDevice))
        {
            SelectedDevice = Devices.FirstOrDefault();
        }
        else if (SelectedDevice is not null)
        {
            LoadSelectedDeviceRule(SelectedDevice);
        }

        SummaryStatusText = HasDevices
            ? string.Format(
                _localizationService.GetString("Str_WirelessSummaryCount", "{0} dispositivi rilevati"),
                Devices.Count)
            : _localizationService.GetString("Str_WirelessEmptyState", "Nessun dispositivo wireless rilevato.");
    }

    partial void OnSelectedDeviceChanged(WirelessDeviceItemViewModel? value)
    {
        HasSelectedDevice = value is not null;
        if (value is not null)
            LoadSelectedDeviceRule(value);
    }

    private void LoadSelectedDeviceRule(WirelessDeviceItemViewModel item)
    {
        _isLoading = true;
        try
        {
            var cfg = _configService.Current.Battery;
            if (cfg.DeviceNotificationOverrides.TryGetValue(item.StableDeviceId, out var rule) && rule.HasAnyOverride)
            {
                SelectedDeviceHasCustomRule = true;
                SelectedDeviceThresholdPercent = Math.Clamp(rule.LowBatteryThresholdOverride ?? cfg.LowBatteryThresholdPercent, 5, 40);
                SelectedDeviceLowAlertEnabled = rule.LowBatteryAlertEnabled ?? cfg.LowBatteryAlertEnabled;
                SelectedDeviceChargeCompleteEnabled = rule.ChargeCompleteAlertEnabled ?? cfg.ChargeCompleteAlertEnabled;
                SelectedDeviceDisconnectEnabled = rule.DisconnectAlertEnabled ?? cfg.DisconnectAlertEnabled;
                SelectedDeviceConnectEnabled = rule.ConnectAlertEnabled ?? cfg.ConnectAlertEnabled;
            }
            else
            {
                SelectedDeviceHasCustomRule = false;
                SelectedDeviceThresholdPercent = Math.Clamp(cfg.LowBatteryThresholdPercent, 5, 40);
                SelectedDeviceLowAlertEnabled = cfg.LowBatteryAlertEnabled;
                SelectedDeviceChargeCompleteEnabled = cfg.ChargeCompleteAlertEnabled;
                SelectedDeviceDisconnectEnabled = cfg.DisconnectAlertEnabled;
                SelectedDeviceConnectEnabled = cfg.ConnectAlertEnabled;
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnNotificationsEnabledChanged(bool value) => UpdateBatteryConfig(c => c.Enabled = value);
    partial void OnLowBatteryAlertEnabledChanged(bool value) => UpdateBatteryConfig(c => c.LowBatteryAlertEnabled = value);
    partial void OnLowBatteryThresholdPercentChanged(int value)
    {
        UpdateBatteryConfig(c => c.LowBatteryThresholdPercent = Math.Clamp(value, 5, 40));
        _wirelessService.NotifyConfigChanged();
    }
    partial void OnChargeCompleteAlertEnabledChanged(bool value) => UpdateBatteryConfig(c => c.ChargeCompleteAlertEnabled = value);
    partial void OnDisconnectAlertEnabledChanged(bool value) => UpdateBatteryConfig(c => c.DisconnectAlertEnabled = value);
    partial void OnConnectAlertEnabledChanged(bool value) => UpdateBatteryConfig(c => c.ConnectAlertEnabled = value);
    partial void OnSilenceNonUrgentDuringGamingChanged(bool value) => UpdateBatteryConfig(c => c.SilenceNonUrgentDuringGaming = value);

    partial void OnSelectedDeviceThresholdPercentChanged(int value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceLowAlertEnabledChanged(bool value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceChargeCompleteEnabledChanged(bool value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceDisconnectEnabledChanged(bool value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceConnectEnabledChanged(bool value) => SaveSelectedDeviceOverride();

    private void SaveSelectedDeviceOverride()
    {
        if (_isLoading || SelectedDevice is null)
            return;

        string id = SelectedDevice.StableDeviceId;
        UpdateBatteryConfig(c =>
        {
            c.DeviceNotificationOverrides[id] = new WirelessDeviceNotificationRule
            {
                LowBatteryThresholdOverride = Math.Clamp(SelectedDeviceThresholdPercent, 5, 40),
                LowBatteryAlertEnabled = SelectedDeviceLowAlertEnabled,
                ChargeCompleteAlertEnabled = SelectedDeviceChargeCompleteEnabled,
                DisconnectAlertEnabled = SelectedDeviceDisconnectEnabled,
                ConnectAlertEnabled = SelectedDeviceConnectEnabled
            };
        });
        SelectedDeviceHasCustomRule = true;
        _wirelessService.NotifyConfigChanged();
    }

    private void UpdateBatteryConfig(Action<BatteryMonitorConfig> mutator)
    {
        if (_isLoading)
            return;

        _configService.Update(c => mutator(c.Battery));
    }

    [RelayCommand]
    private async Task RefreshNowAsync()
    {
        if (IsRefreshing)
            return;

        IsRefreshing = true;
        try
        {
            await _wirelessService.RefreshStatesNowAsync();
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    [RelayCommand]
    private void BeginRename(WirelessDeviceItemViewModel? item)
    {
        if (item is null) return;
        foreach (var d in Devices)
            d.IsRenaming = false;
        item.RenameDraft = item.DisplayName;
        item.IsRenaming = true;
    }

    [RelayCommand]
    private void SaveRename(WirelessDeviceItemViewModel? item)
    {
        if (item is null) return;
        item.IsRenaming = false;
        _wirelessService.SetDeviceAlias(item.StableDeviceId, item.RenameDraft);
    }

    [RelayCommand]
    private void CancelRename(WirelessDeviceItemViewModel? item)
    {
        if (item is null) return;
        item.IsRenaming = false;
    }

    [RelayCommand]
    private void ResetAlias(WirelessDeviceItemViewModel? item)
    {
        if (item is null) return;
        item.IsRenaming = false;
        _wirelessService.ResetDeviceAlias(item.StableDeviceId);
    }

    [RelayCommand]
    private void ResetSelectedDeviceNotificationRule()
    {
        if (SelectedDevice is null)
            return;

        string id = SelectedDevice.StableDeviceId;
        _configService.Update(c => c.Battery.DeviceNotificationOverrides.Remove(id));
        LoadSelectedDeviceRule(SelectedDevice);
        _wirelessService.NotifyConfigChanged();
    }

    [RelayCommand]
    private void TestNotification()
    {
        var sample = SelectedDevice?.CurrentState
            ?? Devices.FirstOrDefault()?.CurrentState
            ?? new WirelessDeviceState(
                StableDeviceId: "test:controller",
                OriginalName: "Wireless Controller",
                CustomAlias: null,
                Kind: WirelessDeviceKind.Controller,
                ConnectionType: WirelessConnectionType.Bluetooth,
                IsDetected: true,
                IsConnected: true,
                BatteryPercent: Math.Max(5, LowBatteryThresholdPercent - 5),
                ChargingState: WirelessChargingState.Discharging,
                SupportLevel: WirelessSupportLevel.Full,
                IsLowBattery: true,
                EffectiveLowThresholdPercent: LowBatteryThresholdPercent,
                Source: "Test",
                Manufacturer: null,
                Model: null,
                HardwareId: null,
                ContainerId: null,
                EstimatedRemainingMinutes: null,
                DiagnosticNotes: null,
                LastUpdatedUtc: DateTime.UtcNow);

        _testNotificationCallback(sample);
    }
}
