using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering;

public enum BackgroundMediaKind
{
    Unsupported = 0,
    StaticImage = 1,
    AnimatedGif = 2,
    MiniVideo = 3
}

public readonly record struct BackgroundMediaValidationResult(
    bool IsSupported,
    BackgroundMediaKind Kind,
    string Extension);

/// <summary>
/// Validates dropped/selected background media files (static images, GIFs, short mini-videos)
/// and locates FFmpeg for lightweight video frame extraction.
/// </summary>
public static class BackgroundMediaHelper
{
    public static readonly IReadOnlySet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp"
    };

    public static readonly IReadOnlySet<string> GifExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".gif"
    };

    public static readonly IReadOnlySet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".webm", ".mov"
    };

    public static BackgroundMediaValidationResult ValidateFile(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return new BackgroundMediaValidationResult(false, BackgroundMediaKind.Unsupported, string.Empty);

        string ext = Path.GetExtension(filePath.Trim());
        if (string.IsNullOrEmpty(ext))
            return new BackgroundMediaValidationResult(false, BackgroundMediaKind.Unsupported, string.Empty);

        if (ImageExtensions.Contains(ext))
            return new BackgroundMediaValidationResult(true, BackgroundMediaKind.StaticImage, ext.ToLowerInvariant());

        if (GifExtensions.Contains(ext))
            return new BackgroundMediaValidationResult(true, BackgroundMediaKind.AnimatedGif, ext.ToLowerInvariant());

        if (VideoExtensions.Contains(ext))
            return new BackgroundMediaValidationResult(true, BackgroundMediaKind.MiniVideo, ext.ToLowerInvariant());

        return new BackgroundMediaValidationResult(false, BackgroundMediaKind.Unsupported, ext.ToLowerInvariant());
    }

    /// <summary>
    /// Selects the first supported media file from a WM_DROPFILES / OLE FileDrop list.
    /// If none are supported, returns the first non-empty file path so the UI can report
    /// an informative unsupported-format message.
    /// </summary>
    public static string? PickDropCandidate(IEnumerable<string?>? droppedFiles)
    {
        if (droppedFiles is null)
            return null;

        string? firstNonEmpty = null;
        foreach (string? raw in droppedFiles)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            string trimmed = raw.Trim();
            firstNonEmpty ??= trimmed;

            if (ValidateFile(trimmed).IsSupported)
                return trimmed;
        }

        return firstNonEmpty;
    }

    /// <summary>
    /// Resolves whether a dropped background should apply to "Gaming" or "Ambient":
    /// when on the Display tab, respects the user's radio selection unless they haven't switched away;
    /// when dropped from another tab (or on Music mode), maps the active display mode cleanly.
    /// </summary>
    public static string ResolveDropTarget(DisplayMode activeMode, bool isDropTargetGaming, bool isOnDisplayTab)
    {
        if (isOnDisplayTab)
            return isDropTargetGaming ? "Gaming" : "Ambient";

        return activeMode switch
        {
            DisplayMode.GamingResources => "Gaming",
            DisplayMode.AmbientWeather => "Ambient",
            _ => isDropTargetGaming ? "Gaming" : "Ambient"
        };
    }

    public static bool IsVideoFile(string? filePath)
        => ValidateFile(filePath).Kind == BackgroundMediaKind.MiniVideo;

    /// <summary>
    /// Searches PATH and common Windows/Linux installation directories for the ffmpeg executable.
    /// Returns null if FFmpeg is not installed.
    /// </summary>
    public static string? FindFfmpegExecutable()
    {
        string exeName = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";

        // 1. Check alongside the application binary
        try
        {
            string localPath = Path.Combine(AppContext.BaseDirectory, exeName);
            if (File.Exists(localPath))
                return localPath;
        }
        catch { /* ignore */ }

        // 2. Check PATH environment variable
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    string candidate = Path.Combine(dir.Trim().Trim('"'), exeName);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch { /* ignore */ }
            }
        }

        // 3. Check common Windows install locations (winget, Chocolatey, Scoop, manual C:\ffmpeg)
        if (OperatingSystem.IsWindows())
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            string[] commonPaths =
            [
                Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "ffmpeg.exe"),
                Path.Combine(programFiles, "ffmpeg", "bin", "ffmpeg.exe"),
                @"C:\ffmpeg\bin\ffmpeg.exe",
                @"C:\ProgramData\chocolatey\bin\ffmpeg.exe",
                Path.Combine(userProfile, "scoop", "shims", "ffmpeg.exe")
            ];

            foreach (string candidate in commonPaths)
            {
                try
                {
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch { /* ignore */ }
            }
        }

        return null;
    }
}
