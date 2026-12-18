using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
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
        "#F4F738", "#9D4EDD", "#FF0000", "#00FF00", "#0000FF", "#00D4FF",
        "#FF2E97", "#FF6B00", "#10B981", "#F59E0B", "#3B82F6", "#FFFFFF"
    ];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _host = "127.0.0.1";
    [ObservableProperty] private int _port = 6742;
    [ObservableProperty] private bool _autoLaunchOpenRgb;
    [ObservableProperty] private string _openRgbExecutablePath = string.Empty;
    [ObservableProperty] private bool _globalSync = true;
    [ObservableProperty] private ArgbEffectMode _globalEffect = ArgbEffectMode.Static;
    [ObservableProperty] private string _staticColorHex = "#F4F738";
    [ObservableProperty] private string _customPreset1Hex = "#F4F738";
    [ObservableProperty] private string _customPreset2Hex = "#9D4EDD";
    [ObservableProperty] private string _customPreset3Hex = "#00F0FF";
    [ObservableProperty] private int _colorRed = 244;
    [ObservableProperty] private int _colorGreen = 247;
    [ObservableProperty] private int _colorBlue = 56;
    [ObservableProperty] private int _brightnessPercent = 100;
    [ObservableProperty] private int _effectSpeed = 50;
    [ObservableProperty] private FanSensorSource _tempReactiveSource = FanSensorSource.Cpu;
    [ObservableProperty] private float _tempColdC = 35f;
    [ObservableProperty] private float _tempWarmC = 60f;
    [ObservableProperty] private float _tempHotC = 80f;
    [ObservableProperty] private string _statusText = "OpenRGB SDK disattivato";
    [ObservableProperty] private string _livePreviewColorHex = "#F4F738";

    // Diagnostics & LED Test
    [ObservableProperty] private bool _isDynamicLightingWarningVisible;
    [ObservableProperty] private bool _hasConflictingProcesses;
    [ObservableProperty] private string _conflictingProcessesText = string.Empty;
    [ObservableProperty] private bool _isTestingLeds;
    [ObservableProperty] private string _testLedStatusText = string.Empty;

    // Selected device override (active when GlobalSync is false)
    [ObservableProperty] private OpenRgbDeviceInfo? _selectedDevice;
    [ObservableProperty] private bool _selectedDeviceEnabled = true;
    [ObservableProperty] private ArgbEffectMode _selectedDeviceEffect = ArgbEffectMode.Static;
    [ObservableProperty] private string _selectedDeviceColorHex = "#F4F738";
    private bool _syncingRgbSliders;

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

        _ = RefreshDiagnosticsAsync();
    }

    private void LoadFromConfig(ArgbConfig cfg)
    {
        _isLoading = true;
        try
        {
            Enabled = cfg.Enabled;
            Host = cfg.Host;
            Port = cfg.Port;
            AutoLaunchOpenRgb = cfg.AutoLaunchOpenRgb;
            OpenRgbExecutablePath = cfg.OpenRgbExecutablePath;
            GlobalSync = cfg.GlobalSync;
            GlobalEffect = cfg.GlobalEffect;
            StaticColorHex = cfg.StaticColorHex;
            var customPresets = cfg.EnsureCustomColorPresets();
            CustomPreset1Hex = customPresets[0];
            CustomPreset2Hex = customPresets[1];
            CustomPreset3Hex = customPresets[2];
            SyncSlidersFromHex(cfg.StaticColorHex);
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

    private void SyncSlidersFromHex(string? hex)
    {
        var rgb = Rgb24.FromHex(hex, new Rgb24(0xF4, 0xF7, 0x38));
        _syncingRgbSliders = true;
        try
        {
            ColorRed = rgb.R;
            ColorGreen = rgb.G;
            ColorBlue = rgb.B;
        }
        finally
        {
            _syncingRgbSliders = false;
        }
    }

    private void ApplyRgbSlidersToHex()
    {
        if (_isLoading || _syncingRgbSliders)
            return;

        string hex = new Rgb24(
            (byte)Math.Clamp(ColorRed, 0, 255),
            (byte)Math.Clamp(ColorGreen, 0, 255),
            (byte)Math.Clamp(ColorBlue, 0, 255)).ToHex();

        if (GlobalSync)
            StaticColorHex = hex;
        else
            SelectedDeviceColorHex = hex;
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
        _openRgbService.RequestImmediateUpdate();
    }

    partial void OnEnabledChanged(bool value) => UpdateConfig(c => c.Enabled = value);
    partial void OnHostChanged(string value) => UpdateConfig(c => c.Host = string.IsNullOrWhiteSpace(value) ? "127.0.0.1" : value.Trim());
    partial void OnPortChanged(int value) => UpdateConfig(c => c.Port = value);
    partial void OnAutoLaunchOpenRgbChanged(bool value) => UpdateConfig(c => c.AutoLaunchOpenRgb = value);
    partial void OnOpenRgbExecutablePathChanged(string value) => UpdateConfig(c => c.OpenRgbExecutablePath = value?.Trim() ?? string.Empty);
    partial void OnGlobalSyncChanged(bool value)
    {
        UpdateConfig(c => c.GlobalSync = value);
        SyncSlidersFromHex(value ? StaticColorHex : SelectedDeviceColorHex);
    }
    partial void OnGlobalEffectChanged(ArgbEffectMode value) => UpdateConfig(c => c.GlobalEffect = value);
    partial void OnStaticColorHexChanged(string value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            SyncSlidersFromHex(value);
            UpdateConfig(c => c.StaticColorHex = value.Trim());
        }
    }
    partial void OnColorRedChanged(int value) => ApplyRgbSlidersToHex();
    partial void OnColorGreenChanged(int value) => ApplyRgbSlidersToHex();
    partial void OnColorBlueChanged(int value) => ApplyRgbSlidersToHex();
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

            if (!GlobalSync)
                SyncSlidersFromHex(SelectedDeviceColorHex);
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnSelectedDeviceEnabledChanged(bool value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceEffectChanged(ArgbEffectMode value) => SaveSelectedDeviceOverride();
    partial void OnSelectedDeviceColorHexChanged(string value)
    {
        if (!GlobalSync && !string.IsNullOrWhiteSpace(value))
            SyncSlidersFromHex(value);
        SaveSelectedDeviceOverride();
    }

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
                StaticColorHex = string.IsNullOrWhiteSpace(SelectedDeviceColorHex) ? "#F4F738" : SelectedDeviceColorHex.Trim()
            };
        });
    }

    [RelayCommand]
    private void SetPresetColor(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return;

        if (GlobalSync)
            StaticColorHex = hex;
        else
            SelectedDeviceColorHex = hex;
    }

    [RelayCommand]
    private void ApplyCustomPreset(string? slotParameter)
    {
        string hex = slotParameter switch
        {
            "1" => CustomPreset1Hex,
            "2" => CustomPreset2Hex,
            "3" => CustomPreset3Hex,
            _ => string.Empty
        };

        if (!string.IsNullOrWhiteSpace(hex))
            SetPresetColor(hex);
    }

    [RelayCommand]
    private void SaveCustomPreset(string? slotParameter)
    {
        if (!int.TryParse(slotParameter, out int slot) || slot < 1 || slot > 3)
            return;

        string currentHex = new Rgb24(
            (byte)Math.Clamp(ColorRed, 0, 255),
            (byte)Math.Clamp(ColorGreen, 0, 255),
            (byte)Math.Clamp(ColorBlue, 0, 255)).ToHex();

        switch (slot)
        {
            case 1: CustomPreset1Hex = currentHex; break;
            case 2: CustomPreset2Hex = currentHex; break;
            case 3: CustomPreset3Hex = currentHex; break;
        }

        _configService.Update(c =>
        {
            var presets = c.Argb.EnsureCustomColorPresets();
            presets[slot - 1] = currentHex;
        });
    }

    [RelayCommand]
    private void Reconnect()
    {
        Enabled = true;
        _openRgbService.RequestReconnect();
        _ = RefreshDiagnosticsAsync();
    }

    [RelayCommand]
    private async Task RefreshDiagnosticsAsync()
    {
        var report = await Task.Run(OpenRgbDiagnosticsService.Collect);
        await _dispatcher.InvokeAsync(() =>
        {
            IsDynamicLightingWarningVisible = report.IsWindowsDynamicLightingEnabled;
            HasConflictingProcesses = report.ConflictingProcesses.Count > 0;
            ConflictingProcessesText = string.Join(", ", report.ConflictingProcesses);
        });
    }

    [RelayCommand]
    private void OpenWindowsDynamicLightingSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:personalization-lighting",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch failures
        }
    }

    [RelayCommand]
    private void BrowseOpenRgbExecutable()
    {
        string? initialDir = !string.IsNullOrWhiteSpace(OpenRgbExecutablePath) && File.Exists(OpenRgbExecutablePath)
            ? Path.GetDirectoryName(OpenRgbExecutablePath)
            : Path.GetDirectoryName(OpenRgbDiagnosticsService.DetectDefaultOpenRgbExecutable() ?? string.Empty);

        var dialog = new OpenFileDialog
        {
            Title = "WoofDisplayHub — OpenRGB.exe",
            Filter = "OpenRGB Executable (OpenRGB.exe;*.exe)|OpenRGB.exe;*.exe|All files (*.*)|*.*",
            InitialDirectory = !string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir) ? initialDir : string.Empty
        };

        if (dialog.ShowDialog() == true)
        {
            OpenRgbExecutablePath = dialog.FileName;
        }
    }

    [RelayCommand]
    private void LaunchOpenRgbNow()
    {
        string path = OpenRgbExecutablePath;
        if (string.IsNullOrWhiteSpace(path))
        {
            string? detected = OpenRgbDiagnosticsService.DetectDefaultOpenRgbExecutable();
            if (!string.IsNullOrWhiteSpace(detected))
            {
                OpenRgbExecutablePath = detected;
                path = detected;
            }
        }

        if (OpenRgbService.TryLaunchOpenRgbServer(path))
        {
            Enabled = true;
            _openRgbService.RequestReconnect();
        }
    }

    [RelayCommand]
    private async Task TestDeviceLedsAsync(OpenRgbDeviceInfo? device)
    {
        if (device is null || IsTestingLeds)
            return;

        IsTestingLeds = true;
        TestLedStatusText = $"RGB Test ({device.Name}): Rosso → Verde → Blu...";
        try
        {
            bool ok = await _openRgbService.TestDeviceLedsAsync(device.DeviceIndex);
            TestLedStatusText = ok
                ? $"RGB Test OK: {device.Name} ({device.LedCount} LED)"
                : $"RGB Test fallito su {device.Name}";
        }
        finally
        {
            IsTestingLeds = false;
        }
    }
}
