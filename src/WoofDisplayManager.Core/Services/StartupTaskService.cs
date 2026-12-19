using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace WoofDisplayManager.Core.Services;

public sealed record StartupTaskStatus(
    bool IsInstalled,
    bool PathMatchesCurrent,
    string? RegisteredExecutablePath,
    string StatusText);

/// <summary>
/// Configures reliable Windows elevated logon startup (RunLevel=HighestAvailable) via Windows Task Scheduler
/// using the current user's exact Windows SID, a 4-second logon delay for USB/OpenRGB readiness,
/// WorkingDirectory set to the executable folder, and automatic path re-sync after app updates.
/// </summary>
public static class StartupTaskService
{
    public const string TaskName = "WoofDisplayHub_AutoStart";
    public const string LegacyTaskName = "WoofDisplayManager_AutoStart";
    public const string LegacyShortTaskName = "WoofDisplayManager";
    public const string DefaultLogonDelayIso = "PT4S";

    public static string ResolveCurrentUserId()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                string? sid = identity.User?.Value;
                if (!string.IsNullOrWhiteSpace(sid))
                    return sid;
            }
            catch
            {
                // Fall through to Domain\User
            }
        }

        return $@"{Environment.UserDomainName}\{Environment.UserName}";
    }

    public static string BuildTaskXml(
        string executablePath,
        bool startMinimized = true,
        string? userId = null,
        int logonDelaySeconds = 4)
    {
        string normalizedExe = executablePath.Trim().Trim('"');
        string escapedExe = SecurityElement.Escape(normalizedExe) ?? normalizedExe;
        string args = startMinimized ? "--minimized" : string.Empty;
        string effectiveUser = string.IsNullOrWhiteSpace(userId) ? ResolveCurrentUserId() : userId.Trim();
        string escapedUser = SecurityElement.Escape(effectiveUser) ?? effectiveUser;
        string workingDirRaw = ExtractDirectoryPath(normalizedExe);
        string workingDir = SecurityElement.Escape(workingDirRaw) ?? string.Empty;
        int clampedDelay = Math.Clamp(logonDelaySeconds, 0, 60);
        string delayElement = clampedDelay > 0
            ? $"\n      <Delay>PT{clampedDelay}S</Delay>"
            : string.Empty;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Avvio automatico WoofDisplayHub in background con privilegi elevati per LCD SCSI, ventole PWM e LED ARGB.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escapedUser}</UserId>{delayElement}
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escapedUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <WakeToRun>false</WakeToRun>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escapedExe}</Command>
                  <Arguments>{args}</Arguments>
                  <WorkingDirectory>{workingDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    public static (bool Success, string Message) SetStartupEnabled(
        bool enabled,
        string? executablePath = null,
        bool startMinimized = true)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Task Scheduler è disponibile solo su Windows.");

        try
        {
            // Always clean up obsolete WoofDisplayManager tasks to avoid duplicate or broken startups
            CleanupLegacyTasks();

            if (!enabled)
            {
                var (code, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                bool ok = code == 0
                    || output.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
                    || output.Contains("impossibile trovare", StringComparison.OrdinalIgnoreCase);

                return ok
                    ? (true, "Disattivo")
                    : (false, $"Rimozione task fallita: {output}");
            }

            string exe = (executablePath ?? Environment.ProcessPath ?? string.Empty).Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(exe))
                return (false, "Impossibile determinare il percorso dell'eseguibile.");

            string xml = BuildTaskXml(exe, startMinimized);
            string tempXmlPath = Path.Combine(Path.GetTempPath(), $"wdh_task_{Guid.NewGuid():N}.xml");

            try
            {
                File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);
                var (code, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
                return code == 0
                    ? (true, "Attivo — Task Scheduler verificato")
                    : (false, $"Errore Task Scheduler (avvia come Amministratore): {output}");
            }
            finally
            {
                try { if (File.Exists(tempXmlPath)) File.Delete(tempXmlPath); } catch { /* ignore */ }
            }
        }
        catch (Exception ex)
        {
            return (false, $"Errore configurazione avvio automatico: {ex.Message}");
        }
    }

    /// <summary>
    /// Automatically re-syncs the Task Scheduler entry on startup / post-update whenever
    /// auto-start is enabled in config.json (fixes stale paths after updates and removes legacy tasks).
    /// </summary>
    public static StartupTaskStatus EnsureStartupTaskSynced(bool shouldBeEnabled, string? executablePath = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return new StartupTaskStatus(false, false, null, shouldBeEnabled ? "Solo Windows" : "Disattivo");
        }

        CleanupLegacyTasks();

        if (!shouldBeEnabled)
        {
            return GetStartupStatus(executablePath);
        }

        var current = GetStartupStatus(executablePath);
        if (!current.IsInstalled || !current.PathMatchesCurrent)
        {
            var (ok, msg) = SetStartupEnabled(true, executablePath, startMinimized: true);
            if (!ok)
                return new StartupTaskStatus(current.IsInstalled, false, current.RegisteredExecutablePath, msg);
        }

        return GetStartupStatus(executablePath);
    }

    public static StartupTaskStatus GetStartupStatus(string? expectedExecutablePath = null)
    {
        if (!OperatingSystem.IsWindows())
            return new StartupTaskStatus(false, false, null, "Disattivo");

        try
        {
            var (code, output) = RunSchtasks($"/Query /TN \"{TaskName}\" /XML");
            if (code != 0 || string.IsNullOrWhiteSpace(output))
                return new StartupTaskStatus(false, false, null, "Disattivo");

            string? registeredExe = TryExtractCommandFromTaskXml(output);
            string currentExe = (expectedExecutablePath ?? Environment.ProcessPath ?? string.Empty).Trim().Trim('"');
            bool matches = !string.IsNullOrWhiteSpace(registeredExe)
                && !string.IsNullOrWhiteSpace(currentExe)
                && string.Equals(
                    Path.GetFullPath(registeredExe),
                    Path.GetFullPath(currentExe),
                    StringComparison.OrdinalIgnoreCase);

            string text = matches
                ? "Attivo — Task Scheduler verificato"
                : "Attivo — percorso da aggiornare";

            return new StartupTaskStatus(true, matches, registeredExe, text);
        }
        catch
        {
            return new StartupTaskStatus(false, false, null, "Disattivo");
        }
    }

    public static string? TryExtractCommandFromTaskXml(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            return null;

        try
        {
            var doc = XDocument.Parse(xml);
            var cmd = doc.Descendants().FirstOrDefault(e => e.Name.LocalName.Equals("Command", StringComparison.OrdinalIgnoreCase));
            return cmd?.Value.Trim().Trim('"');
        }
        catch
        {
            return null;
        }
    }

    public static bool IsTaskInstalled() => GetStartupStatus().IsInstalled;

    private static string ExtractDirectoryPath(string filePath)
    {
        int lastSep = Math.Max(filePath.LastIndexOf('\\'), filePath.LastIndexOf('/'));
        return lastSep > 0 ? filePath[..lastSep] : (Path.GetDirectoryName(filePath) ?? string.Empty);
    }

    private static void CleanupLegacyTasks()
    {
        try { RunSchtasks($"/Delete /TN \"{LegacyTaskName}\" /F"); } catch { /* ignore */ }
        try { RunSchtasks($"/Delete /TN \"{LegacyShortTaskName}\" /F"); } catch { /* ignore */ }
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }
        };

        proc.Start();
        string stdOut = proc.StandardOutput.ReadToEnd();
        string stdErr = proc.StandardError.ReadToEnd();
        proc.WaitForExit(5000);
        return (proc.ExitCode, string.IsNullOrWhiteSpace(stdErr) ? stdOut.Trim() : stdErr.Trim());
    }
}
