using LibreHardwareMonitor.Hardware;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Low-overhead LibreHardwareMonitorLib wrapper enabling ONLY CPU, GPU, Memory, Motherboard, and Controller modules.
/// Storage, Network, Battery, and PSU modules remain disabled to minimize CPU/RAM impact.
/// Shares its Computer instance with FanControllerService under SyncRoot.
/// </summary>
public sealed class HardwareMonitorService : IDisposable
{
    private readonly UpdateVisitor _visitor = new();
    private readonly object _computerLock = new();
    private readonly Func<int> _pollIntervalMsProvider;
    private Computer? _computer;
    private CancellationTokenSource? _cts;
    private Task? _pollTask;
    private bool _disposed;

    public object SyncRoot => _computerLock;
    public Computer? Computer => _computer;
    public HardwareSnapshot Current { get; private set; } = HardwareSnapshot.Empty;
    public string MotherboardName { get; private set; } = "Unknown Motherboard";
    public string MotherboardId => HardwareCapabilityDetector.NormalizeHardwareId(MotherboardName);

    public event EventHandler<HardwareSnapshot>? SnapshotUpdated;

    public HardwareMonitorService(Func<int>? pollIntervalMsProvider = null)
    {
        _pollIntervalMsProvider = pollIntervalMsProvider ?? (() => 1000);
    }

