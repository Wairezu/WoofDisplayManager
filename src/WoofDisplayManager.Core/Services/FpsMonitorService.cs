using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Anti-cheat safe live FPS monitor using Windows ETW (DXGI &amp; D3D9 Present events — same mechanism as PresentMon,
/// zero DLL injection) with optional read-only RTSS Shared Memory (MSI Afterburner) fallback.
/// </summary>
public sealed class FpsMonitorService : IDisposable
{
    private const string EtwSessionName = "WoofDisplayManager_PresentMon_ETW";
    private static readonly Guid DxgiProviderGuid = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9ProviderGuid = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private const int DxgiPresentStartEventId = 42;
    private const int D3D9PresentStartEventId = 1;

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "dwm", "explorer", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost",
        "ApplicationFrameHost", "Taskmgr", "SystemSettings", "TextInputHost", "LockApp",
        "WoofDisplayManager", "WoofDisplayHub",
        "chrome", "msedge", "msedgewebview2", "firefox", "brave", "opera", "opera_gx", "vivaldi", "waterfox", "librewolf",
        "Spotify", "Discord", "Teams", "ms-teams", "Slack", "Code", "devenv", "WindowsTerminal",
        "cmd", "powershell", "pwsh", "notepad", "msiexec", "RTSS", "MSIAfterburner",
        "OpenRGB", "obs64", "steamwebhelper", "EpicWebHelper", "ArmouryCrate",
        "wallpaper32", "wallpaper64", "Rainmeter", "ShareX", "SnippingTool", "NVIDIA Overlay", "nvcontainer"
    };

    public static bool IsIgnoredProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return true;

        string normalized = Path.GetFileNameWithoutExtension(processName.Trim());
        return string.IsNullOrWhiteSpace(normalized) || IgnoredProcesses.Contains(normalized);
    }

    private readonly ConfigService _configService;
    private readonly ConcurrentDictionary<int, Queue<long>> _etwFrameTimestamps = new();
    private readonly object _etwQueueLock = new();

    private TraceEventSession? _etwSession;
    private Task? _etwTask;
    private Task? _evaluatorTask;
    private CancellationTokenSource? _cts;
    private volatile int _foregroundPid;
    private volatile string _foregroundProcessName = string.Empty;
    private DateTime _lastActiveUtc = DateTime.MinValue;
    private string _lastActiveProcessName = string.Empty;
    private bool _disposed;

    public FpsSnapshot Current { get; private set; } = FpsSnapshot.Empty;

    public FpsMonitorService(ConfigService configService)
    {
        _configService = configService;
    }

    public void Start()
    {
        if (_cts is not null)
            return;

        _cts = new CancellationTokenSource();

        if (OperatingSystem.IsWindows())
        {
            _etwTask = Task.Run(() => RunEtwListener(_cts.Token), _cts.Token);
            _evaluatorTask = Task.Run(() => RunEvaluatorLoopAsync(_cts.Token), _cts.Token);
        }
    }

    private void RunEtwListener(CancellationToken ct)
    {
        try
        {
            if (TraceEventSession.GetActiveSessionNames().Contains(EtwSessionName))
            {
                using var stale = new TraceEventSession(EtwSessionName) { StopOnDispose = true };
            }

            _etwSession = new TraceEventSession(EtwSessionName)
            {
                StopOnDispose = true
            };

            _etwSession.EnableProvider(DxgiProviderGuid, TraceEventLevel.Informational);
            _etwSession.EnableProvider(D3D9ProviderGuid, TraceEventLevel.Informational);

            _etwSession.Source.Dynamic.All += OnTraceEvent;

            using var reg = ct.Register(() =>
            {
                try { _etwSession?.Stop(noThrow: true); } catch { /* ignore */ }
            });

            _etwSession.Source.Process();
        }
        catch
        {
            // ETW unavailable (e.g., non-admin environment); RTSS fallback still operates if enabled
        }
    }

    private void OnTraceEvent(TraceEvent evt)
    {
        int id = (int)evt.ID;
        bool isPresent = (evt.ProviderGuid == DxgiProviderGuid && id == DxgiPresentStartEventId)
            || (evt.ProviderGuid == D3D9ProviderGuid && id == D3D9PresentStartEventId);

        if (!isPresent)
            return;

        int pid = evt.ProcessID;
        if (pid <= 4 || pid != _foregroundPid)
            return;

        long nowTicks = Stopwatch.GetTimestamp();
        lock (_etwQueueLock)
        {
            if (!_etwFrameTimestamps.TryGetValue(pid, out var queue))
            {
                queue = new Queue<long>(256);
                _etwFrameTimestamps[pid] = queue;
            }
            queue.Enqueue(nowTicks);
        }
    }

    private async Task RunEvaluatorLoopAsync(CancellationToken ct)
    {
        long tickFreq = Stopwatch.Frequency;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                RefreshForegroundProcess();

                int etwFps = ComputeEtwFps(_foregroundPid, tickFreq);
                string procName = _foregroundProcessName;
                bool isIgnored = IsIgnoredProcess(procName);

                if (!isIgnored && etwFps >= 5)
                {
                    _lastActiveUtc = DateTime.UtcNow;
                    _lastActiveProcessName = procName;
                    Current = new FpsSnapshot(true, etwFps, procName, "ETW", _lastActiveUtc);
                }
                else if (_configService.Current.Display.EnableRtssFpsFallback
                    && TryReadRtssFps(out int rtssFps, out string rtssApp)
                    && rtssFps >= 5)
                {
                    _lastActiveUtc = DateTime.UtcNow;
                    _lastActiveProcessName = rtssApp;
                    Current = new FpsSnapshot(true, rtssFps, rtssApp, "RTSS", _lastActiveUtc);
                }
                else
                {
                    Current = new FpsSnapshot(false, 0, _lastActiveProcessName, "None", _lastActiveUtc);
                }
            }
            catch
            {
                // Keep evaluator resilient
            }

            try
            {
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private int ComputeEtwFps(int pid, long tickFrequency)
    {
        if (pid <= 4)
            return 0;

        long cutoff = Stopwatch.GetTimestamp() - tickFrequency; // 1.0 second sliding window
        lock (_etwQueueLock)
        {
            if (_etwFrameTimestamps.Count > 8)
            {
                foreach (var key in _etwFrameTimestamps.Keys)
                {
                    if (key != pid)
                        _etwFrameTimestamps.TryRemove(key, out _);
                }
            }

            if (!_etwFrameTimestamps.TryGetValue(pid, out var queue))
                return 0;

            while (queue.Count > 0 && queue.Peek() < cutoff)
                queue.Dequeue();

            return queue.Count;
        }
    }

    private void RefreshForegroundProcess()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            _foregroundPid = 0;
            _foregroundProcessName = string.Empty;
            return;
        }

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        int pidInt = (int)pid;

        if (pidInt == _foregroundPid)
            return;

        _foregroundPid = pidInt;
        try
        {
            using var proc = Process.GetProcessById(pidInt);
            _foregroundProcessName = proc.ProcessName;
        }
        catch
        {
            _foregroundProcessName = string.Empty;
        }
    }

    /// <summary>
    /// Reads active game FPS from RTSSSharedMemoryV2 (MSI Afterburner / RivaTuner) if present.
    /// Read-only memory mapped access; zero hooks or DLL injection.
    /// </summary>
    private static bool TryReadRtssFps(out int fps, out string appName)
    {
        fps = 0;
        appName = string.Empty;

        try
        {
            using var mmf = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read);
            using var accessor = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);

            uint signature = accessor.ReadUInt32(0);
            if (signature != 0x52545353) // "RTSS"
                return false;

            uint version = accessor.ReadUInt32(4);
            if (version < 0x00020000)
                return false;

            uint appEntrySize = accessor.ReadUInt32(8);
            uint appArrOffset = accessor.ReadUInt32(12);
            uint appArrSize = accessor.ReadUInt32(16);

            if (appEntrySize < 292 || appArrSize == 0 || appArrSize > 256)
                return false;

            byte[] nameBuf = new byte[260];
            uint bestFps = 0;
            string bestName = string.Empty;

            for (uint i = 0; i < appArrSize; i++)
            {
                long entryOffset = appArrOffset + (long)i * appEntrySize;
                uint pid = accessor.ReadUInt32(entryOffset);
                if (pid == 0)
                    continue;

                // Layout: [0..3] dwProcessID, [4..263] szName[260], [264..267] dwFlags,
                // [268..271] dwTime0, [272..275] dwTime1, [276..279] dwFrames, [280..283] dwFrameTime
                uint dwTime0 = accessor.ReadUInt32(entryOffset + 268);
                uint dwTime1 = accessor.ReadUInt32(entryOffset + 272);
                uint dwFrames = accessor.ReadUInt32(entryOffset + 276);
                uint dwFrameTime = accessor.ReadUInt32(entryOffset + 280);

                uint computedFps = 0;
                if (dwTime1 > dwTime0 && dwFrames > 0)
                {
                    computedFps = (uint)Math.Round(dwFrames * 1000.0 / (dwTime1 - dwTime0));
                }
                else if (dwFrameTime > 0)
                {
                    computedFps = (uint)Math.Round(1_000_000.0 / dwFrameTime);
                }

                if (computedFps > bestFps && computedFps <= 2000)
                {
                    accessor.ReadArray(entryOffset + 4, nameBuf, 0, nameBuf.Length);
                    int nul = Array.IndexOf(nameBuf, (byte)0);
                    string rawPath = Encoding.ASCII.GetString(nameBuf, 0, nul >= 0 ? nul : nameBuf.Length);
                    string exeName = Path.GetFileNameWithoutExtension(rawPath);

                    if (!IgnoredProcesses.Contains(exeName))
                    {
                        bestFps = computedFps;
                        bestName = exeName;
                    }
                }
            }

            if (bestFps > 0)
            {
                fps = (int)bestFps;
                appName = bestName;
                return true;
            }
        }
        catch
        {
            // RTSS not running or shared memory unavailable
        }

        return false;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    public async Task StopAsync()
    {
        if (_cts is null)
            return;

        _cts.Cancel();
        try { _etwSession?.Stop(noThrow: true); } catch { /* ignore */ }

        if (_evaluatorTask is not null)
        {
            try { await _evaluatorTask.ConfigureAwait(false); } catch { /* ignore */ }
        }

        if (_etwTask is not null)
        {
            try { await _etwTask.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { /* ignore */ }
        }

        _etwSession?.Dispose();
        _etwSession = null;
        _cts.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try { StopAsync().GetAwaiter().GetResult(); } catch { /* ignore */ }
    }
}
