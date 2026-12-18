using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace WoofDisplayManager.Core.Services;

public sealed record UpdateCheckResult(
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string? DownloadUrl,
    string? ReleasePageUrl,
    string ReleaseNotes,
    string StatusMessage
);

/// <summary>
/// Lightweight GitHub Releases auto-updater.
/// Checks latest release on demand (no background polling), downloads the win-x64 zip with progress,
/// and applies the update via a clean detached Windows script after WoofDisplayManager exits safely.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string DefaultOwner = "Wairezu";
    public const string DefaultRepo = "WoofDisplayManager";
    public const string ExpectedAssetSuffix = "win-x64.zip";

    private readonly HttpClient _httpClient;
    private readonly string _owner;
    private readonly string _repo;
    private bool _disposed;

    public UpdateService(string owner = DefaultOwner, string repo = DefaultRepo)
    {
        _owner = owner;
        _repo = repo;
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("WoofDisplayManager-Updater/1.0");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken ct = default)
    {
        string normalizedCurrent = NormalizeVersion(currentVersion);
        string apiUrl = $"https://api.github.com/repos/{_owner}/{_repo}/releases/latest";

        try
        {
            using var resp = await _httpClient.GetAsync(apiUrl, ct).ConfigureAwait(false);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    false,
                    normalizedCurrent,
                    normalizedCurrent,
                    null,
                    $"https://github.com/{_owner}/{_repo}/releases",
                    string.Empty,
                    $"Nessuna release pubblicata su GitHub (versione locale v{normalizedCurrent}).");
            }

            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    false,
                    normalizedCurrent,
                    normalizedCurrent,
                    null,
                    null,
                    string.Empty,
                    $"Controllo aggiornamenti fallito (HTTP {(int)resp.StatusCode}).");
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseReleaseJson(json, normalizedCurrent);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(
                false,
                normalizedCurrent,
                normalizedCurrent,
                null,
                null,
                string.Empty,
                $"Impossibile contattare GitHub: {ex.Message}");
        }
    }

    public static UpdateCheckResult ParseReleaseJson(string releaseJson, string currentVersion)
    {
        string normalizedCurrent = NormalizeVersion(currentVersion);
        using var doc = JsonDocument.Parse(releaseJson);
        var root = doc.RootElement;

        string tagName = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        string latestVersion = NormalizeVersion(tagName);
        string? htmlUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
        string body = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";

        string? downloadUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                string name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;

                if (!string.IsNullOrWhiteSpace(url)
                    && name.EndsWith(ExpectedAssetSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = url;
                    break;
                }

                // Fallback: accept any .zip asset if exact suffix wasn't found yet
                if (downloadUrl is null
                    && !string.IsNullOrWhiteSpace(url)
                    && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    downloadUrl = url;
                }
            }
        }

        bool isNewer = IsNewerVersion(normalizedCurrent, latestVersion);
        string status = isNewer
            ? (downloadUrl is not null
                ? $"Nuova versione v{latestVersion} disponibile! (attuale: v{normalizedCurrent})"
                : $"Nuova versione v{latestVersion} trovata, ma il pacchetto .zip è ancora in compilazione su GitHub.")
            : $"WoofDisplayHub è aggiornato (v{normalizedCurrent}).";

        return new UpdateCheckResult(
            IsUpdateAvailable: isNewer && downloadUrl is not null,
            CurrentVersion: normalizedCurrent,
            LatestVersion: latestVersion,
            DownloadUrl: downloadUrl,
            ReleasePageUrl: htmlUrl,
            ReleaseNotes: body.Trim(),
            StatusMessage: status);
    }

    /// <summary>
    /// Determines whether the post-update Patch Notes modal should be shown for the current app version.
    /// </summary>
    public static bool ShouldShowPatchNotesModal(string currentVersion, string? lastSeenVersion)
    {
        string normCurrent = NormalizeVersion(currentVersion);
        if (normCurrent == "0.0.0")
            return false;

        if (string.IsNullOrWhiteSpace(lastSeenVersion))
            return true;

        return IsNewerVersion(lastSeenVersion, normCurrent);
    }

    /// <summary>
    /// Fetches the GitHub Release body for a specific tag (e.g. "0.6.0" -> tags/v0.6.0)
    /// to populate the post-update Patch Notes modal when no cached notes were stored prior to restart.
    /// </summary>
    public async Task<string?> FetchReleaseNotesForVersionAsync(string version, CancellationToken ct = default)
    {
        string normalized = NormalizeVersion(version);
        if (normalized == "0.0.0")
            return null;

        try
        {
            string url = $"https://api.github.com/repos/{_owner}/{_repo}/releases/tags/v{normalized}";
            using var resp = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                return null;

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("body", out var bodyEl))
            {
                string body = bodyEl.GetString()?.Trim() ?? string.Empty;
                return string.IsNullOrWhiteSpace(body) ? null : body;
            }
        }
        catch
        {
            // Offline or rate-limited — caller will fall back gracefully
        }

        return null;
    }

    public async Task<(bool Success, string Message)> DownloadAndLaunchUpdateAsync(
        string downloadUrl,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "L'auto-updater è supportato solo su Windows.");

        if (string.IsNullOrWhiteSpace(downloadUrl))
            return (false, "URL del pacchetto di aggiornamento non valido.");

        string stagingRoot = Path.Combine(Path.GetTempPath(), $"WoofDisplayManager_Update_{Guid.NewGuid():N}");
        string zipPath = Path.Combine(stagingRoot, "update.zip");
        string extractDir = Path.Combine(stagingRoot, "payload");

        try
        {
            Directory.CreateDirectory(stagingRoot);

            using var resp = await _httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long? totalBytes = resp.Content.Headers.ContentLength;
            await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var fileStream = File.Create(zipPath))
            {
                byte[] buffer = new byte[65536];
                long totalRead = 0;
                int bytesRead;

                while ((bytesRead = await remoteStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await fileStream.WriteAsync(buffer.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
                    totalRead += bytesRead;

                    if (totalBytes.HasValue && totalBytes.Value > 0)
                    {
                        progress?.Report(Math.Clamp(totalRead * 100.0 / totalBytes.Value, 0, 100));
                    }
                }
            }

            progress?.Report(100);
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            // Handle zips that wrap files in a single top-level folder
            string payloadSource = ResolvePayloadRoot(extractDir);
            string installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string exePath = Environment.ProcessPath ?? Path.Combine(installDir, "WoofDisplayManager.exe");
            int currentPid = Environment.ProcessId;

            string scriptPath = Path.Combine(stagingRoot, "apply_update.cmd");
            string scriptContent = BuildWindowsUpdaterScript(currentPid, payloadSource, installDir, exePath, stagingRoot);
            File.WriteAllText(scriptPath, scriptContent, Encoding.ASCII);

            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"\"{scriptPath}\"\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            return (true, "Aggiornamento scaricato! Riavvio in corso...");
        }
        catch (Exception ex)
        {
            try { if (Directory.Exists(stagingRoot)) Directory.Delete(stagingRoot, recursive: true); } catch { /* ignore */ }
            return (false, $"Errore durante l'aggiornamento: {ex.Message}");
        }
    }

    public static string BuildWindowsUpdaterScript(
        int processId,
        string sourceDir,
        string targetDir,
        string exeToLaunch,
        string stagingRoot)
    {
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("setlocal");
        sb.AppendLine($"set PID={processId}");
        sb.AppendLine(":waitloop");
        sb.AppendLine("tasklist /FI \"PID eq %PID%\" 2>NUL | find /I \"%PID%\" >NUL");
        sb.AppendLine("if \"%ERRORLEVEL%\"==\"0\" (");
        sb.AppendLine("  timeout /t 1 /nobreak >NUL");
        sb.AppendLine("  goto waitloop");
        sb.AppendLine(")");
        sb.AppendLine("timeout /t 1 /nobreak >NUL");
        sb.AppendLine($"robocopy \"{sourceDir}\" \"{targetDir}\" /E /IS /IT /R:5 /W:1 /NFL /NDL /NJH /NJS /NC /NS >NUL");
        sb.AppendLine($"start \"\" \"{exeToLaunch}\"");
        sb.AppendLine("timeout /t 2 /nobreak >NUL");
        sb.AppendLine($"rmdir /S /Q \"{stagingRoot}\" >NUL 2>&1");
        return sb.ToString();
    }

    private static string ResolvePayloadRoot(string extractDir)
    {
        if (File.Exists(Path.Combine(extractDir, "WoofDisplayManager.exe")))
            return extractDir;

        var subDirs = Directory.GetDirectories(extractDir);
        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "WoofDisplayManager.exe")))
            return subDirs[0];

        return extractDir;
    }

    public static string NormalizeVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "0.0.0";

        string cleaned = raw.Trim().TrimStart('v', 'V');
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        int plus = cleaned.IndexOf('+');
        if (plus >= 0) cleaned = cleaned[..plus];

        return Version.TryParse(cleaned, out var v)
            ? $"{Math.Max(0, v.Major)}.{Math.Max(0, v.Minor)}.{Math.Max(0, v.Build)}"
            : "0.0.0";
    }

    public static bool IsNewerVersion(string currentVersion, string candidateVersion)
    {
        if (!Version.TryParse(NormalizeVersion(currentVersion), out var cur))
            return false;
        if (!Version.TryParse(NormalizeVersion(candidateVersion), out var cand))
            return false;

        return cand > cur;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _httpClient.Dispose();
    }
}
