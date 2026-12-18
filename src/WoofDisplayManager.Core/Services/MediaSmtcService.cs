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
    private CancellationTokenSource? _thumbRetryCts;
    private string _lastTrackKey = string.Empty;
    private byte[]? _cachedThumbnail;
    private string _cachedDominantHex = "#F4F738";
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
            _sessionManager.CurrentSessionChanged += OnSessionsUpdated;
            _sessionManager.SessionsChanged += OnSessionsUpdated;
            AttachToSession(SelectBestSession(_sessionManager));
            await RefreshMediaAsync().ConfigureAwait(false);
        }
        catch
        {
            // SMTC unavailable in current session
        }
    }

    private void OnSessionsUpdated(GlobalSystemMediaTransportControlsSessionManager sender, object args)
    {
        AttachToSession(SelectBestSession(sender));
        _ = Task.Run(() => RefreshMediaAsync());
    }

    private static GlobalSystemMediaTransportControlsSession? SelectBestSession(
        GlobalSystemMediaTransportControlsSessionManager manager)
    {
        try
        {
            var sessions = manager.GetSessions();
            if (sessions is { Count: > 0 })
            {
                // Prefer any actively playing session (especially Spotify) over an idle browser tab
                GlobalSystemMediaTransportControlsSession? playingNonSpotify = null;
                foreach (var s in sessions)
                {
                    try
                    {
                        var status = s.GetPlaybackInfo().PlaybackStatus;
                        if (status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        {
                            if (s.SourceAppUserModelId?.Contains("Spotify", StringComparison.OrdinalIgnoreCase) == true)
                                return s;
                            playingNonSpotify ??= s;
                        }
                    }
                    catch
                    {
                        // Ignore closed transient session
                    }
                }

                if (playingNonSpotify is not null)
                    return playingNonSpotify;
            }
        }
        catch
        {
            // Fall back to default current session
        }

        return manager.GetCurrentSession();
    }

    private void AttachToSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(_currentSession, session))
            return;

        if (_currentSession is not null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _currentSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _currentSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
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
            _currentSession.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
        }
    }

    private void OnMediaPropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        MediaPropertiesChangedEventArgs args)
    {
        _ = Task.Run(() => RefreshMediaAsync());
    }

    private void OnPlaybackInfoChanged(
        GlobalSystemMediaTransportControlsSession sender,
        PlaybackInfoChangedEventArgs args)
    {
        if (_sessionManager is not null)
            AttachToSession(SelectBestSession(_sessionManager));
        _ = Task.Run(() => RefreshMediaAsync());
    }

    private void OnTimelinePropertiesChanged(
        GlobalSystemMediaTransportControlsSession sender,
        TimelinePropertiesChangedEventArgs args)
    {
        _ = Task.Run(RefreshTimelineFastAsync);
    }

    private async Task RefreshTimelineFastAsync()
    {
        if (_disposed)
            return;

        await _updateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _currentSession;
            if (session is null || !Current.HasActiveSession)
                return;

            var (start, end, pos, updatedUtc) = ReadTimelineSafe(session);
            bool isPlaying = Current.IsPlaying;
            try
            {
                isPlaying = session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            }
            catch { /* keep previous state */ }

            Current = Current with
            {
                IsPlaying = isPlaying,
                StartTime = start,
                EndTime = end,
                Position = pos,
                TimelineUpdatedUtc = updatedUtc
            };

            MediaChanged?.Invoke(this, Current);
        }
        catch
        {
            // Ignore transient WinRT COM exceptions
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private static (TimeSpan Start, TimeSpan End, TimeSpan Position, DateTimeOffset UpdatedUtc) ReadTimelineSafe(
        GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            var tl = session.GetTimelineProperties();
            if (tl is null)
                return (TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow);

            TimeSpan start = tl.StartTime < TimeSpan.Zero ? TimeSpan.Zero : tl.StartTime;
            TimeSpan end = tl.EndTime < start ? TimeSpan.Zero : tl.EndTime;
            TimeSpan pos = tl.Position;
            if (pos < start) pos = start;
            if (end > TimeSpan.Zero && pos > end) pos = end;

            DateTimeOffset updatedUtc = tl.LastUpdatedTime.Year >= 2000
                ? tl.LastUpdatedTime.ToUniversalTime()
                : DateTimeOffset.UtcNow;

            return (start, end, pos, updatedUtc);
        }
        catch
        {
            return (TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.UtcNow);
        }
    }

    private async Task RefreshMediaAsync(bool isThumbnailRetry = false)
    {
        if (_disposed)
            return;

        string? retryTrackKey = null;

        await _updateLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var session = _currentSession;
            if (session is null)
            {
                CancelThumbnailRetry();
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

            bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);
            if (trackChanged)
            {
                CancelThumbnailRetry();
                _lastTrackKey = trackKey;
                _cachedThumbnail = null;
            }

            if (trackChanged || _cachedThumbnail is null)
            {
                var thumb = await ReadThumbnailBytesAsync(props).ConfigureAwait(false);
                if (thumb is { Length: > 0 })
                {
                    _cachedThumbnail = thumb;
                    CancelThumbnailRetry();
                    var dominant = ColorExtractor.ExtractDominantColor(thumb, new SKColor(0xF4, 0xF7, 0x38));
                    _cachedDominantHex = ColorExtractor.ToHex(dominant);
                }
                else
                {
                    _cachedDominantHex = "#F4F738";
                    if (!isThumbnailRetry)
                        retryTrackKey = trackKey;
                }
            }

            string sourceApp = FormatSourceAppName(session.SourceAppUserModelId);
            var (startTime, endTime, position, timelineUpdatedUtc) = ReadTimelineSafe(session);

            Current = new MediaSnapshot(
                HasActiveSession: true,
                IsPlaying: isPlaying,
                Title: title,
                Artist: artist,
                AlbumTitle: album,
                ThumbnailBytes: _cachedThumbnail,
                DominantColorHex: _cachedDominantHex,
                TrackKey: trackKey,
                SourceAppName: sourceApp,
                StartTime: startTime,
                EndTime: endTime,
                Position: position,
                TimelineUpdatedUtc: timelineUpdatedUtc);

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

        // Spotify frequently publishes title/artist first and populates props.Thumbnail 300-1500ms later
        // without firing another MediaPropertiesChanged event. Retry up to 3 bounded times for that track.
        if (retryTrackKey is not null)
        {
            ScheduleThumbnailRetry(retryTrackKey);
        }
    }

    private void ScheduleThumbnailRetry(string expectedTrackKey)
    {
        CancelThumbnailRetry();
        var cts = new CancellationTokenSource();
        _thumbRetryCts = cts;
        var ct = cts.Token;

        _ = Task.Run(async () =>
        {
            int[] delaysMs = [500, 1200, 2500];
            foreach (int delay in delaysMs)
            {
                try
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                if (_disposed || ct.IsCancellationRequested)
                    return;

                if (!string.Equals(_lastTrackKey, expectedTrackKey, StringComparison.Ordinal) || _cachedThumbnail is { Length: > 0 })
                    return;

                await RefreshMediaAsync(isThumbnailRetry: true).ConfigureAwait(false);
            }
        }, ct);
    }

    private void CancelThumbnailRetry()
    {
        try { _thumbRetryCts?.Cancel(); } catch { /* ignore */ }
        try { _thumbRetryCts?.Dispose(); } catch { /* ignore */ }
        _thumbRetryCts = null;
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
            if (stream.Size > 10 * 1024 * 1024)
                return null;

            // Reset stream cursor — some WinRT/Spotify providers hand back streams not at position 0
            try { stream.Seek(0); } catch { /* non-seekable stream */ }

            using var netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream(stream.Size > 0 ? (int)stream.Size : 32768);
            byte[] buffer = new byte[16384];
            int totalRead = 0;
            while (totalRead < 10 * 1024 * 1024)
            {
                int n = await netStream.ReadAsync(buffer).ConfigureAwait(false);
                if (n <= 0)
                    break;
                ms.Write(buffer, 0, n);
                totalRead += n;
            }

            return ms.Length > 0 ? ms.ToArray() : null;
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

        CancelThumbnailRetry();
        AttachToSession(null);
        if (_sessionManager is not null)
        {
            try
            {
                _sessionManager.CurrentSessionChanged -= OnSessionsUpdated;
                _sessionManager.SessionsChanged -= OnSessionsUpdated;
            }
            catch { /* ignore */ }
            _sessionManager = null;
        }
        _updateLock.Dispose();
    }
}
