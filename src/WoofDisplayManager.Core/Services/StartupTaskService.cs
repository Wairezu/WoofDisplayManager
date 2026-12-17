using System.Diagnostics;
using System.Security;
using System.Text;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Configures Windows elevated startup (RunLevel=HighestAvailable) via Windows Task Scheduler (schtasks.exe)
/// so WoofDisplayManager launches minimized to tray at logon without triggering a UAC prompt.
/// </summary>
public static class StartupTaskService
{
    public const string TaskName = "WoofDisplayHub_AutoStart";
    public const string LegacyTaskName = "WoofDisplayManager_AutoStart";

    public static string BuildTaskXml(string executablePath, bool startMinimized, string? userId = null)
    {
        string escapedExe = SecurityElement.Escape(executablePath) ?? executablePath;
        string args = startMinimized ? "--minimized" : string.Empty;
        string escapedUser = SecurityElement.Escape(userId ?? $@"{Environment.UserDomainName}\{Environment.UserName}") ?? "";
        string workingDir = SecurityElement.Escape(Path.GetDirectoryName(executablePath) ?? string.Empty) ?? string.Empty;

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Avvio automatico WoofDisplayHub con privilegi elevati per LCD SCSI e controllo ventole.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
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
                  <Command>"{escapedExe}"</Command>
                  <Arguments>{args}</Arguments>
                  <WorkingDirectory>{workingDir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    public static (bool Success, string Message) SetStartupEnabled(bool enabled, string? executablePath = null, bool startMinimized = true)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Task Scheduler è disponibile solo su Windows.");

        try
        {
            // Always clean up legacy WoofDisplayManager task to avoid duplicate startups after upgrade
            RunSchtasks($"/Delete /TN \"{LegacyTaskName}\" /F");

            if (!enabled)
            {
                var (code, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                // Exit code 1 when task does not exist is also fine
                return code == 0 || output.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
                    ? (true, "Avvio automatico disattivato.")
                    : (false, $"Rimozione task fallita: {output}");
            }

            string exe = executablePath ?? Environment.ProcessPath ?? string.Empty;
            if (string.IsNullOrWhiteSpace(exe))
                return (false, "Impossibile determinare il percorso dell'eseguibile.");

            string xml = BuildTaskXml(exe, startMinimized);
            string tempXmlPath = Path.Combine(Path.GetTempPath(), $"wdh_task_{Guid.NewGuid():N}.xml");

            try
            {
                File.WriteAllText(tempXmlPath, xml, Encoding.Unicode);
                var (code, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
                return code == 0
                    ? (true, "Avvio automatico WoofDisplayHub (privilegi elevati, ridotto a icona) configurato.")
                    : (false, $"Errore schtasks (eseguire come Amministratore): {output}");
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

    public static bool IsTaskInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var (code, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
            return code == 0;
        }
        catch
        {
            return false;
        }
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
