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
    public string ConfigDirectory => Path.GetDirectoryName(ConfigFilePath) ?? string.Empty;
    public bool WasMigratedFromLegacy { get; private set; }

    public AppConfig Current { get; private set; }

    public event EventHandler<AppConfig>? ConfigChanged;

    public ConfigService(string? customConfigPath = null, string? customLegacyConfigPath = null)
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        if (!string.IsNullOrWhiteSpace(customConfigPath))
        {
            ConfigFilePath = customConfigPath;
        }
        else
        {
            ConfigFilePath = Path.Combine(appData, "WoofDisplayHub", "config.json");
        }

        string? legacyPath = !string.IsNullOrWhiteSpace(customLegacyConfigPath)
            ? customLegacyConfigPath
            : (string.IsNullOrWhiteSpace(customConfigPath)
                ? Path.Combine(appData, "WoofDisplayManager", "config.json")
                : null);

        TryMigrateFromLegacy(legacyPath);
        Current = LoadInternal();
    }

    private void TryMigrateFromLegacy(string? legacyConfigPath)
    {
        if (string.IsNullOrWhiteSpace(legacyConfigPath))
            return;

        try
        {
            if (File.Exists(ConfigFilePath) || !File.Exists(legacyConfigPath))
                return;

            var targetDir = Path.GetDirectoryName(ConfigFilePath);
            if (!string.IsNullOrEmpty(targetDir))
                Directory.CreateDirectory(targetDir);

            File.Copy(legacyConfigPath, ConfigFilePath, overwrite: false);
            WasMigratedFromLegacy = true;

            // Also migrate local weather cache if present
            var legacyDir = Path.GetDirectoryName(legacyConfigPath);
            if (!string.IsNullOrEmpty(legacyDir) && !string.IsNullOrEmpty(targetDir))
            {
                var legacyWeather = Path.Combine(legacyDir, "weather_cache.json");
                var targetWeather = Path.Combine(targetDir, "weather_cache.json");
                if (File.Exists(legacyWeather) && !File.Exists(targetWeather))
                {
                    File.Copy(legacyWeather, targetWeather, overwrite: false);
                }
            }
        }
        catch
        {
            // Non-fatal; falls back cleanly to default config if legacy path is inaccessible
        }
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
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions) ?? new AppConfig();
                MigrateLegacyThemeFields(json, loaded);
                MigrateLegacyCloseBehavior(json, loaded);
                return Sanitize(loaded);
            }
            catch
            {
                return new AppConfig();
            }
        }
    }

    /// <summary>
    /// Transparently migrates pre-v0.9 configs that used dual Style / MusicAmbientStyle fields
    /// (including removed CyberTerminal / VaporNeon presets) into the unified Display.ThemeStyle.
    /// </summary>
    public static void MigrateLegacyThemeFields(string rawJson, AppConfig cfg)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return;

            if (!TryGetPropertyCaseInsensitive(doc.RootElement, "Display", out var displayEl)
                || displayEl.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            // If ThemeStyle is already present in JSON, LcdThemeStyleJsonConverter already handled it
            if (TryGetPropertyCaseInsensitive(displayEl, "ThemeStyle", out _))
                return;

            string? legacyMusicStyle = TryGetPropertyCaseInsensitive(displayEl, "MusicAmbientStyle", out var masEl)
                && masEl.ValueKind == JsonValueKind.String
                ? masEl.GetString()
                : null;

            string? legacyHudStyle = TryGetPropertyCaseInsensitive(displayEl, "Style", out var hudEl)
                && hudEl.ValueKind == JsonValueKind.String
                ? hudEl.GetString()
                : null;

            // Any legacy synth/cyber style migrates cleanly to CyberpunkSynthwave
            if (string.Equals(legacyHudStyle, "GamingCyberpunk", StringComparison.OrdinalIgnoreCase)
                || string.Equals(legacyMusicStyle, "OutrunSunset", StringComparison.OrdinalIgnoreCase)
                || string.Equals(legacyMusicStyle, "CyberTerminal", StringComparison.OrdinalIgnoreCase)
                || string.Equals(legacyMusicStyle, "VaporNeon", StringComparison.OrdinalIgnoreCase))
            {
                cfg.Display.ThemeStyle = LcdThemeStyle.CyberpunkSynthwave;
            }
            else
            {
                cfg.Display.ThemeStyle = LcdThemeStyle.CleanModern;
            }
        }
        catch
        {
            // Keep default cleanly if JSON inspection fails
        }
    }

    /// <summary>
    /// Migrates pre-v1.0 configs that stored a boolean General.MinimizeToTrayOnClose
    /// into the single unified General.CloseBehavior preference.
    /// Brand-new configs (or configs already containing CloseBehavior) are left untouched.
    /// </summary>
    public static void MigrateLegacyCloseBehavior(string rawJson, AppConfig cfg)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return;

            if (!TryGetPropertyCaseInsensitive(doc.RootElement, "General", out var generalEl)
                || generalEl.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (TryGetPropertyCaseInsensitive(generalEl, "CloseBehavior", out _))
                return;

            if (TryGetPropertyCaseInsensitive(generalEl, "MinimizeToTrayOnClose", out var legacyEl)
                && (legacyEl.ValueKind == JsonValueKind.True || legacyEl.ValueKind == JsonValueKind.False))
            {
                cfg.General.CloseBehavior = legacyEl.GetBoolean()
                    ? CloseBehavior.MinimizeToTray
                    : CloseBehavior.ExitApplication;
            }
        }
        catch
        {
            // Keep default AskEveryTime if JSON inspection fails
        }
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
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

    /// <summary>
    /// Restores all application preferences to factory defaults without deleting
    /// external user assets (images, GIFs, videos, or exported diagnostic logs).
    /// Preserves <see cref="GeneralConfig.LastSeenAppVersion"/> so patch notes do not falsely re-open.
    /// </summary>
    public void ResetToDefaults()
    {
        lock (_syncLock)
        {
            string preservedVersion = Current.General.LastSeenAppVersion;
            var fresh = new AppConfig();
            fresh.General.LastSeenAppVersion = preservedVersion;
            Current = Sanitize(fresh);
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
        cfg.ScreenCast ??= new ScreenCastConfig();
        cfg.AutoSwitch ??= new AutoSwitchConfig();
        cfg.Weather ??= new WeatherConfig();
        cfg.Fans ??= new FanConfig();
        cfg.Argb ??= new ArgbConfig();
        cfg.Battery ??= new BatteryMonitorConfig();
        cfg.General ??= new GeneralConfig();

        cfg.Display.BrightnessPercent = Math.Clamp(cfg.Display.BrightnessPercent, 0, 100);
        cfg.Display.GifFps = Math.Clamp(cfg.Display.GifFps, 1, 25);
        cfg.Display.BackgroundOverlayOpacity = Math.Clamp(cfg.Display.BackgroundOverlayOpacity, 0, 90);
        if (!Enum.IsDefined(typeof(LcdThemeStyle), cfg.Display.ThemeStyle))
            cfg.Display.ThemeStyle = LcdThemeStyle.CleanModern;

        cfg.AutoSwitch.GameIdleGraceSeconds = Math.Clamp(cfg.AutoSwitch.GameIdleGraceSeconds, 0, 15);
        cfg.Weather.RefreshIntervalMinutes = Math.Clamp(cfg.Weather.RefreshIntervalMinutes, 10, 120);
        cfg.Fans.EmergencyTemperatureC = Math.Clamp(cfg.Fans.EmergencyTemperatureC, 65f, 105f);
        cfg.Fans.PollIntervalMs = Math.Clamp(cfg.Fans.PollIntervalMs, 500, 5000);
        cfg.Argb.BrightnessPercent = Math.Clamp(cfg.Argb.BrightnessPercent, 0, 100);
        cfg.Argb.EffectSpeed = Math.Clamp(cfg.Argb.EffectSpeed, 1, 100);
        cfg.Argb.Port = Math.Clamp(cfg.Argb.Port, 1, 65535);
        cfg.Argb.EnsureCustomColorPresets();

        cfg.Battery.LowBatteryThresholdPercent = Math.Clamp(cfg.Battery.LowBatteryThresholdPercent, 5, 40);
        cfg.Battery.PollIntervalSeconds = Math.Clamp(cfg.Battery.PollIntervalSeconds, 15, 300);
        cfg.Battery.AlertCooldownMinutes = Math.Clamp(cfg.Battery.AlertCooldownMinutes, 1, 120);

        cfg.General.Language = cfg.General.Language?.ToLowerInvariant() switch
        {
            "en" => "en",
            _ => "it"
        };
        cfg.General.SensorPollIntervalMs = cfg.General.SensorPollIntervalMs switch
        {
            <= 600 => 500,
            >= 1750 => 2000,
            _ => 1000
        };
        return cfg;
    }
}
