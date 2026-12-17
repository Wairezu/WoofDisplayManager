namespace WoofDisplayManager.Core.Models;

public enum DisplayConnectionState
{
    Disconnected = 0,
    Booting = 1,
    Connected = 2,
    MockConnected = 3,
    Suspended = 4,
    Error = 5
}

public sealed record DisplayDeviceInfo(
    DisplayConnectionState State,
    string DevicePath,
    byte FblCode,
    bool DetectedBigEndian,
    bool IsMock,
    string StatusMessage
)
{
    public static DisplayDeviceInfo Disconnected(string message = "Dispositivo 0402:3922 non rilevato") =>
        new(DisplayConnectionState.Disconnected, string.Empty, 0, false, false, message);
}
