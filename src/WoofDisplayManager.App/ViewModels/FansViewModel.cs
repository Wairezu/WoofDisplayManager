using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App.ViewModels;

/// <summary>
/// Stable, in-place-updatable item model for a PWM fan channel so 1s RPM/PWM polling
/// NEVER clears the ObservableCollection or resets ListBox selection / inline Rename focus.
/// </summary>
public sealed partial class FanChannelItemViewModel : ObservableObject
{
    public string ControlIdentifier { get; }

    [ObservableProperty] private string _displayName;
    [ObservableProperty] private string _originalName;
    [ObservableProperty] private float _currentPwmPercent;
    [ObservableProperty] private float _currentRpm;
    [ObservableProperty] private float _targetPwmPercent;
    [ObservableProperty] private float _sourceTempC;
    [ObservableProperty] private bool _isControlled;
    [ObservableProperty] private bool _isEmergencyOverride;
    [ObservableProperty] private bool _isSimulated;
    [ObservableProperty] private bool _isWritable;

    public FanChannelItemViewModel(FanChannelSnapshot snapshot)
    {
        ControlIdentifier = snapshot.ControlIdentifier;
        _displayName = snapshot.DisplayName;
        _originalName = snapshot.OriginalName;
        _currentPwmPercent = snapshot.CurrentPwmPercent;
        _currentRpm = snapshot.CurrentRpm;
        _targetPwmPercent = snapshot.TargetPwmPercent;
        _sourceTempC = snapshot.SourceTempC;
        _isControlled = snapshot.IsControlled;
        _isEmergencyOverride = snapshot.IsEmergencyOverride;
        _isSimulated = snapshot.IsSimulated;
        _isWritable = snapshot.IsWritable;
    }

    public void UpdateInPlace(FanChannelSnapshot snapshot)
    {
        DisplayName = snapshot.DisplayName;
        OriginalName = snapshot.OriginalName;
        CurrentPwmPercent = snapshot.CurrentPwmPercent;
        CurrentRpm = snapshot.CurrentRpm;
        TargetPwmPercent = snapshot.TargetPwmPercent;
        SourceTempC = snapshot.SourceTempC;
        IsControlled = snapshot.IsControlled;
        IsEmergencyOverride = snapshot.IsEmergencyOverride;
        IsSimulated = snapshot.IsSimulated;
        IsWritable = snapshot.IsWritable;
    }
}

public sealed partial class FansViewModel : ObservableObject
{
    private readonly ConfigService _configService;
    private readonly FanControllerService _fanController;
    private readonly Dispatcher _dispatcher;
    private bool _isLoading;

    public ObservableCollection<FanChannelItemViewModel> Channels { get; } = new();
    public FanSensorSource[] AvailableSensorSources { get; } = Enum.GetValues<FanSensorSource>();

    [ObservableProperty] private bool _globalFanControlEnabled;
    [ObservableProperty] private bool _isAutoSmartActive;
    [ObservableProperty] private bool _canWriteFans;
    [ObservableProperty] private bool _capabilityBannerVisible;
    [ObservableProperty] private string _capabilityBannerText = string.Empty;
    [ObservableProperty] private string _autoSmartStatusText = string.Empty;
    [ObservableProperty] private float _emergencyTemperatureC = 85f;
    [ObservableProperty] private FanChannelItemViewModel? _selectedChannel;
    [ObservableProperty] private bool _selectedCurveEnabled;
    [ObservableProperty] private FanSensorSource _selectedSensorSource = FanSensorSource.Cpu;
    [ObservableProperty] private float _selectedHysteresisC = 2.0f;
    [ObservableProperty] private float _selectedSmoothingFactor = 0.35f;
    [ObservableProperty] private IList<FanCurvePoint>? _selectedCurvePoints;
    [ObservableProperty] private double _liveSourceTempC;
    [ObservableProperty] private double _liveCurrentPwm;
    [ObservableProperty] private string _statusBanner = "Rilevamento canali PWM scheda madre in corso...";

    // Manual fan renaming state (preserved cleanly across 1s RPM/PWM ticks!)
    [ObservableProperty] private bool _isRenamingChannel;
    [ObservableProperty] private string _renameDraft = string.Empty;
    [ObservableProperty] private bool _canResetChannelName;
    [ObservableProperty] private string _selectedChannelOriginalName = string.Empty;

    private readonly Func<bool> _isUiVisible;

    public event EventHandler? RenameEditorOpened;

