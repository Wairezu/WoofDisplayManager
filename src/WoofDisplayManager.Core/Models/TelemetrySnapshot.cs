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
    string SourceAppName = "",
    TimeSpan StartTime = default,
    TimeSpan EndTime = default,
    TimeSpan Position = default,
    DateTimeOffset TimelineUpdatedUtc = default
)
{
    public static MediaSnapshot Empty { get; } = new(
        false, false, "Nessuna riproduzione", "Avvia Spotify o un media player", string.Empty, null, "#F4F738", string.Empty, string.Empty);

    public bool HasValidTimeline => EndTime > StartTime && EndTime > TimeSpan.Zero;

    public TimeSpan TotalDuration => HasValidTimeline ? EndTime - StartTime : TimeSpan.Zero;

    /// <summary>
    /// Computes the real-time playback position at <paramref name="utcNow"/>.
    /// Advances smoothly while <see cref="IsPlaying"/> is true and stays frozen on <see cref="Position"/> when paused,
    /// always clamped to [<see cref="StartTime"/>, <see cref="EndTime"/>].
    /// </summary>
    public TimeSpan GetCurrentPosition(DateTimeOffset utcNow)
    {
        if (!HasValidTimeline)
            return TimeSpan.Zero;

        TimeSpan pos = Position;
        if (IsPlaying && TimelineUpdatedUtc != default)
        {
            TimeSpan elapsed = utcNow - TimelineUpdatedUtc;
            if (elapsed > TimeSpan.Zero)
                pos += elapsed;
        }

        if (pos < StartTime) return StartTime;
        if (pos > EndTime) return EndTime;
        return pos;
    }

    public double GetProgressFraction(DateTimeOffset utcNow)
    {
        if (!HasValidTimeline)
            return 0.0;

        double totalSec = (EndTime - StartTime).TotalSeconds;
        if (totalSec <= 0.001)
            return 0.0;

        double currentSec = (GetCurrentPosition(utcNow) - StartTime).TotalSeconds;
        return Math.Clamp(currentSec / totalSec, 0.0, 1.0);
    }

    public static string FormatTrackTime(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;

        int totalSeconds = (int)Math.Floor(time.TotalSeconds);
        int hours = totalSeconds / 3600;
        int minutes = (totalSeconds % 3600) / 60;
        int seconds = totalSeconds % 60;

        return hours > 0
            ? $"{hours}:{minutes:00}:{seconds:00}"
            : $"{minutes}:{seconds:00}";
    }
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
