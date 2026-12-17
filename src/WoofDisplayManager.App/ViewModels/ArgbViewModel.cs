using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WoofDisplayManager.Core.Argb;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;

namespace WoofDisplayManager.App.ViewModels;

public sealed partial class ArgbViewModel : ObservableObject
{
    private readonly ConfigService _configService;
    private readonly OpenRgbService _openRgbService;
    private readonly Dispatcher _dispatcher;
    private bool _isLoading;

    public ObservableCollection<OpenRgbDeviceInfo> Devices { get; } = new();
    public ArgbEffectMode[] AvailableEffects { get; } = Enum.GetValues<ArgbEffectMode>();
    public FanSensorSource[] AvailableTempSources { get; } = Enum.GetValues<FanSensorSource>();
    public string[] ColorPresets { get; } =
    [
        "#00D4FF", "#7C3AED", "#10B981", "#F59E0B", "#EF4444", "#EC4899", "#3B82F6", "#FFFFFF"
    ];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _host = "127.0.0.1";
    [ObservableProperty] private int _port = 6742;
    [ObservableProperty] private bool _globalSync = true;
    [ObservableProperty] private ArgbEffectMode _globalEffect = ArgbEffectMode.Static;
    [ObservableProperty] private string _staticColorHex = "#00D4FF";
    [ObservableProperty] private int _brightnessPercent = 100;
    [ObservableProperty] private int _effectSpeed = 50;
    [ObservableProperty] private FanSensorSource _tempReactiveSource = FanSensorSource.Cpu;
    [ObservableProperty] private float _tempColdC = 35f;
    [ObservableProperty] private float _tempWarmC = 60f;
    [ObservableProperty] private float _tempHotC = 80f;
    [ObservableProperty] private string _statusText = "OpenRGB SDK disattivato";
    [ObservableProperty] private string _livePreviewColorHex = "#00D4FF";

    // Selected device override (active when GlobalSync is false)
    [ObservableProperty] private OpenRgbDeviceInfo? _selectedDevice;
    [ObservableProperty] private bool _selectedDeviceEnabled = true;
    [ObservableProperty] private ArgbEffectMode _selectedDeviceEffect = ArgbEffectMode.Static;
    [ObservableProperty] private string _selectedDeviceColorHex = "#00D4FF";

    public ArgbViewModel(ConfigService configService, OpenRgbService openRgbService, Dispatcher dispatcher)
    {
        _configService = configService;
        _openRgbService = openRgbService;
        _dispatcher = dispatcher;

        LoadFromConfig(_configService.Current.Argb);

        _openRgbService.StatusChanged += (_, status) =>
            _dispatcher.BeginInvoke(() => StatusText = status, DispatcherPriority.Background);
        _openRgbService.PreviewColorChanged += (_, hex) =>
            _dispatcher.BeginInvoke(() => LivePreviewColorHex = hex, DispatcherPriority.Background);
        _openRgbService.DevicesChanged += OnDevicesChanged;

        StatusText = _openRgbService.StatusText;
        LivePreviewColorHex = _openRgbService.CurrentPreviewColorHex;
    }

    private void LoadFromConfig(ArgbConfig cfg)
    {
        _isLoading = true;
        try
        {
            Enabled = cfg.Enabled;
            Host = cfg.Host;
            Port = cfg.Port;
            GlobalSync = cfg.GlobalSync;
            GlobalEffect = cfg.GlobalEffect;
            StaticColorHex = cfg.StaticColorHex;
            BrightnessPercent = cfg.BrightnessPercent;
            EffectSpeed = cfg.EffectSpeed;
            TempReactiveSource = cfg.TempReactiveSource;
            TempColdC = cfg.TempColdC;
            TempWarmC = cfg.TempWarmC;
            TempHotC = cfg.TempHotC;
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void OnDevicesChanged(object? sender, IReadOnlyList<OpenRgbDeviceInfo> list)
    {
        _dispatcher.BeginInvoke(() =>
        {
            string? selectedName = SelectedDevice?.Name;
            Devices.Clear();
            foreach (var d in list)
                Devices.Add(d);

            SelectedDevice = selectedName is not null
                ? Devices.FirstOrDefault(d => d.Name == selectedName) ?? Devices.FirstOrDefault()
                : Devices.FirstOrDefault();
        }, DispatcherPriority.Background);
    }

    private void UpdateConfig(Action<ArgbConfig> mutator)
    {
        if (_isLoading) return;
        _configService.Update(c => mutator(c.Argb));
    }

    partial void OnEnabledChanged(bool value) => UpdateConfig(c => c.Enabled = value);
    partial void OnHostChanged(string value) => UpdateConfig(c => c.Host = string.IsNullOrWhiteSpace(value) ? "127.0.0.1" : value.Trim());
    partial void OnPortChanged(int value) => UpdateConfig(c => c.Port = value);
    partial void OnGlobalSyncChanged(bool value) => UpdateConfig(c => c.GlobalSync = value);
    partial void OnGlobalEffectChanged(ArgbEffectMode value) => UpdateConfig(c => c.GlobalEffect = value);
    partial void OnStaticColorHexChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            UpdateConfig(c => c.StaticColorHex = value.Trim());
    }
    partial void OnBrightnessPercentChanged(int value) => UpdateConfig(c => c.BrightnessPercent = value);
    partial void OnEffectSpeedChanged(int value) => UpdateConfig(c => c.EffectSpeed = value);
    partial void OnTempReactiveSourceChanged(FanSensorSource value) => UpdateConfig(c => c.TempReactiveSource = value);
    partial void OnTempColdCChanged(float value) => UpdateConfig(c => c.TempColdC = value);
    partial void OnTempWarmCChanged(float value) => UpdateConfig(c => c.TempWarmC = value);
    partial void OnTempHotCChanged(float value) => UpdateConfig(c => c.TempHotC = value);

    partial void OnSelectedDeviceChanged(OpenRgbDeviceInfo? value)
    {
        if (value is null) return;
        _isLoading = true;
        try
        {
            if (_configService.Current.Argb.DeviceOverrides.TryGetValue(value.Name, out var ov))
            {
                SelectedDeviceEnabled = ov.Enabled;
                SelectedDeviceEffect = ov.Effect;
                SelectedDeviceColorHex = ov.StaticColorHex;
            }
            else
            {
                SelectedDeviceEnabled = true;
                SelectedDeviceEffect = GlobalEffect;
                SelectedDeviceColorHex = StaticColorHex;
            }
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnSelectedDeviceEnabledChanged(bool value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceEffectChanged(ArgbEffectMode value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceColorHexChanged(string value) => SaveSelectedDeviceOverride();

    private void SaveSelectedDeviceOverride()
    {
        if (_isLoading || SelectedDevice is null)
            return;

        string name = SelectedDevice.Name;
        UpdateConfig(c =>
        {
            c.DeviceOverrides[name] = new ArgbDeviceOverride
            {
                Enabled = SelectedDeviceEnabled,
                Effect = SelectedDeviceEffect,
                StaticColorHex = string.IsNullOrWhiteSpace(SelectedDeviceColorHex) ? "#00D4FF" : SelectedDeviceColorHex.Trim()
            };
        });
    }

    [RelayCommand]
    private void SetPresetColor(string hex)
    {
        if (GlobalSync)
            StaticColorHex = hex;
        else
            SelectedDeviceColorHex = hex;
    }

    [RelayCommand]
    private void Reconnect()
    {
        Enabled = true;
        _openRgbService.RequestReconnect();
    }
}