    public void Start()
    {
        if (_pollTask is not null)
            return;

        InitializeComputer();
        _cts = new CancellationTokenSource();
        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token), _cts.Token);
    }

    private void InitializeComputer()
    {
        if (!OperatingSystem.IsWindows())
            return;

        lock (_computerLock)
        {
            if (_computer is not null)
                return;

            try
            {
                var computer = new Computer
                {
                    IsCpuEnabled = true,
                    IsGpuEnabled = true,
                    IsMemoryEnabled = false, // RAM is read natively via zero-overhead Win32 GlobalMemoryStatusEx
                    IsMotherboardEnabled = true,
                    IsControllerEnabled = true,
                    IsStorageEnabled = false,
                    IsNetworkEnabled = false,
                    IsBatteryEnabled = false,
                    IsPsuEnabled = false
                };

                computer.Open();
                _computer = computer;
            }
            catch
            {
                _computer = null;
            }
        }
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var snapshot = SampleNow();
                Current = snapshot;
                SnapshotUpdated?.Invoke(this, snapshot);
            }
            catch
            {
                // Keep polling resilient
            }

            int delayMs = Math.Clamp(_pollIntervalMsProvider(), 500, 2000);
            try
            {
                await Task.Delay(delayMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public HardwareSnapshot SampleNow()
    {
        if (!OperatingSystem.IsWindows())
            return HardwareSnapshot.Empty;

        // Primary RAM source: Win32 GlobalMemoryStatusEx (zero overhead, exact Task Manager values)
        bool hasWin32Ram = SystemMemoryReader.TryReadPhysicalMemory(
            out float win32RamUsedGb,
            out float win32RamTotalGb,
            out float win32RamLoad);

        lock (_computerLock)
        {
            if (_computer is null)
            {
                if (!hasWin32Ram)
                    return HardwareSnapshot.Empty;

                return new HardwareSnapshot(
                    CpuTempC: 0f,
                    CpuLoadPercent: 0f,
                    GpuTempC: 0f,
                    GpuLoadPercent: 0f,
                    RamUsedGb: win32RamUsedGb,
                    RamTotalGb: win32RamTotalGb,
                    RamLoadPercent: win32RamLoad,
                    CpuName: "CPU",
                    GpuName: "GPU",
                    HasHardwareData: true,
                    TimestampUtc: DateTime.UtcNow);
            }

            _computer.Accept(_visitor);

            float cpuTemp = 0f;
            float cpuLoad = 0f;
            string cpuName = "CPU";

            float gpuTemp = 0f;
            float gpuLoad = 0f;
            string gpuName = "GPU";
            int bestGpuRank = -1;

            float ramUsedGb = 0f;
            float ramAvailableGb = 0f;
            float ramLoad = 0f;

            foreach (IHardware hw in _computer.Hardware)
            {
                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu:
                        cpuName = hw.Name;
                        ExtractCpuMetrics(hw, out cpuTemp, out cpuLoad);
                        break;

                    case HardwareType.GpuNvidia:
                    case HardwareType.GpuAmd:
                    case HardwareType.GpuIntel:
                        int rank = ScoreGpuPriority(hw);
                        if (rank > bestGpuRank)
                        {
                            ExtractGpuMetrics(hw, out float t, out float l);
                            if (t > 0 || l > 0 || bestGpuRank < 0)
                            {
                                bestGpuRank = rank;
                                gpuName = hw.Name;
                                gpuTemp = t;
                                gpuLoad = l;
                            }
                        }
                        break;

                    case HardwareType.Memory:
                        if (!hasWin32Ram)
                            ExtractMemoryMetrics(hw, out ramUsedGb, out ramAvailableGb, out ramLoad);
                        break;

                    case HardwareType.Motherboard:
                        if (!string.IsNullOrWhiteSpace(hw.Name))
                            MotherboardName = hw.Name.Trim();
                        break;
                }
            }

            float ramTotalGb;
            if (hasWin32Ram)
            {
                ramUsedGb = win32RamUsedGb;
                ramTotalGb = win32RamTotalGb;
                ramLoad = win32RamLoad;
            }
            else
            {
                ramTotalGb = ramUsedGb + ramAvailableGb;
                if (ramLoad <= 0f && ramTotalGb > 0f)
                    ramLoad = (ramUsedGb / ramTotalGb) * 100f;
            }

            return new HardwareSnapshot(
                CpuTempC: cpuTemp,
                CpuLoadPercent: Math.Clamp(cpuLoad, 0f, 100f),
                GpuTempC: gpuTemp,
                GpuLoadPercent: Math.Clamp(gpuLoad, 0f, 100f),
                RamUsedGb: ramUsedGb,
                RamTotalGb: ramTotalGb,
                RamLoadPercent: Math.Clamp(ramLoad, 0f, 100f),
                CpuName: cpuName,
                GpuName: gpuName,
                HasHardwareData: true,
                TimestampUtc: DateTime.UtcNow);
        }
    }

    private static int ScoreGpuPriority(IHardware hw)
    {
        // On AM5 platforms (like ASUS TUF X670E-PLUS + Ryzen 7000/9000), prefer discrete GPUs over integrated Radeon iGPU
        if (hw.HardwareType == HardwareType.GpuNvidia)
            return 100;

        string name = hw.Name ?? string.Empty;
        bool looksIntegrated = name.Equals("AMD Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Radeon Graphics", StringComparison.OrdinalIgnoreCase) && !name.Contains("RX", StringComparison.OrdinalIgnoreCase)
            || name.Contains("UHD Graphics", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Iris", StringComparison.OrdinalIgnoreCase);

        if (hw.HardwareType == HardwareType.GpuAmd)
            return looksIntegrated ? 20 : 95;

        return looksIntegrated ? 10 : 80;
    }

    private static void ExtractCpuMetrics(IHardware cpu, out float tempC, out float loadPercent)
    {
        tempC = 0f;
        loadPercent = 0f;
        int bestTempPriority = -1;

        foreach (ISensor sensor in cpu.Sensors)
        {
            if (!sensor.Value.HasValue)
                continue;

            if (sensor.SensorType == SensorType.Temperature)
            {
                int prio = sensor.Name switch
                {
                    var n when n.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) => 100,
                    var n when n.Contains("CPU Package", StringComparison.OrdinalIgnoreCase) => 95,
                    var n when n.Contains("Package", StringComparison.OrdinalIgnoreCase) => 90,
                    var n when n.Contains("Core Average", StringComparison.OrdinalIgnoreCase) => 80,
                    var n when n.Contains("CCD1", StringComparison.OrdinalIgnoreCase) => 75,
                    var n when n.Contains("Tdie", StringComparison.OrdinalIgnoreCase) => 70,
                    _ => 10
                };

                if (prio > bestTempPriority && sensor.Value.Value > 0)
                {
                    bestTempPriority = prio;
                    tempC = sensor.Value.Value;
                }
            }
            else if (sensor.SensorType == SensorType.Load
                && sensor.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase))
            {
                loadPercent = sensor.Value.Value;
            }
        }
    }

    private static void ExtractGpuMetrics(IHardware gpu, out float tempC, out float loadPercent)
    {
        tempC = 0f;
        loadPercent = 0f;
        int bestTempPriority = -1;

        foreach (ISensor sensor in gpu.Sensors)
        {
            if (!sensor.Value.HasValue)
                continue;

            if (sensor.SensorType == SensorType.Temperature)
            {
                int prio = sensor.Name switch
                {
                    var n when n.Contains("GPU Core", StringComparison.OrdinalIgnoreCase) => 100,
                    var n when n.Contains("Core", StringComparison.OrdinalIgnoreCase) => 90,
                    var n when n.Contains("VR", StringComparison.OrdinalIgnoreCase) => 20,
                    _ => 50
                };

                if (prio > bestTempPriority && sensor.Value.Value > 0)
                {
                    bestTempPriority = prio;
                    tempC = sensor.Value.Value;
                }
            }
            else if (sensor.SensorType == SensorType.Load
                && sensor.Name.Contains("GPU Core", StringComparison.OrdinalIgnoreCase))
            {
                loadPercent = sensor.Value.Value;
            }
        }
    }

    private static void ExtractMemoryMetrics(IHardware memory, out float usedGb, out float availableGb, out float loadPercent)
    {
        usedGb = 0f;
        availableGb = 0f;
        loadPercent = 0f;

        foreach (ISensor sensor in memory.Sensors)
        {
            if (!sensor.Value.HasValue)
                continue;

            if (sensor.SensorType == SensorType.Data)
            {
                if (sensor.Name.Equals("Memory Used", StringComparison.OrdinalIgnoreCase))
                    usedGb = sensor.Value.Value;
                else if (sensor.Name.Equals("Memory Available", StringComparison.OrdinalIgnoreCase))
                    availableGb = sensor.Value.Value;
            }
            else if (sensor.SensorType == SensorType.Load
                && sensor.Name.Equals("Memory", StringComparison.OrdinalIgnoreCase))
            {
                loadPercent = sensor.Value.Value;
            }
        }
    }

    public async Task StopAsync()
    {
        if (_cts is not null)
        {
            _cts.Cancel();
            if (_pollTask is not null)
            {
                try { await _pollTask.ConfigureAwait(false); } catch { /* expected */ }
            }
            _cts.Dispose();
            _cts = null;
            _pollTask = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }

        lock (_computerLock)
        {
            try { _computer?.Close(); } catch { /* ignore */ }
            _computer = null;
        }
    }

    private sealed class UpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (IHardware subHardware in hardware.SubHardware)
                subHardware.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }
}
