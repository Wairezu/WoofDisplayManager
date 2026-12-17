using System.Text.Json;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly object _syncLock = new();

    public string ConfigFilePath { get; }

    public AppConfig Current { get; private set; }

    public event EventHandler<AppConfig>? ConfigChanged;

    public ConfigService(string? customConfigPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customConfigPath))
        {
            ConfigFilePath = customConfigPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            ConfigFilePath = Path.Combine(appData, "WoofDisplayManager", "config.json");
        }

        Current = LoadInternal();
    }

    private AppConfig LoadInternal()
    {
        lock (_syncLock)
        {
            try
            {
                if (!File.Exists(ConfigFilePath))
                {
                    var defaultConfig = new AppConfig();
                    SaveInternal(defaultConfig);
                    return defaultConfig;
                }

                var json = File.ReadAllText(ConfigFilePath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                return Sanitize(loaded ?? new AppConfig());
            }
            catch
            {
                return new AppConfig();
            }
        }
    }

    public void Save()
    {
        lock (_syncLock)
        {
            Sanitize(Current);
            SaveInternal(Current);
        }

        ConfigChanged?.Invoke(this, Current);
    }

    public void Update(Action<AppConfig> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        lock (_syncLock)
        {
            mutator(Current);
            Sanitize(Current);
            SaveInternal(Current);
        }

        ConfigChanged?.Invoke(this, Current);
    }

    private void SaveInternal(AppConfig config)
    {
        var directory = Path.GetDirectoryName(ConfigFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempPath = ConfigFilePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, ConfigFilePath, overwrite: true);
    }

    private static AppConfig Sanitize(AppConfig cfg)
    {
        cfg.Display ??= new DisplayConfig();
        cfg.AutoSwitch ??= new AutoSwitchConfig();
        cfg.Weather ??= new WeatherConfig();
        cfg.Fans ??= new FanConfig();
        cfg.Argb ??= new ArgbConfig();
        cfg.General ??= new GeneralConfig();

        cfg.Display.BrightnessPercent = Math.Clamp(cfg.Display.BrightnessPercent, 0, 100);
        cfg.Display.GifFps = Math.Clamp(cfg.Display.GifFps, 1, 25);
        cfg.Display.BackgroundOverlayOpacity = Math.Clamp(cfg.Display.BackgroundOverlayOpacity, 0, 90);
        cfg.Weather.RefreshIntervalMinutes = Math.Clamp(cfg.Weather.RefreshIntervalMinutes, 10, 120);
        cfg.Fans.EmergencyTemperatureC = Math.Clamp(cfg.Fans.EmergencyTemperatureC, 65f, 105f);
        cfg.Fans.PollIntervalMs = Math.Clamp(cfg.Fans.PollIntervalMs, 500, 5000);
        cfg.Argb.BrightnessPercent = Math.Clamp(cfg.Argb.BrightnessPercent, 0, 100);
        cfg.Argb.EffectSpeed = Math.Clamp(cfg.Argb.EffectSpeed, 1, 100);
        cfg.Argb.Port = Math.Clamp(cfg.Argb.Port, 1, 65535);
        return cfg;
    }
}
