using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoofDisplayManager.Core.Fans;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App.ViewModels;

public sealed partial class FansViewModel : ObservableObject
{
    private readonly ConfigService _configService;
    private readonly FanControllerService _fanController;
    private readonly Dispatcher _dispatcher;
    private bool _isLoading;

    public ObservableCollection<FanChannelSnapshot> Channels { get; } = new();
    public FanSensorSource[] AvailableSensorSources { get; } = Enum.GetValues<FanSensorSource>();

    [ObservableProperty] private bool _globalFanControlEnabled;
    [ObservableProperty] private float _emergencyTemperatureC = 85f;
    [ObservableProperty] private FanChannelSnapshot? _selectedChannel;
    [ObservableProperty] private bool _selectedCurveEnabled;
    [ObservableProperty] private FanSensorSource _selectedSensorSource = FanSensorSource.Cpu;
    [ObservableProperty] private float _selectedHysteresisC = 2.0f;
    [ObservableProperty] private float _selectedSmoothingFactor = 0.35f;
    [ObservableProperty] private IList<FanCurvePoint>? _selectedCurvePoints;
    [ObservableProperty] private double _liveSourceTempC;
    [ObservableProperty] private double _liveCurrentPwm;
    [ObservableProperty] private string _statusBanner = "Rilevamento canali PWM scheda madre in corso...";

    // Manual fan renaming state
    [ObservableProperty] private bool _isRenamingChannel;
    [ObservableProperty] private string _renameDraft = string.Empty;
    [ObservableProperty] private bool _canResetChannelName;
    [ObservableProperty] private string _selectedChannelOriginalName = string.Empty;

    public FansViewModel(ConfigService configService, FanControllerService fanController, Dispatcher dispatcher)
    {
        _configService = configService;
        _fanController = fanController;
        _dispatcher = dispatcher;

        _isLoading = true;
        GlobalFanControlEnabled = _configService.Current.Fans.Enabled;
        EmergencyTemperatureC = _configService.Current.Fans.EmergencyTemperatureC;
        _isLoading = false;

        _fanController.ChannelsUpdated += OnChannelsUpdated;
    }

    private void OnChannelsUpdated(object? sender, IReadOnlyList<FanChannelSnapshot> snapshots)
    {
        _dispatcher.BeginInvoke(() =>
        {
            string? selectedId = SelectedChannel?.ControlIdentifier;
            Channels.Clear();
            foreach (var ch in snapshots)
                Channels.Add(ch);

            if (snapshots.Count == 0)
            {
                StatusBanner = "Nessun canale PWM rilevato. Avvia come Amministratore su Windows (o attiva Modalità Mock nella tab Display per testare l'editor).";
                SelectedChannel = null;
                return;
            }

            StatusBanner = snapshots[0].IsSimulated
                ? "Canali virtuali ASUS TUF X670E-PLUS attivi (Modalità Simulatore)."
                : $"Rilevati {snapshots.Count} canali PWM hardware — Fail-Safe BIOS attivo (emergenza ≥ {EmergencyTemperatureC:0}°C → 100%).";

            var match = selectedId is not null
                ? Channels.FirstOrDefault(c => c.ControlIdentifier == selectedId)
                : Channels[0];

            if (match is not null)
            {
                if (SelectedChannel?.ControlIdentifier != match.ControlIdentifier)
                {
                    SelectedChannel = match;
                }
                else
                {
                    // Keep SelectedChannel snapshot fresh (including renamed DisplayName) without resetting rename draft
                    bool nameChanged = !string.Equals(SelectedChannel.DisplayName, match.DisplayName, StringComparison.Ordinal);
                    if (nameChanged)
                    {
                        SelectedChannel = match;
                    }
                    else
                    {
                        LiveSourceTempC = match.SourceTempC;
                        LiveCurrentPwm = match.CurrentPwmPercent;
                    }
                }
            }
        }, DispatcherPriority.Background);
    }

    partial void OnGlobalFanControlEnabledChanged(bool value)
    {
        if (_isLoading) return;
        _configService.Update(c => c.Fans.Enabled = value);
        if (!value)
            _fanController.RestoreDefaultFanControl();
    }

    partial void OnEmergencyTemperatureCChanged(float value)
    {
        if (_isLoading) return;
        _configService.Update(c => c.Fans.EmergencyTemperatureC = value);
    }

    partial void OnSelectedChannelChanged(FanChannelSnapshot? value)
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
        _configService.Save();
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
    // GLOBAL 1-CLICK PRESETS (ALL FANS TOGETHER)
    // =========================================================================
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
        SelectedCurvePoints = null;
        SelectedCurvePoints = curve.Points;
        _configService.Save();
    }
}
