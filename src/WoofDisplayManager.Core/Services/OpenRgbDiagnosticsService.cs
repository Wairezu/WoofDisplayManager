using System.Diagnostics;
using Microsoft.Win32;

namespace WoofDisplayManager.Core.Services;

public sealed record OpenRgbDiagnosticsReport(
    bool IsWindowsDynamicLightingEnabled,
    IReadOnlyList<string> ConflictingProcesses
)
{
    public bool HasAnyWarning => IsWindowsDynamicLightingEnabled || ConflictingProcesses.Count > 0;
}

/// <summary>
/// Checks Windows 11 Dynamic Lighting registry state and detects competing RGB controllers
/// (LightingService, ArmouryCrate, iCUE, SignalRGB, LGHUB, RazerSynapse) that can lock SMBus/USB devices.
/// </summary>
public static class OpenRgbDiagnosticsService
{
    private static readonly (string FriendlyName, string[] ProcessPatterns)[] ConflictRules =
    [
        ("LightingService", ["LightingService", "AacAmbientHal"]),
        ("ArmouryCrate", ["ArmouryCrate", "ArmourySwAgent", "ArmourySocketServer", "AsusCertService"]),
        ("iCUE", ["iCUE", "Corsair.Service"]),
        ("SignalRGB", ["SignalRGB"]),
        ("LGHUB", ["lghub", "lghub_agent", "lghub_system_tray"]),
        ("RazerSynapse", ["Razer Synapse", "RazerSynapse", "RazerCentral", "RzSDKService", "GameManagerService"])
    ];

    public static OpenRgbDiagnosticsReport Collect()
    {
        bool dynamicLighting = IsWindowsDynamicLightingEnabled();
        var procNames = new List<string>();

        if (OperatingSystem.IsWindows())
        {
            try
            {
                foreach (var proc in Process.GetProcesses())
                {
                    try
                    {
                        procNames.Add(proc.ProcessName);
                    }
                    catch
                    {
                        // Ignore inaccessible system processes
                    }
                    finally
                    {
                        proc.Dispose();
                    }
                }
            }
            catch
            {
                // Keep diagnostics resilient
            }
        }

        return EvaluateDiagnostics(dynamicLighting, procNames);
    }

    public static OpenRgbDiagnosticsReport EvaluateDiagnostics(
        bool dynamicLightingEnabled,
        IEnumerable<string> runningProcessNames)
    {
        var found = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawName in runningProcessNames)
        {
            if (string.IsNullOrWhiteSpace(rawName))
                continue;

            string name = Path.GetFileNameWithoutExtension(rawName.Trim());
            foreach (var (friendly, patterns) in ConflictRules)
            {
                if (seen.Contains(friendly))
                    continue;

                foreach (string pattern in patterns)
                {
                    if (name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                    {
                        seen.Add(friendly);
                        found.Add(friendly);
                        break;
                    }
                }
            }
        }

        return new OpenRgbDiagnosticsReport(dynamicLightingEnabled, found);
    }

    public static bool IsWindowsDynamicLightingEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Lighting");
            if (key?.GetValue("AmbientLightingEnabled") is int val)
                return val == 1;
        }
        catch
        {
            // Registry key may not exist on Windows 10 or older builds
        }

        return false;
    }

    public static string? DetectDefaultOpenRgbExecutable()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenRGB", "OpenRGB.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "OpenRGB", "OpenRGB.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "OpenRGB", "OpenRGB.exe"),
            @"C:\OpenRGB\OpenRGB.exe"
        ];

        return candidates.FirstOrDefault(File.Exists);
    }
}