    public FansViewModel(
        ConfigService configService,
        FanControllerService fanController,
        Dispatcher dispatcher,
        Func<bool>? isUiVisible = null)
    {
        _configService = configService;
        _fanController = fanController;
        _dispatcher = dispatcher;
        _isUiVisible = isUiVisible ?? (() => true);

        _isLoading = true;
        GlobalFanControlEnabled = _configService.Current.Fans.Enabled;
        IsAutoSmartActive = _configService.Current.Fans.Enabled && _configService.Current.Fans.AutoSmartEnabled;
        EmergencyTemperatureC = _configService.Current.Fans.EmergencyTemperatureC;
        _isLoading = false;

        RefreshAutoSmartStatusText();
        _fanController.ChannelsUpdated += OnChannelsUpdated;
    }

    public void SyncFromLiveService()
    {
        var snapshots = _fanController.Channels;
        _dispatcher.BeginInvoke(() =>
        {
            ApplyChannelSnapshotsInPlace(snapshots);
            RefreshAutoSmartStatusText();
        }, DispatcherPriority.Background);
    }

    private void OnChannelsUpdated(object? sender, IReadOnlyList<FanChannelSnapshot> snapshots)
    {
        if (!_isUiVisible())
            return;

        _dispatcher.BeginInvoke(() =>
        {
            ApplyChannelSnapshotsInPlace(snapshots);
            RefreshAutoSmartStatusText();
        }, DispatcherPriority.Background);
    }

