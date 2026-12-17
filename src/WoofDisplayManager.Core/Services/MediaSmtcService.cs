using System.Runtime.InteropServices.WindowsRuntime;
using SkiaSharp;
using Windows.Media.Control;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Rendering;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Event-driven Windows SMTC (System Media Transport Controls) integration.
/// Works natively with Spotify, YouTube Music, Apple Music, Tidal, and browsers without API keys or polling.
/// </summary>
public sealed class MediaSmtcService : IDisposable
{
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private GlobalSystemMediaTransportControlsSessionManager? _sessionManager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private string _lastTrackKey = string.Empty;
    private byte[]? _cachedThumbnail;
    private string _cachedDominantHex = "#00D4FF";
    private bool _disposed;

    public MediaSnapshot Current { get; private set; } = MediaSnapshot.Empty;

    public event EventHandler<MediaSnapshot>? MediaChanged;

    public async Task StartAsync()
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            _sessionManager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _sessionManager.CurrentSessionChanged += OnCurrentSessionChanged;
            AttachToSession(_sessionManager.GetCurrentSession());
            await RefreshMediaAsync().ConfigureAwait(false);
        }
        catch
        {
            // SMTC unavailable in current session
        }
    }

    private void OnCurrentSessionChanged(
        GlobalSystemMediaTransportControlsSessionManager sender,
        CurrentSessionChangedEventArgs args)
    {
        AttachToSession(sender.GetCurrentSession());
        _ = Task.Run(RefreshMediaAsync);
    }

    private void AttachToSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession is not null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
            }
            catch
            {
                // Session may already be closed
            }
        }

        _currentSession = session;

        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
            _currentSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
        }
    }

    private void OnMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        _ = Task.Run(RefreshMediaAsync);
    }

    private void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        _ = Task.Run(RefreshMediaAsync);
    }

    private async Task RefreshMediaAsync()
    {
        if (_disposed)
            return;

        await _updateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _currentSession;
            if (session is null)
            {
                _lastTrackKey = string.Empty;
                _cachedThumbnail = null;
                Current = MediaSnapshot.Empty;
                MediaChanged?.Invoke(this, Current);
                return;
            }

            var playback = session.GetPlaybackInfo();
            bool isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            var props = await session.TryGetMediaPropertiesAsync();
            string title = string.IsNullOrWhiteSpace(props.Title) ? "Brano sconosciuto" : props.Title.Trim();
            string artist = string.IsNullOrWhiteSpace(props.Artist) ? "Artista sconosciuto" : props.Artist.Trim();
            string album = props.AlbumTitle?.Trim() ?? string.Empty;
            string trackKey = $"{artist}|{title}|{album}";

            if (!string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal) || _cachedThumbnail is null)
            {
                _lastTrackKey = trackKey;
                _cachedThumbnail = await ReadThumbnailBytesAsync(props).ConfigureAwait(false);
                if (_cachedThumbnail is { Length: > 0 })
                {
                    var dominant = ColorExtractor.ExtractDominantColor(_cachedThumbnail, new SKColor(0x00, 0xD4, 0xFF));
                    _cachedDominantHex = ColorExtractor.ToHex(dominant);
                }
                else
                {
                    _cachedDominantHex = "#00D4FF";
                }
            }

            string sourceApp = FormatSourceAppName(session.SourceAppUserModelId);

            Current = new MediaSnapshot(
                HasActiveSession: true,
                IsPlaying: isPlaying,
                Title: title,
                Artist: artist,
                AlbumTitle: album,
                ThumbnailBytes: _cachedThumbnail,
                DominantColorHex: _cachedDominantHex,
                TrackKey: trackKey,
                SourceAppName: sourceApp);

            MediaChanged?.Invoke(this, Current);
        }
        catch
        {
            // Ignore transient WinRT COM exceptions when media player closes
        }
        finally
        {
            _updateLock.Release();
        }
    }

    public static string FormatSourceAppName(string? appUserModelId)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId))
            return "Media";

        string s = appUserModelId.Trim();
        if (s.Contains("Spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (s.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase) || s.Contains("iTunes", StringComparison.OrdinalIgnoreCase)) return "Apple Music";
        if (s.Contains("Tidal", StringComparison.OrdinalIgnoreCase)) return "TIDAL";
        if (s.Contains("YouTube", StringComparison.OrdinalIgnoreCase)) return "YouTube Music";
        if (s.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (s.Contains("msedge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (s.Contains("firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (s.Contains("brave", StringComparison.OrdinalIgnoreCase)) return "Brave";
        if (s.Contains("opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
        if (s.Contains("vlc", StringComparison.OrdinalIgnoreCase)) return "VLC";

        int bang = s.LastIndexOf('!');
        if (bang >= 0 && bang + 1 < s.Length)
            s = s[(bang + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            s = s[..^4];
        int underscore = s.IndexOf('_');
        if (underscore > 0)
            s = s[..underscore];

        return string.IsNullOrWhiteSpace(s) ? "Media" : s;
    }

    private static async Task<byte[]?> ReadThumbnailBytesAsync(GlobalSystemMediaTransportControlsSessionMediaProperties props)
    {
        try
        {
            if (props.Thumbnail is null)
                return null;

            using var stream = await props.Thumbnail.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 10 * 1024 * 1024)
                return null;

            using var netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream((int)stream.Size);
            await netStream.CopyToAsync(ms).ConfigureAwait(false);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        AttachToSession(null);
        if (_sessionManager is not null)
        {
            try { _sessionManager.CurrentSessionChanged -= OnCurrentSessionChanged; } catch { /* ignore */ }
            _sessionManager = null;
        }
        _updateLock.Dispose();
    }
}
