using System.Management;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Display;

/// <summary>
/// Native Windows SCSI Pass-Through Direct driver for Thermalright Frozen Warframe 360 LCD
/// (ALi Corp VID_0402 / PID_3922, 320x240 RGB565).
/// Zero per-frame heap allocations using reusable pinned buffers.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ThermalrightScsiDisplay : IDisplayTransport
{
    private const uint ScsiTimeoutSeconds = 5;
    private const int MaxBootRetries = 5;
    private static readonly TimeSpan BootRetryDelay = TimeSpan.FromSeconds(3);

    private readonly object _ioLock = new();
    private readonly byte[] _controlBuffer = new byte[ScsiProtocol.PollBufferSize]; // Reused for Poll/Init/Clear
    private SafeFileHandle? _handle;
    private bool _disposed;

    public bool IsConnected => _handle is { IsInvalid: false, IsClosed: false }
        && DeviceInfo.State == DisplayConnectionState.Connected;

    public DisplayDeviceInfo DeviceInfo { get; private set; } = DisplayDeviceInfo.Disconnected();

    public async Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        Disconnect();

        var devicePath = FindDevicePath();
        if (string.IsNullOrEmpty(devicePath))
        {
            DeviceInfo = DisplayDeviceInfo.Disconnected("Dispositivo USB 0402:3922 non trovato");
            return false;
        }

        SafeFileHandle? handle = null;
        try
        {
            handle = NativeScsiInterop.CreateFileW(
                devicePath,
                NativeScsiInterop.GENERIC_READ | NativeScsiInterop.GENERIC_WRITE,
                NativeScsiInterop.FILE_SHARE_READ | NativeScsiInterop.FILE_SHARE_WRITE,
                IntPtr.Zero,
                NativeScsiInterop.OPEN_EXISTING,
                NativeScsiInterop.FILE_ATTRIBUTE_NORMAL,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                DeviceInfo = new DisplayDeviceInfo(
                    DisplayConnectionState.Error,
                    devicePath,
                    0,
                    false,
                    false,
                    $"Impossibile aprire il dispositivo SCSI (Win32 error {err}). Eseguire come Amministratore.");
                return false;
            }

            lock (_ioLock)
            {
                _handle = handle;
            }

            // Step 1: Poll / Handshake (retry if display is still booting)
            PollResult pollResult = default;

            for (int attempt = 0; attempt < MaxBootRetries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryPollOnce(out pollResult))
                {
                    Disconnect();
                    DeviceInfo = new DisplayDeviceInfo(
                        DisplayConnectionState.Error,
                        devicePath,
                        0,
                        false,
                        false,
                        "Handshake SCSI fallito sul dispositivo 0402:3922.");
                    return false;
                }

                if (!pollResult.IsBooting)
                    break;

                DeviceInfo = new DisplayDeviceInfo(
                    DisplayConnectionState.Booting,
                    devicePath,
                    pollResult.FblCode,
                    false,
                    false,
                    "Display in fase di avvio... attendo 3s");

                await Task.Delay(BootRetryDelay, cancellationToken).ConfigureAwait(false);
            }

            if (pollResult.IsBooting)
            {
                Disconnect();
                DeviceInfo = new DisplayDeviceInfo(
                    DisplayConnectionState.Booting,
                    devicePath,
                    pollResult.FblCode,
                    false,
                    false,
                    "Il display è ancora in boot, nuovo tentativo in corso...");
                return false;
            }

            // Step 2: Init (once per connection, 0xE100 bytes of zeros)
            if (!TrySendInit())
            {
                Disconnect();
                DeviceInfo = new DisplayDeviceInfo(
                    DisplayConnectionState.Error,
                    devicePath,
                    pollResult.FblCode,
                    pollResult.IsBigEndian,
                    false,
                    "Comando Init SCSI fallito.");
                return false;
            }

            DeviceInfo = new DisplayDeviceInfo(
                DisplayConnectionState.Connected,
                devicePath,
                pollResult.FblCode,
                pollResult.IsBigEndian,
                false,
                $"Connesso (0402:3922 • FBL 0x{pollResult.FblCode:X2} • {(pollResult.IsBigEndian ? "BE" : "LE")})");

            return true;
        }
        catch (OperationCanceledException)
        {
            Disconnect();
            throw;
        }
        catch (Exception ex)
        {
            handle?.Dispose();
            Disconnect();
            DeviceInfo = new DisplayDeviceInfo(
                DisplayConnectionState.Error,
                devicePath,
                0,
                false,
                false,
                $"Errore connessione SCSI: {ex.Message}");
            return false;
        }
    }

    private bool TryPollOnce(out PollResult pollResult)
    {
        pollResult = default;
        lock (_ioLock)
        {
            Span<byte> cdb = stackalloc byte[ScsiProtocol.CdbLength];
            ScsiProtocol.BuildPollCdb(cdb);
            Array.Clear(_controlBuffer, 0, _controlBuffer.Length);

            if (!ExecuteScsiTransfer(cdb, NativeScsiInterop.SCSI_IOCTL_DATA_IN, _controlBuffer, ScsiProtocol.PollBufferSize))
                return false;

            pollResult = ScsiProtocol.ParsePollResponse(_controlBuffer);
            return true;
        }
    }

    private bool TrySendInit()
    {
        lock (_ioLock)
        {
            Span<byte> cdb = stackalloc byte[ScsiProtocol.CdbLength];
            ScsiProtocol.BuildInitCdb(cdb);
            Array.Clear(_controlBuffer, 0, _controlBuffer.Length);
            return ExecuteScsiTransfer(cdb, NativeScsiInterop.SCSI_IOCTL_DATA_OUT, _controlBuffer, ScsiProtocol.InitBufferSize);
        }
    }

    public unsafe bool SendFrameRgb565(ReadOnlySpan<byte> rgb565Frame)
    {
        if (rgb565Frame.Length < ScsiProtocol.FrameByteSize)
            throw new ArgumentException($"Frame must be at least {ScsiProtocol.FrameByteSize} bytes.", nameof(rgb565Frame));

        lock (_ioLock)
        {
            if (_handle is null || _handle.IsInvalid || _handle.IsClosed)
                return false;

            Span<byte> cdb = stackalloc byte[ScsiProtocol.CdbLength];

            fixed (byte* framePtr = rgb565Frame)
            {
                for (int chunk = 0; chunk < ScsiProtocol.ChunkCount; chunk++)
                {
                    ScsiProtocol.BuildFrameChunkCdb(chunk, cdb);
                    int offset = ScsiProtocol.GetChunkOffset(chunk);
                    int size = ScsiProtocol.GetChunkSize(chunk);

                    if (!ExecuteScsiTransferPointer(cdb, NativeScsiInterop.SCSI_IOCTL_DATA_OUT, framePtr + offset, size))
                    {
                        DisconnectUnlocked();
                        DeviceInfo = DisplayDeviceInfo.Disconnected("Connessione persa durante invio frame. Riconnessione...");
                        return false;
                    }
                }
            }

            return true;
        }
    }

    public bool Clear()
    {
        lock (_ioLock)
        {
            if (_handle is null || _handle.IsInvalid || _handle.IsClosed)
                return false;

            Span<byte> cdb = stackalloc byte[ScsiProtocol.CdbLength];
            ScsiProtocol.BuildClearCdb(cdb);
            Array.Clear(_controlBuffer, 0, _controlBuffer.Length);

            return ExecuteScsiTransfer(cdb, NativeScsiInterop.SCSI_IOCTL_DATA_OUT, _controlBuffer, ScsiProtocol.ClearBufferSize);
        }
    }

    public void Disconnect()
    {
        lock (_ioLock)
        {
            DisconnectUnlocked();
        }
    }

    private void DisconnectUnlocked()
    {
        if (_handle is not null)
        {
            try
            {
                _handle.Dispose();
            }
            catch
            {
                // Ignore cleanup exceptions on already-removed USB device handles
            }

            _handle = null;
        }
    }

    private unsafe bool ExecuteScsiTransfer(ReadOnlySpan<byte> cdb, byte dataIn, byte[] buffer, int length)
    {
        lock (_ioLock)
        {
            fixed (byte* ptr = buffer)
            {
                return ExecuteScsiTransferPointer(cdb, dataIn, ptr, length);
            }
        }
    }

    private unsafe bool ExecuteScsiTransferPointer(ReadOnlySpan<byte> cdb, byte dataIn, byte* dataPointer, int length)
    {
        if (_handle is null || _handle.IsInvalid || _handle.IsClosed)
            return false;

        var sptdwb = new NativeScsiInterop.ScsiPassThroughDirectWithSense();
        sptdwb.Sptd.Length = (ushort)Marshal.SizeOf<NativeScsiInterop.ScsiPassThroughDirect>();
        sptdwb.Sptd.CdbLength = ScsiProtocol.CdbLength;
        sptdwb.Sptd.SenseInfoLength = 32;
        sptdwb.Sptd.DataIn = dataIn;
        sptdwb.Sptd.DataTransferLength = (uint)length;
        sptdwb.Sptd.TimeOutValue = ScsiTimeoutSeconds;
        sptdwb.Sptd.DataBuffer = (IntPtr)dataPointer;
        sptdwb.Sptd.SenseInfoOffset = (uint)Marshal.OffsetOf<NativeScsiInterop.ScsiPassThroughDirectWithSense>(
            nameof(NativeScsiInterop.ScsiPassThroughDirectWithSense.SenseBuf));

        for (int i = 0; i < ScsiProtocol.CdbLength; i++)
        {
            sptdwb.Sptd.Cdb[i] = cdb[i];
        }

        uint structSize = (uint)Marshal.SizeOf<NativeScsiInterop.ScsiPassThroughDirectWithSense>();
        bool ok = NativeScsiInterop.DeviceIoControl(
            _handle,
            NativeScsiInterop.IOCTL_SCSI_PASS_THROUGH_DIRECT,
            ref sptdwb,
            structSize,
            ref sptdwb,
            structSize,
            out _,
            IntPtr.Zero);

        return ok && sptdwb.Sptd.ScsiStatus == 0;
    }

    /// <summary>
    /// Locates the Thermalright ALi USB LCD device path using SetupAPI (Disk & CDROM interfaces)
    /// walking up the PnP parent tree for VID_0402&amp;PID_3922, with WMI Win32_DiskDrive fallback.
    /// </summary>
    public static string? FindDevicePath()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        var path = FindViaSetupApi(NativeScsiInterop.GUID_DEVINTERFACE_DISK)
            ?? FindViaSetupApi(NativeScsiInterop.GUID_DEVINTERFACE_CDROM)
            ?? FindViaWmi();

        return path;
    }

    private static string? FindViaSetupApi(Guid interfaceGuid)
    {
        var guid = interfaceGuid;
        IntPtr deviceInfoSet = NativeScsiInterop.SetupDiGetClassDevsW(
            ref guid,
            null,
            IntPtr.Zero,
            NativeScsiInterop.DIGCF_PRESENT | NativeScsiInterop.DIGCF_DEVICEINTERFACE);

        if (deviceInfoSet == IntPtr.Zero || deviceInfoSet == new IntPtr(-1))
            return null;

        try
        {
            uint index = 0;
            while (true)
            {
                var interfaceData = new NativeScsiInterop.SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<NativeScsiInterop.SP_DEVICE_INTERFACE_DATA>()
                };

                if (!NativeScsiInterop.SetupDiEnumDeviceInterfaces(
                        deviceInfoSet,
                        IntPtr.Zero,
                        ref guid,
                        index,
                        ref interfaceData))
                {
                    break;
                }

                index++;

                var devInfoData = new NativeScsiInterop.SP_DEVINFO_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<NativeScsiInterop.SP_DEVINFO_DATA>()
                };

                NativeScsiInterop.SetupDiGetDeviceInterfaceDetailW(
                    deviceInfoSet,
                    ref interfaceData,
                    IntPtr.Zero,
                    0,
                    out uint requiredSize,
                    ref devInfoData);

                if (requiredSize == 0)
                    continue;

                IntPtr detailBuffer = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    // On x64 cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W is 8; on x86 it is 6.
                    int cbSize = IntPtr.Size == 8 ? 8 : 6;
                    Marshal.WriteInt32(detailBuffer, cbSize);

                    if (!NativeScsiInterop.SetupDiGetDeviceInterfaceDetailW(
                            deviceInfoSet,
                            ref interfaceData,
                            detailBuffer,
                            requiredSize,
                            out _,
                            ref devInfoData))
                    {
                        continue;
                    }

                    string devicePath = Marshal.PtrToStringUni(detailBuffer + 4) ?? string.Empty;
                    if (MatchesTargetUsbDevice(devInfoData.DevInst, devicePath))
                    {
                        return devicePath;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            NativeScsiInterop.SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }

        return null;
    }

    private static unsafe bool MatchesTargetUsbDevice(uint devInst, string devicePath)
    {
        if (devicePath.Contains("USBLCD", StringComparison.OrdinalIgnoreCase)
            || devicePath.Contains(ScsiProtocol.DeviceHardwareIdToken, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Walk up to 4 PnP parent nodes to find the USB device containing VID_0402&PID_3922
        uint current = devInst;
        char* idBuf = stackalloc char[512];

        for (int depth = 0; depth < 4; depth++)
        {
            if (NativeScsiInterop.CM_Get_Device_IDW(current, idBuf, 512, 0) == NativeScsiInterop.CR_SUCCESS)
            {
                var deviceId = new string(idBuf);
                if (deviceId.Contains(ScsiProtocol.DeviceHardwareIdToken, StringComparison.OrdinalIgnoreCase)
                    || deviceId.Contains("USBLCD", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (NativeScsiInterop.CM_Get_Parent(out uint parent, current, 0) != NativeScsiInterop.CR_SUCCESS || parent == 0)
                break;

            current = parent;
        }

        return false;
    }

    private static string? FindViaWmi()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT DeviceID, PNPDeviceID, Model FROM Win32_DiskDrive");
            using var results = searcher.Get();

            foreach (ManagementBaseObject obj in results)
            {
                string pnp = obj["PNPDeviceID"]?.ToString() ?? string.Empty;
                string model = obj["Model"]?.ToString() ?? string.Empty;
                string deviceId = obj["DeviceID"]?.ToString() ?? string.Empty;

                if (pnp.Contains(ScsiProtocol.DeviceHardwareIdToken, StringComparison.OrdinalIgnoreCase)
                    || pnp.Contains("USBLCD", StringComparison.OrdinalIgnoreCase)
                    || model.Contains("USBLCD", StringComparison.OrdinalIgnoreCase))
                {
                    return deviceId;
                }
            }
        }
        catch
        {
            // WMI may be unavailable or restricted; SetupAPI already ran
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Disconnect();
    }
}