    private void ApplyChannelSnapshotsInPlace(IReadOnlyList<FanChannelSnapshot> snapshots)
    {
        var capability = _fanController.CurrentCapability;
        CanWriteFans = capability == FanControlCapability.ReadWrite;

        if (capability == FanControlCapability.ReadOnly)
        {
            CapabilityBannerVisible = true;
            CapabilityBannerText = Application.Current?.TryFindResource("Str_FanCapabilityReadOnly") as string
                ?? "Modalità sola lettura: sensori RPM visibili, nessun canale PWM scrivibile rilevato.";
        }
        else if (capability == FanControlCapability.Unsupported)
        {
            CapabilityBannerVisible = true;
            CapabilityBannerText = Application.Current?.TryFindResource("Str_FanCapabilityUnsupported") as string
                ?? "Controllo ventole non supportato su questa scheda madre o permessi amministrativi assenti.";
        }
        else
        {
            CapabilityBannerVisible = false;
            CapabilityBannerText = string.Empty;
        }

        if (snapshots.Count == 0)
        {
            if (Channels.Count > 0)
                Channels.Clear();
            StatusBanner = Application.Current?.TryFindResource("Str_NoPwmHint") as string
                ?? "Nessun controller PWM compatibile rilevato.";
            SelectedChannel = null;
            return;
        }

        // Remove only channels that disappeared
        var incomingIds = new HashSet<string>(snapshots.Select(s => s.ControlIdentifier), StringComparer.OrdinalIgnoreCase);
        for (int i = Channels.Count - 1; i >= 0; i--)
        {
            if (!incomingIds.Contains(Channels[i].ControlIdentifier))
                Channels.RemoveAt(i);
        }

        // Update existing channels IN-PLACE (zero ListBox selection loss, zero Rename TextBox focus loss!)
        foreach (var snap in snapshots)
        {
            var existing = Channels.FirstOrDefault(
                c => string.Equals(c.ControlIdentifier, snap.ControlIdentifier, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                existing.UpdateInPlace(snap);
            }
            else
            {
                Channels.Add(new FanChannelItemViewModel(snap));
            }
        }

        int writableCount = snapshots.Count(s => s.IsWritable);
        StatusBanner = snapshots[0].IsSimulated
            ? $"Canali virtuali attivi ({snapshots.Count} canali PWM — Modalità simulatore)."
            : (writableCount > 0
                ? $"Rilevati {writableCount} canali PWM controllabili — Fail-Safe BIOS attivo (emergenza ≥ {EmergencyTemperatureC:0}°C → 100%)."
                : $"Rilevati {snapshots.Count} sensori RPM in sola lettura (controllo PWM gestito dal BIOS).");

        if (SelectedChannel is null && Channels.Count > 0)
        {
            SelectedChannel = Channels[0];
        }
        else if (SelectedChannel is not null)
        {
            LiveSourceTempC = SelectedChannel.SourceTempC;
            LiveCurrentPwm = SelectedChannel.CurrentPwmPercent;
            CanResetChannelName = HardwareProfileStore.HasCustomName(
                _configService.Current.Fans,
                _fanController.ActiveMotherboardId,
                SelectedChannel.ControlIdentifier);
            SelectedChannelOriginalName = !string.IsNullOrWhiteSpace(SelectedChannel.OriginalName) && CanResetChannelName
                ? SelectedChannel.OriginalName
                : string.Empty;
        }
    }

    private void RefreshAutoSmartStatusText()
    {
        IsAutoSmartActive = _configService.Current.Fans.Enabled && _configService.Current.Fans.AutoSmartEnabled;
        if (!IsAutoSmartActive)
        {
            AutoSmartStatusText = string.Empty;
            return;
        }

        if (_fanController.IsAutoSmartGamingActive)
        {
            string fmt = Application.Current?.TryFindResource("Str_AutoSmartStatusGaming") as string
                ?? "Raffreddamento automatico: In gioco (Performance)";
            string proc = _fanController.ActiveGameProcessName;
            AutoSmartStatusText = string.IsNullOrWhiteSpace(proc) ? fmt : $"{fmt} — {proc}";
        }
        else
        {
            AutoSmartStatusText = Application.Current?.TryFindResource("Str_AutoSmartStatusIdle") as string
                ?? "Raffreddamento automatico: Idle (Silenziosa)";
        }
    }

    partial void OnGlobalFanControlEnabledChanged(bool value)
    {
        if (_isLoading) return;
        _configService.Update(c =>
        {
            c.Fans.Enabled = value;
            if (!value)
                c.Fans.AutoSmartEnabled = false;
        });
        if (!value)
            _fanController.RestoreDefaultFanControl();
        RefreshAutoSmartStatusText();
    }

    partial void OnEmergencyTemperatureCChanged(float value)
    {
        if (_isLoading) return;
        _configService.Update(c => c.Fans.EmergencyTemperatureC = value);
    }

    partial void OnSelectedChannelChanged(FanChannelItemViewModel? value)
    {
        IsRenamingChannel = false;

        if (value is null)
        {
            SelectedCurvePoints = null;
            CanResetChannelName = false;
            SelectedChannelOriginalName = string.Empty;
            return;
        }

        var curve = _fanController.GetOrCreateCurveConfig(value.ControlIdentifier, value.DisplayName);
        _isLoading = true;
        try
        {
            SelectedCurveEnabled = curve.Enabled;
            SelectedSensorSource = curve.SensorSource;
            SelectedHysteresisC = curve.HysteresisC;
            SelectedSmoothingFactor = curve.SmoothingFactor;
            SelectedCurvePoints = curve.Points;
            LiveSourceTempC = value.SourceTempC;
            LiveCurrentPwm = value.CurrentPwmPercent;
            CanResetChannelName = FanPresets.HasCustomName(_configService.Current.Fans, value.ControlIdentifier);
            SelectedChannelOriginalName = !string.IsNullOrWhiteSpace(value.OriginalName) && CanResetChannelName
                ? value.OriginalName
                : string.Empty;
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnSelectedCurveEnabledChanged(bool value) => UpdateSelectedCurve(c => c.Enabled = value);
    partial void OnSelectedSensorSourceChanged(FanSensorSource value) => UpdateSelectedCurve(c => c.SensorSource = value);
    partial void OnSelectedHysteresisCChanged(float value) => UpdateSelectedCurve(c => c.HysteresisC = value);
    partial void OnSelectedSmoothingFactorChanged(float value) => UpdateSelectedCurve(c => c.SmoothingFactor = value);

    public void NotifyCurvePointsEdited()
    {
        _configService.Update(c => c.Fans.AutoSmartEnabled = false);
        RefreshAutoSmartStatusText();
    }

    private void UpdateSelectedCurve(Action<FanCurveConfig> mutator)
    {
        if (_isLoading || SelectedChannel is null)
            return;

        var curve = _fanController.GetOrCreateCurveConfig(SelectedChannel.ControlIdentifier, SelectedChannel.DisplayName);
        mutator(curve);
        _configService.Save();
    }

    // =========================================================================
    // GLOBAL 1-CLICK PRESETS (ALL FANS TOGETHER, INCLUDING AUTO SMART)
    // =========================================================================
    [RelayCommand]
    private void ApplyGlobalAutoSmartPreset() => ApplyGlobalPresetCore(FanGlobalPreset.AutoSmart, "Str_PresetAutoSmart", "Raffreddamento automatico");

    [RelayCommand]
    private void ApplyGlobalSilentPreset() => ApplyGlobalPresetCore(FanGlobalPreset.Silent, "Str_PresetSilent", "Silenziosa");

    [RelayCommand]
    private void ApplyGlobalBalancedPreset() => ApplyGlobalPresetCore(FanGlobalPreset.Balanced, "Str_PresetBalanced", "Bilanciata");

    [RelayCommand]
    private void ApplyGlobalPerformancePreset() => ApplyGlobalPresetCore(FanGlobalPreset.Performance, "Str_PresetPerformance", "Performance");

    [RelayCommand]
    private void ApplyGlobalFullSpeedPreset() => ApplyGlobalPresetCore(FanGlobalPreset.FullSpeed, "Str_PresetFullSpeed", "Full Speed (100%)");

    [RelayCommand]
    private void ApplyGlobalBiosAutoPreset() => ApplyGlobalPresetCore(FanGlobalPreset.BiosAuto, "Str_PresetBiosAuto", "BIOS Auto");

    private void ApplyGlobalPresetCore(FanGlobalPreset preset, string labelKey, string fallbackLabel)
    {
        _fanController.ApplyGlobalPreset(preset);

        _isLoading = true;
        try
        {
            GlobalFanControlEnabled = _configService.Current.Fans.Enabled;

            if (SelectedChannel is not null)
            {
                var curve = _fanController.GetOrCreateCurveConfig(SelectedChannel.ControlIdentifier, SelectedChannel.DisplayName);
                SelectedCurveEnabled = curve.Enabled;
                SelectedCurvePoints = null;
                SelectedCurvePoints = curve.Points;
            }
        }
        finally
        {
            _isLoading = false;
        }

        RefreshAutoSmartStatusText();

        string label = Application.Current?.TryFindResource(labelKey) as string ?? fallbackLabel;
        string fmt = Application.Current?.TryFindResource("Str_FanGlobalApplied") as string
            ?? "Preset globale applicato a tutte le ventole: {0}";
        StatusBanner = string.Format(fmt, label);
    }

    // =========================================================================
    // MANUAL FAN RENAMING
    // =========================================================================
    [RelayCommand]
    private void BeginRenameChannel()
    {
        if (SelectedChannel is null)
            return;

        RenameDraft = SelectedChannel.DisplayName;
        IsRenamingChannel = true;
        RenameEditorOpened?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ConfirmRenameChannel()
    {
        if (SelectedChannel is null)
        {
            IsRenamingChannel = false;
            return;
        }

        string? trimmed = string.IsNullOrWhiteSpace(RenameDraft) ? null : RenameDraft.Trim();
        _fanController.SetCustomFanName(SelectedChannel.ControlIdentifier, trimmed);
        IsRenamingChannel = false;
        CanResetChannelName = FanPresets.HasCustomName(_configService.Current.Fans, SelectedChannel.ControlIdentifier);
    }

    [RelayCommand]
    private void CancelRenameChannel()
    {
        IsRenamingChannel = false;
    }

    [RelayCommand]
    private void ResetChannelName()
    {
        if (SelectedChannel is null)
            return;

        _fanController.SetCustomFanName(SelectedChannel.ControlIdentifier, null);
        IsRenamingChannel = false;
        CanResetChannelName = false;
        SelectedChannelOriginalName = string.Empty;
    }

    [RelayCommand]
    private void RestoreBiosDefaults()
    {
        ApplyGlobalBiosAutoPreset();
    }

    // =========================================================================
    // PER-FAN PRESETS (SINGLE SELECTED CHANNEL)
    // =========================================================================
    [RelayCommand]
    private void ApplySilentPreset() => ApplyPointsPreset(FanPresets.CreatePresetPoints(FanGlobalPreset.Silent));

    [RelayCommand]
    private void ApplyBalancedPreset() => ApplyPointsPreset(FanPresets.CreatePresetPoints(FanGlobalPreset.Balanced));

    [RelayCommand]
    private void ApplyPerformancePreset() => ApplyPointsPreset(FanPresets.CreatePresetPoints(FanGlobalPreset.Performance));

    private void ApplyPointsPreset(List<FanCurvePoint> preset)
    {
        if (SelectedChannel is null)
            return;

        var curve = _fanController.GetOrCreateCurveConfig(SelectedChannel.ControlIdentifier, SelectedChannel.DisplayName);
        curve.Points = preset;
        _configService.Current.Fans.AutoSmartEnabled = false;
        SelectedCurvePoints = null;
        SelectedCurvePoints = curve.Points;
        _configService.Save();
        RefreshAutoSmartStatusText();
    }
}
