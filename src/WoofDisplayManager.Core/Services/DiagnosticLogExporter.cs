using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public sealed record DiagnosticSnapshotInput(
    string AppVersion,
    AppConfig Config,
    string DisplayConnectionStatus,
    string HardwareProtocolSummary,
    bool IsGamingPerformanceMode,
    HardwareSnapshot Hardware,
    string OpenRgbStatus,
    int OpenRgbDeviceCount,
    IReadOnlyList<WirelessDeviceState> WirelessDevices);

/// <summary>
/// Generates a clean, sanitized plain-text diagnostic report suitable for troubleshooting
/// and GitHub issue reports. Strips user profile paths, usernames, and never emits tokens or secrets.
/// </summary>
public static partial class DiagnosticLogExporter
{
    [GeneratedRegex(@"(?i)([A-Z]:\\Users\\)[^\\/\r\n]+", RegexOptions.Compiled)]
    private static partial Regex WindowsUsersPathRegex();

    [GeneratedRegex(@"(?i)(/home/)[^/\r\n]+", RegexOptions.Compiled)]
    private static partial Regex UnixHomePathRegex();

    public static string SanitizePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "(none)";

        string value = raw.Trim();

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
            value = value.Replace(appData, "<APPDATA>", StringComparison.OrdinalIgnoreCase);

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
            value = value.Replace(localAppData, "<LOCALAPPDATA>", StringComparison.OrdinalIgnoreCase);

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
            value = value.Replace(userProfile, "<USERPROFILE>", StringComparison.OrdinalIgnoreCase);

