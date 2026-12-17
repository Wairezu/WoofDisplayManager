using System.Runtime.InteropServices;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Ultra-low-overhead native Win32 GlobalMemoryStatusEx (kernel32.dll) RAM reader.
/// Returns exact Windows Task Manager physical memory metrics (used GB, total GB, load %)
/// without depending on LibreHardwareMonitorLib memory sensor naming or DDR5 SMBus polling.
/// </summary>
public static class SystemMemoryReader
{
    private const double BytesPerGib = 1024.0 * 1024.0 * 1024.0;

    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    public static bool TryReadPhysicalMemory(out float usedGb, out float totalGb, out float loadPercent)
    {
        usedGb = 0f;
        totalGb = 0f;
        loadPercent = 0f;

        if (!OperatingSystem.IsWindows())
            return false;

        try
        {
            var status = new MemoryStatusEx
            {
                dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>()
            };

            if (!GlobalMemoryStatusEx(ref status) || status.ullTotalPhys == 0)
                return false;

            (usedGb, totalGb, loadPercent) = ComputeMetrics(status.ullTotalPhys, status.ullAvailPhys, status.dwMemoryLoad);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static (float UsedGb, float TotalGb, float LoadPercent) ComputeMetrics(
        ulong totalPhysBytes,
        ulong availPhysBytes,
        uint memoryLoadPercent)
    {
        if (totalPhysBytes == 0)
            return (0f, 0f, 0f);

        ulong clampedAvail = Math.Min(availPhysBytes, totalPhysBytes);
        ulong usedBytes = totalPhysBytes - clampedAvail;

        float totalGb = (float)(totalPhysBytes / BytesPerGib);
        float usedGb = (float)(usedBytes / BytesPerGib);

        float load = memoryLoadPercent > 0
            ? Math.Clamp(memoryLoadPercent, 0f, 100f)
            : Math.Clamp((float)(usedBytes * 100.0 / totalPhysBytes), 0f, 100f);

        return (usedGb, totalGb, load);
    }
}
