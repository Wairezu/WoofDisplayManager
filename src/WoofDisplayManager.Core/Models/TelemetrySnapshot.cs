namespace WoofDisplayManager.Core.Models;

public sealed record HardwareSnapshot(
    float CpuTempC,
    float CpuLoadPercent,
    float GpuTempC,
    float GpuLoadPercent,
    float RamUsedGb,
    float RamTotalGb,
    float RamLoadPercent,
    string CpuName,
    string GpuName,
    bool HasHardwareData,
    DateTime TimestampUtc
)
{
    public static HardwareSnapshot Empty { get; } = new(
        0f, 0f, 0f, 0f, 0f, 0f, 0f, "CPU", "GPU", false, DateTime.MinValue);
}

public sealed record FpsSnapshot(
    bool IsGameActive,
    int CurrentFps,
    string ActiveProcessName,
    string Source,
    DateTime LastActiveUtc
)
{
    public static FpsSnapshot Empty { get; } = new(false, 0, string.Empty, "None", DateTime.MinValue);
}

public sealed record MediaSnapshot(
    bool HasActiveSession,
    bool IsPlaying,
    string Title,
    string Artist,
    string AlbumTitle,
    byte[]? ThumbnailBytes,
    string DominantColorHex,
    string TrackKey,
    string SourceAppName = ""
)
{
    public static MediaSnapshot Empty { get; } = new(
        false, false, "Nessuna riproduzione", "Avvia Spotify o un media player", string.Empty, null, "#F4F738", string.Empty, string.Empty);
}

public sealed record WeatherSnapshot(
    string CityName,
    double TemperatureC,
    int WeatherCode,
    string Description,
    bool IsDay,
    bool HasData,
    DateTime LastUpdatedUtc,
    int HumidityPercent = 0,
    double WindSpeedKmh = 0
)
{
    public static WeatherSnapshot Empty(string city) => new(
        city, 0, 0, "Caricamento...", true, false, DateTime.MinValue, 0, 0);
}

public sealed record GeoCityResult(
    string Name,
    string Country,
    string Admin1,
    double Latitude,
    double Longitude
)
{
    public string DisplayLabel => string.IsNullOrWhiteSpace(Admin1)
        ? $"{Name}, {Country}"
        : $"{Name}, {Admin1}, {Country}";
}
