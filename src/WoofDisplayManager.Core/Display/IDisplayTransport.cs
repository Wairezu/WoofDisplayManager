using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Display;

public interface IDisplayTransport : IDisposable
{
    bool IsConnected { get; }
    DisplayDeviceInfo DeviceInfo { get; }

    Task<bool> ConnectAsync(CancellationToken cancellationToken = default);
    bool SendFrameRgb565(ReadOnlySpan<byte> rgb565Frame);
    bool Clear();
    void Disconnect();
}
