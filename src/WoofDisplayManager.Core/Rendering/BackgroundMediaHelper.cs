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
