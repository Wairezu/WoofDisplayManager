using System.Text.Json;
using System.Text.Json.Serialization;

namespace WoofDisplayManager.Core.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DisplayMode
{
    GamingResources = 0,
    MusicNowPlaying = 1,
    AmbientWeather = 2,
    ScreenCast = 3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScreenCastSourceKind
{
    Monitor = 0,
    Window = 1,
    Region = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ScreenCastFitMode
{
    Letterbox = 0,
    Crop = 1,
    Stretch = 2
}

/// <summary>
/// Unified 7-theme selector ("Temi e stile") applied consistently across
/// Gaming Stats, Music, Ambient Weather, Screen Cast status cards, and Wireless Notification popups.
/// Includes automatic migration from v1.0 / v1.1 and legacy/removed theme names with safe fallback to Clean.
/// </summary>
[JsonConverter(typeof(LcdThemeStyleJsonConverter))]
public enum LcdThemeStyle
{
    CleanModern = 0,
    CyberpunkSynthwave = 1,
    AncientRome = 3,
    Western = 4,
    ComicBook = 6,
    Pompompurin = 9,
    Retro8Bit = 11
}

/// <summary>
/// Tolerant JSON converter for <see cref="LcdThemeStyle"/> that cleanly migrates legacy/v1.0/v1.1 theme strings
/// and safely falls back all removed themes ("Matrix", "Digital Rain", "Lovecraft", "Lovecraftian", "Eldritch",
/// "Zelda", "Enchanted Realms", "Noir Vigilante", "DcStyle", "Heroic Pulse", "MarvelStyle", "Cybersecurity")
/// to <see cref="LcdThemeStyle.CleanModern"/>.
/// </summary>
public sealed class LcdThemeStyleJsonConverter : JsonConverter<LcdThemeStyle>
{
    public static LcdThemeStyle ParseOrMigrate(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return LcdThemeStyle.CleanModern;

        string trimmed = raw.Trim();

        // Removed themes: fall back safely to Clean
        if (trimmed.Equals("Cybersecurity", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Matrix", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("DigitalRain", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Digital Rain", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Lovecraft", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Lovecraftian", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Lovecraftiano", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Eldritch", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Zelda", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("EnchantedRealms", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Enchanted Realms", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("DcStyle", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("MarvelStyle", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("NoirVigilante", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Noir Vigilante", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("HeroicPulse", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Heroic Pulse", StringComparison.OrdinalIgnoreCase))
        {
            return LcdThemeStyle.CleanModern;
        }

        if (Enum.TryParse<LcdThemeStyle>(trimmed, ignoreCase: true, out var parsed)
            && Enum.IsDefined(typeof(LcdThemeStyle), parsed))
        {
            return parsed;
        }

        // Exact 7 display names + legacy aliases
        return trimmed.ToLowerInvariant() switch
        {
            "clean" or "clean & modern" => LcdThemeStyle.CleanModern,
            "cyberpunk" or "cyberterminal" or "vaporneon" or "outrunsunset" or "gamingcyberpunk" => LcdThemeStyle.CyberpunkSynthwave,
            "spqr" or "s.p.q.r." or "antica roma" => LcdThemeStyle.AncientRome,
            "western" => LcdThemeStyle.Western,
            "comics" or "comic book" or "fumetto" => LcdThemeStyle.ComicBook,
            "pompompurin" or "pastelpaws" or "pastel paws" => LcdThemeStyle.Pompompurin,
            "8-bit" or "8-bit retro" or "8bit" => LcdThemeStyle.Retro8Bit,
            _ => LcdThemeStyle.CleanModern
        };
    }

    public override LcdThemeStyle Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int num))
        {
            return Enum.IsDefined(typeof(LcdThemeStyle), num)
                ? (LcdThemeStyle)num
                : LcdThemeStyle.CleanModern;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            return ParseOrMigrate(reader.GetString());
        }

        return LcdThemeStyle.CleanModern;
    }

    public override void Write(Utf8JsonWriter writer, LcdThemeStyle value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToString());
    }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DisplayRotation
{
    Rotate0 = 0,
    Rotate90 = 90,
    Rotate180 = 180,
    Rotate270 = 270
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum FanSensorSource
{
    Cpu = 0,
    Gpu = 1,
    MaxCpuGpu = 2
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ArgbEffectMode
{
    Off = 0,
    Static = 1,
    Breathing = 2,
    Rainbow = 3,
    TemperatureReactive = 4,
    MusicSync = 5
}

public sealed class AppConfig
{
    public DisplayConfig Display { get; set; } = new();
    public ScreenCastConfig ScreenCast { get; set; } = new();
    public AutoSwitchConfig AutoSwitch { get; set; } = new();
    public WeatherConfig Weather { get; set; } = new();
    public FanConfig Fans { get; set; } = new();
    public ArgbConfig Argb { get; set; } = new();
    public BatteryMonitorConfig Battery { get; set; } = new();
    public GeneralConfig General { get; set; } = new();
}

public sealed class BatteryMonitorConfig
{
    public bool Enabled { get; set; } = true;
    public int LowBatteryThresholdPercent { get; set; } = 20;
    public int PollIntervalSeconds { get; set; } = 45;
    public int AlertCooldownMinutes { get; set; } = 30;

    // WOOF Wireless Smart Notifications (v1.1)
    public bool LowBatteryAlertEnabled { get; set; } = true;
    public bool ChargeCompleteAlertEnabled { get; set; } = true;
    public bool DisconnectAlertEnabled { get; set; } = false;
    public bool ConnectAlertEnabled { get; set; } = false;
    public bool SilenceNonUrgentDuringGaming { get; set; } = true;

    // Persistent WOOF-internal device aliases (StableDeviceId -> CustomAlias)
    public Dictionary<string, string> DeviceAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Per-device notification overrides (StableDeviceId -> Rule)
    public Dictionary<string, WirelessDeviceNotificationRule> DeviceNotificationOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class WirelessDeviceNotificationRule
{
    public int? LowBatteryThresholdOverride { get; set; }
    public bool? LowBatteryAlertEnabled { get; set; }
    public bool? ChargeCompleteAlertEnabled { get; set; }
    public bool? DisconnectAlertEnabled { get; set; }
    public bool? ConnectAlertEnabled { get; set; }

    public bool HasAnyOverride =>
        LowBatteryThresholdOverride.HasValue
        || LowBatteryAlertEnabled.HasValue
        || ChargeCompleteAlertEnabled.HasValue
        || DisconnectAlertEnabled.HasValue
        || ConnectAlertEnabled.HasValue;
}

public sealed class ScreenCastConfig
{
    public ScreenCastSourceKind SourceKind { get; set; } = ScreenCastSourceKind.Monitor;
    public string MonitorDeviceName { get; set; } = string.Empty;
    public string WindowTitleHint { get; set; } = string.Empty;
    public string WindowProcessHint { get; set; } = string.Empty;
    public int RegionX { get; set; } = 0;
    public int RegionY { get; set; } = 0;
    public int RegionWidth { get; set; } = 640;
    public int RegionHeight { get; set; } = 480;
    public bool LockAspect4By3 { get; set; } = true;
    public ScreenCastFitMode FitMode { get; set; } = ScreenCastFitMode.Crop;
    public int TargetFps { get; set; } = 15;
    public bool ShowCursor { get; set; } = false;
}

public sealed class DisplayConfig
{
    public DisplayMode ManualMode { get; set; } = DisplayMode.GamingResources;
    public LcdThemeStyle ThemeStyle { get; set; } = LcdThemeStyle.CleanModern;
    public string AccentColorHex { get; set; } = "#F4F738";
    public int BrightnessPercent { get; set; } = 100;
    public DisplayRotation Rotation { get; set; } = DisplayRotation.Rotate90;
    public bool SwapWireAxes { get; set; } = true;
    public bool InvertRgb565ByteOrder { get; set; } = false;
    public bool UseMockDisplay { get; set; } = false;
    public int GifFps { get; set; } = 15;
    public bool ShowRamInGb { get; set; } = true;
    public bool EnableRtssFpsFallback { get; set; } = true;
    public string? GamingBackgroundPath { get; set; }
    public string? AmbientBackgroundPath { get; set; }
    public string GamingBackgroundColorHex { get; set; } = "#120E1B";
    public string AmbientBackgroundColorHex { get; set; } = "#120E1B";
    public int BackgroundOverlayOpacity { get; set; } = 45;
}

public sealed class AutoSwitchConfig
{
    public bool Enabled { get; set; } = true;
    public bool PausedForScreenCast { get; set; } = false;
    public int GameIdleGraceSeconds { get; set; } = 5;
}

public sealed class WeatherConfig
{
    public string CityName { get; set; } = "Rome";
    public double Latitude { get; set; } = 41.9028;
    public double Longitude { get; set; } = 12.4964;
    public int RefreshIntervalMinutes { get; set; } = 20;
    public bool UseFahrenheit { get; set; } = false;
}

public sealed class FanConfig
{
    public bool Enabled { get; set; } = false;
    public bool AutoSmartEnabled { get; set; } = false;
    public string ActiveGlobalPreset { get; set; } = "BiosAuto";
    public float EmergencyTemperatureC { get; set; } = 85f;
    public int PollIntervalMs { get; set; } = 1500;
    public string LastMotherboardId { get; set; } = string.Empty;
    public Dictionary<string, FanHardwareProfile> HardwareProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<FanCurveConfig> Curves { get; set; } = new();
    public Dictionary<string, string> CustomNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class FanHardwareProfile
{
    public string MotherboardId { get; set; } = string.Empty;
    public List<FanCurveConfig> Curves { get; set; } = new();
    public Dictionary<string, string> CustomNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class FanCurveConfig
{
    public string ControlIdentifier { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool Enabled { get; set; } = false;
    public FanSensorSource SensorSource { get; set; } = FanSensorSource.Cpu;
    public float HysteresisC { get; set; } = 2.0f;
    public float SmoothingFactor { get; set; } = 0.35f;
    public List<FanCurvePoint> Points { get; set; } = new()
    {
        new FanCurvePoint(30f, 30f),
        new FanCurvePoint(50f, 45f),
        new FanCurvePoint(70f, 70f),
        new FanCurvePoint(82f, 100f)
    };
}

public sealed class FanCurvePoint
{
    public FanCurvePoint() { }

    public FanCurvePoint(float temperatureC, float speedPercent)
    {
        TemperatureC = temperatureC;
        SpeedPercent = speedPercent;
    }

    public float TemperatureC { get; set; }
    public float SpeedPercent { get; set; }
}

public sealed class ArgbConfig
{
    public bool Enabled { get; set; } = false;
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 6742;
    public bool AutoLaunchOpenRgb { get; set; } = false;
    public string OpenRgbExecutablePath { get; set; } = string.Empty;
    public bool GlobalSync { get; set; } = true;
    public ArgbEffectMode GlobalEffect { get; set; } = ArgbEffectMode.Static;
    public string StaticColorHex { get; set; } = "#F4F738";
    public int EffectSpeed { get; set; } = 50;
    public int BrightnessPercent { get; set; } = 100;
    public FanSensorSource TempReactiveSource { get; set; } = FanSensorSource.Cpu;
    public float TempColdC { get; set; } = 35f;
    public float TempWarmC { get; set; } = 60f;
    public float TempHotC { get; set; } = 80f;
    public string[] CustomColorPresets { get; set; } = ["#F4F738", "#9D4EDD", "#00F0FF"];
    public Dictionary<string, ArgbDeviceOverride> DeviceOverrides { get; set; } = new();

    public static readonly string[] DefaultCustomColorPresets = ["#F4F738", "#9D4EDD", "#00F0FF"];

    public string[] EnsureCustomColorPresets()
    {
        if (CustomColorPresets is null || CustomColorPresets.Length < 3)
        {
            var normalized = new string[3];
            for (int i = 0; i < 3; i++)
            {
                string? existing = CustomColorPresets is not null && i < CustomColorPresets.Length
                    ? CustomColorPresets[i]
                    : null;
                normalized[i] = string.IsNullOrWhiteSpace(existing)
                    ? DefaultCustomColorPresets[i]
                    : existing.Trim();
            }
            CustomColorPresets = normalized;
        }
        else
        {
            for (int i = 0; i < 3; i++)
            {
                if (string.IsNullOrWhiteSpace(CustomColorPresets[i]))
                    CustomColorPresets[i] = DefaultCustomColorPresets[i];
            }
        }
        return CustomColorPresets;
    }
}

public sealed class ArgbDeviceOverride
{
    public bool Enabled { get; set; } = true;
    public ArgbEffectMode Effect { get; set; } = ArgbEffectMode.Static;
    public string StaticColorHex { get; set; } = "#F4F738";
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppTheme
{
    LemonViolet = 0,
    Dark = 1,
    Light = 2,
    System = 3,
    Amoled = 4,
    Midnight = 5,
    WoofCyber = 6
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppColorMode
{
    WoofOriginal = 0,
    FollowLcdTheme = 1
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CloseBehavior
{
    AskEveryTime = 0,
    MinimizeToTray = 1,
    ExitApplication = 2
}

public sealed class GeneralConfig
{
    public string Language { get; set; } = "it";
    public AppTheme Theme { get; set; } = AppTheme.LemonViolet;
    public AppColorMode ColorMode { get; set; } = AppColorMode.WoofOriginal;
    public int SensorPollIntervalMs { get; set; } = 1000;
    public CloseBehavior CloseBehavior { get; set; } = CloseBehavior.AskEveryTime;

    [JsonIgnore]
    public bool MinimizeToTrayOnClose
    {
        get => CloseBehavior == CloseBehavior.MinimizeToTray;
        set => CloseBehavior = value ? CloseBehavior.MinimizeToTray : CloseBehavior.ExitApplication;
    }

    public bool ClearDisplayOnExit { get; set; } = true;
    public bool ClearDisplayOnSleep { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimizedToTray { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;
    public string LastSeenAppVersion { get; set; } = string.Empty;
    public string PendingPatchNotes { get; set; } = string.Empty;
    public string PendingPatchNotesVersion { get; set; } = string.Empty;
}
