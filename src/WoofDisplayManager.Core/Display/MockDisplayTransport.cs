using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Display;

/// <summary>
/// In-memory display simulator allowing full UI preview and layout testing when no physical USB LCD is attached.
/// </summary>
public sealed class MockDisplayTransport : IDisplayTransport
{
    private readonly byte[] _lastFrame = new byte[ScsiProtocol.FrameByteSize];
    private long _framesSent;

    public bool IsConnected { get; private set; }
    public long FramesSent => Interlocked.Read(ref _framesSent);
    public bool WasCleared { get; private set; }

    public DisplayDeviceInfo DeviceInfo { get; private set; } =
        new(DisplayConnectionState.Disconnected, "MOCK://0402:3922", ScsiProtocol.Fbl320x240LittleEndian, false, true, "Simulatore disconnesso");

    public Task<bool> ConnectAsync(CancellationToken cancellationToken = default)
    {
        IsConnected = true;
        WasCleared = false;
        DeviceInfo = new DisplayDeviceInfo(
            DisplayConnectionState.MockConnected,
            "MOCK://0402:3922",
            ScsiProtocol.Fbl320x240LittleEndian,
            false,
            true,
            "Modalità Simulatore attiva (320×240 RGB565)");
        return Task.FromResult(true);
    }

    public bool SendFrameRgb565(ReadOnlySpan<byte> rgb565Frame)
    {
        if (!IsConnected || rgb565Frame.Length < ScsiProtocol.FrameByteSize)
            return false;

        rgb565Frame[..ScsiProtocol.FrameByteSize].CopyTo(_lastFrame);
        Interlocked.Increment(ref _framesSent);
        return true;
    }

    public bool Clear()
    {
        if (!IsConnected)
            return false;

        Array.Clear(_lastFrame, 0, _lastFrame.Length);
        WasCleared = true;
        return true;
    }

    public void Disconnect()
    {
        IsConnected = false;
        DeviceInfo = new DisplayDeviceInfo(
            DisplayConnectionState.Disconnected,
            "MOCK://0402:3922",
            ScsiProtocol.Fbl320x240LittleEndian,
            false,
            true,
            "Simulatore disconnesso");
    }

    public ReadOnlySpan<byte> GetLastFrame() => _lastFrame;

    public void Dispose()
    {
        Disconnect();
    }
}
