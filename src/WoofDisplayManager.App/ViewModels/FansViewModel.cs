using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
                    LiveSourceTempC = match.SourceTempC;
                    LiveCurrentPwm = match.CurrentPwmPercent;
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
        if (value is null)
        {
            SelectedCurvePoints = null;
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

    [RelayCommand]
    private void RestoreBiosDefaults()
    {
        GlobalFanControlEnabled = false;
        _fanController.RestoreDefaultFanControl();
        StatusBanner = "Controllo ventole ripristinato al BIOS (Default).";
    }

    [RelayCommand]
    private void ApplySilentPreset() => ApplyPointsPreset(
        [new(30, 25), new(55, 35), new(72, 60), new(82, 90)]);

    [RelayCommand]
    private void ApplyBalancedPreset() => ApplyPointsPreset(
        [new(30, 30), new(50, 45), new(70, 70), new(82, 100)]);

    [RelayCommand]
    private void ApplyPerformancePreset() => ApplyPointsPreset(
        [new(30, 45), new(50, 65), new(68, 85), new(78, 100)]);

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
