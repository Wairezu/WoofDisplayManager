using System.Globalization;
using System.Text.Json;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Free, API-key-free weather provider backed by Open-Meteo Forecast &amp; Geocoding APIs
/// with local disk caching and 15-30 minute refresh interval.
/// </summary>
public sealed class WeatherService : IDisposable
{
    private readonly ConfigService _configService;
    private readonly HttpClient _httpClient;
    private readonly string _cacheFilePath;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private volatile bool _forceRefresh;
    private bool _disposed;

    public WeatherSnapshot Current { get; private set; }

    public event EventHandler<WeatherSnapshot>? WeatherUpdated;

    public WeatherService(ConfigService configService)
    {
        _configService = configService;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WoofDisplayManager/1.0");

        var cacheDir = Path.GetDirectoryName(configService.ConfigFilePath)
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WoofDisplayManager");
        _cacheFilePath = Path.Combine(cacheDir, "weather_cache.json");

        Current = LoadCache() ?? WeatherSnapshot.Empty(configService.Current.Weather.CityName);
    }

    public void Start()
    {
        if (_loopTask is not null)
            return;

        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => RefreshLoopAsync(_cts.Token), _cts.Token);
    }

    public void RequestRefresh() => _forceRefresh = true;

    public async Task<IReadOnlyList<GeoCityResult>> SearchCitiesAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
            return Array.Empty<GeoCityResult>();

        try
        {
            var encoded = Uri.EscapeDataString(query.Trim());
            var url = $"https://geocoding-api.open-meteo.com/v1/search?name={encoded}&count=6&language=it&format=json";
            using var resp = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return Array.Empty<GeoCityResult>();

            using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                return Array.Empty<GeoCityResult>();

            var list = new List<GeoCityResult>();
            foreach (var item in results.EnumerateArray())
            {
                string name = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string country = item.TryGetProperty("country", out var c) ? c.GetString() ?? "" : "";
                string admin1 = item.TryGetProperty("admin1", out var a) ? a.GetString() ?? "" : "";
                double lat = item.TryGetProperty("latitude", out var la) ? la.GetDouble() : 0;
                double lon = item.TryGetProperty("longitude", out var lo) ? lo.GetDouble() : 0;

                if (!string.IsNullOrWhiteSpace(name))
                    list.Add(new GeoCityResult(name, country, admin1, lat, lon));
            }

            return list;
        }
        catch
        {
            return Array.Empty<GeoCityResult>();
        }
    }

    private async Task RefreshLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var cfg = _configService.Current.Weather;
            var age = DateTime.UtcNow - Current.LastUpdatedUtc;
            bool cityChanged = !string.Equals(Current.CityName, cfg.CityName, StringComparison.OrdinalIgnoreCase);

            if (_forceRefresh || !Current.HasData || cityChanged || age >= TimeSpan.FromMinutes(cfg.RefreshIntervalMinutes))
            {
                _forceRefresh = false;
                await FetchNowAsync(cfg, ct).ConfigureAwait(false);
            }

            // Sleep in 2s slices so manual city updates refresh promptly
            for (int i = 0; i < 30 && !_forceRefresh && !ct.IsCancellationRequested; i++)
            {
                try { await Task.Delay(2000, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task FetchNowAsync(WeatherConfig cfg, CancellationToken ct)
    {
        try
        {
            string lat = cfg.Latitude.ToString("0.####", CultureInfo.InvariantCulture);
            string lon = cfg.Longitude.ToString("0.####", CultureInfo.InvariantCulture);
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}&current=temperature_2m,relative_humidity_2m,wind_speed_10m,weather_code,is_day";

            using var resp = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return;

            using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (!doc.RootElement.TryGetProperty("current", out var current))
                return;

            double tempC = current.TryGetProperty("temperature_2m", out var t) ? t.GetDouble() : 0;
            int humidity = current.TryGetProperty("relative_humidity_2m", out var h) ? h.GetInt32() : 0;
            double windKmh = current.TryGetProperty("wind_speed_10m", out var ws) ? ws.GetDouble() : 0;
            int wmoCode = current.TryGetProperty("weather_code", out var w) ? w.GetInt32() : 0;
            bool isDay = !current.TryGetProperty("is_day", out var d) || d.GetInt32() == 1;

            var snapshot = new WeatherSnapshot(
                CityName: cfg.CityName,
                TemperatureC: tempC,
                WeatherCode: wmoCode,
                Description: DescribeWmoCode(wmoCode),
                IsDay: isDay,
                HasData: true,
                LastUpdatedUtc: DateTime.UtcNow,
                HumidityPercent: Math.Clamp(humidity, 0, 100),
                WindSpeedKmh: Math.Max(0, windKmh));

            Current = snapshot;
            SaveCache(snapshot);
            WeatherUpdated?.Invoke(this, snapshot);
        }
        catch
        {
            // Keep existing cached snapshot on transient network error
        }
    }

    public static string DescribeWmoCode(int code) => code switch
    {
        0 => "Sereno",
        1 => "Preval. sereno",
        2 => "Parz. nuvoloso",
        3 => "Nuvoloso",
        45 or 48 => "Nebbia",
        51 or 53 or 55 => "Pioviggine",
        56 or 57 => "Pioggia gelata",
        61 or 63 or 65 => "Pioggia",
        66 or 67 => "Pioggia gelata",
        71 or 73 or 75 or 77 => "Neve",
        80 or 81 or 82 => "Rovesci",
        85 or 86 => "Rovesci di neve",
        95 => "Temporale",
        96 or 99 => "Temporale forte",
        _ => "Variabile"
    };

    private WeatherSnapshot? LoadCache()
    {
        try
        {
            if (!File.Exists(_cacheFilePath))
                return null;
            return JsonSerializer.Deserialize<WeatherSnapshot>(File.ReadAllText(_cacheFilePath));
        }
        catch
        {
            return null;
        }
    }

    private void SaveCache(WeatherSnapshot snapshot)
    {
        try
        {
            var dir = Path.GetDirectoryName(_cacheFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(_cacheFilePath, JsonSerializer.Serialize(snapshot));
        }
        catch
        {
            // Ignore cache write errors
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
        _httpClient.Dispose();
    }
}