        value = WindowsUsersPathRegex().Replace(value, "$1<USER>");
        value = UnixHomePathRegex().Replace(value, "$1<USER>");
        return value;
    }

    public static string BuildSanitizedReport(DiagnosticSnapshotInput input, DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = utcNow ?? DateTime.UtcNow;
        var cfg = input.Config;

        var sb = new StringBuilder(2048);
        sb.AppendLine("=== WOOF Display Hub — Sanitized Diagnostic Report ===");
        sb.AppendLine($"Generated (UTC): {now:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"App Version:     {input.AppVersion}");
        sb.AppendLine($"OS:              {RuntimeInformation.OSDescription}");
        sb.AppendLine($"Architecture:    {RuntimeInformation.OSArchitecture} / Process: {RuntimeInformation.ProcessArchitecture}");
        sb.AppendLine($"Runtime:         {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine();

        sb.AppendLine("[General & Lifecycle]");
        sb.AppendLine($"Language:             {cfg.General.Language}");
        sb.AppendLine($"CloseBehavior:        {cfg.General.CloseBehavior}");
        sb.AppendLine($"StartWithWindows:     {cfg.General.StartWithWindows}");
        sb.AppendLine($"StartMinimizedToTray: {cfg.General.StartMinimizedToTray}");
        sb.AppendLine($"SensorPollIntervalMs: {cfg.General.SensorPollIntervalMs}");
        sb.AppendLine($"PerformanceMode:      {(input.IsGamingPerformanceMode ? "Gaming (low-overhead)" : "Desktop (normal)")}");
        sb.AppendLine($"AutoCheckUpdates:     {cfg.General.AutoCheckUpdates}");
        sb.AppendLine();

        sb.AppendLine("[LCD Display]");
        sb.AppendLine($"Status:          {input.DisplayConnectionStatus}");
        sb.AppendLine($"Protocol:        {input.HardwareProtocolSummary}");
        sb.AppendLine($"ThemeStyle:      {cfg.Display.ThemeStyle}");
        sb.AppendLine($"Rotation:        {cfg.Display.Rotation}");
        sb.AppendLine($"SwapWireAxes:    {cfg.Display.SwapWireAxes}");
        sb.AppendLine($"InvertRgb565:    {cfg.Display.InvertRgb565ByteOrder}");
        sb.AppendLine($"MockMode:        {cfg.Display.UseMockDisplay}");
        sb.AppendLine($"AutoSwitch:      {cfg.AutoSwitch.Enabled} (IdleGrace={cfg.AutoSwitch.GameIdleGraceSeconds}s)");
        sb.AppendLine($"ManualMode:      {cfg.Display.ManualMode}");
        sb.AppendLine($"CustomGamingBg:  {(!string.IsNullOrWhiteSpace(cfg.Display.GamingBackgroundPath) ? "Configured (" + Path.GetExtension(cfg.Display.GamingBackgroundPath) + ")" : "None")}");
        sb.AppendLine($"CustomAmbientBg: {(!string.IsNullOrWhiteSpace(cfg.Display.AmbientBackgroundPath) ? "Configured (" + Path.GetExtension(cfg.Display.AmbientBackgroundPath) + ")" : "None")}");
        sb.AppendLine();

        sb.AppendLine("[Hardware Sensors & Fans]");
        sb.AppendLine($"TelemetryActive: {input.Hardware.HasHardwareData}");
        sb.AppendLine($"CPU:             {input.Hardware.CpuName} ({input.Hardware.CpuTempC:0.0} C, {input.Hardware.CpuLoadPercent:0}%)");
        sb.AppendLine($"GPU:             {input.Hardware.GpuName} ({input.Hardware.GpuTempC:0.0} C, {input.Hardware.GpuLoadPercent:0}%)");
        sb.AppendLine($"RAM:             {input.Hardware.RamUsedGb:0.1} / {input.Hardware.RamTotalGb:0.1} GB ({input.Hardware.RamLoadPercent:0}%)");
        sb.AppendLine($"FanControl:      Enabled={cfg.Fans.Enabled}, GlobalPreset={cfg.Fans.ActiveGlobalPreset}, FailSafe={cfg.Fans.EmergencyTemperatureC:0} C");
        sb.AppendLine();

        sb.AppendLine("[ARGB / OpenRGB]");
        sb.AppendLine($"Enabled:         {cfg.Argb.Enabled}");
        sb.AppendLine($"Endpoint:        {cfg.Argb.Host}:{cfg.Argb.Port}");
        sb.AppendLine($"Status:          {input.OpenRgbStatus}");
        sb.AppendLine($"DevicesDetected: {input.OpenRgbDeviceCount}");
        sb.AppendLine($"GlobalSync:      {cfg.Argb.GlobalSync}, GlobalEffect={cfg.Argb.GlobalEffect}");
        sb.AppendLine();

        sb.AppendLine("[Wireless Devices]");
        sb.AppendLine($"MonitoringEnabled: {cfg.Battery.Enabled}, LowThreshold={cfg.Battery.LowBatteryThresholdPercent}%, PollSec={cfg.Battery.PollIntervalSeconds}");
        if (input.WirelessDevices.Count == 0)
        {
            sb.AppendLine("Detected:        0");
        }
        else
        {
            sb.AppendLine($"Detected:        {input.WirelessDevices.Count}");
            foreach (var dev in input.WirelessDevices)
            {
                string bat = dev.HasBatteryLevel && dev.BatteryPercent.HasValue ? $"{dev.BatteryPercent.Value}%" : "N/A";
                sb.AppendLine(
                    $"  - Kind={dev.Kind} | Conn={dev.ConnectionType} | Connected={dev.IsConnected} | " +
                    $"Support={dev.SupportLevel} | Battery={bat} | Charging={dev.ChargingState} | " +
                    $"Source={dev.Source} | HasAlias={dev.HasCustomAlias}");
            }
        }

        sb.AppendLine();
        sb.AppendLine("=== End of Diagnostic Report ===");
        return sb.ToString();
    }

    public static string ExportToFile(string targetDirectory, DiagnosticSnapshotInput input, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        string diagDir = Path.Combine(targetDirectory, "diagnostics");
        Directory.CreateDirectory(diagDir);

        string fileName = $"woof-diagnostics-{now:yyyyMMdd-HHmmss}.txt";
        string fullPath = Path.Combine(diagDir, fileName);
        string content = BuildSanitizedReport(input, now);
        File.WriteAllText(fullPath, content, Encoding.UTF8);
        return fullPath;
    }
}
