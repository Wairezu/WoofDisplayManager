# Hardware Compatibility

WOOF Display Hub is designed to degrade gracefully across different Windows 10/11 PCs. Features that require specific hardware (such as the USB LCD or writable motherboard SuperIO PWM headers) are detected at runtime without blocking unrelated capabilities.

---

## 1. Directly Tested Hardware

The following configuration has been physically tested end-to-end:

| Category | Model / Device | Status | Notes |
| :--- | :--- | :--- | :--- |
| **USB AIO LCD** | **Thermalright Frozen Warframe 360 Black ARGB** (`VID 0x0402 / PID 0x3922`, ALi Corp. SCSI `320×240`, FBL `0x32`/`0x33`) | **Verified** | Native `IOCTL_SCSI_PASS_THROUGH_DIRECT` without Zadig/WinUSB drivers. Supports 0°/90°/180°/270° rotation, wire axis swap, RGB565 byte-order toggle, and sleep/exit clear. |
| **Motherboard / PWM** | **ASUS TUF GAMING X670E-PLUS** (SuperIO Nuvoton + 3× ARGB headers) | **Verified** | Writable PWM curves, RPM readouts, BIOS fail-safe restoration, and OpenRGB `Direct` ARGB sync (40 LEDs/header). |
| **CPU / GPU / RAM** | **AMD Ryzen 7 7800X3D**, **AMD Radeon RX 7800 XT**, **DDR5 RGB RAM** | **Verified** | Temperature/load sensors via LibreHardwareMonitorLib + exact physical RAM via Win32 `GlobalMemoryStatusEx`. |
| **Live FPS** | DirectX 11/12 & Vulkan games via Windows ETW / optional RTSS Shared Memory | **Verified** | Zero DLL injection (anti-cheat safe). |
| **Media & Audio** | Spotify / Windows SMTC + WASAPI Loopback FFT | **Verified** | Real track timeline, album art, and 14-band live audio spectrum visualizer. |

---

## 2. Theoretically Compatible / Generic Hardware

The following hardware categories use standard vendor-agnostic Windows APIs or open libraries and are expected to work on many systems, though not every individual board or model has been physically tested:

- **Other Thermalright ALi `0402:3922` 320×240 SCSI LCDs** (e.g., other Frozen Warframe / Assassin Vision variants sharing VID `0x0402`, PID `0x3922`, and FBL `0x32`/`0x33`):
  - If colors look swapped (red/blue inverted), enable **Invert RGB565 Byte Order** in *Settings*.
  - If the image appears split or doubled, toggle **Swap hardware axes (240×320 / 320×240)** and verify using **Send Test Pattern**.
- **Generic Motherboards (ASUS, MSI, Gigabyte, ASRock, etc.) for Fan Control**:
  - Any motherboard SuperIO / Embedded Controller exposed as writable by `LibreHardwareMonitorLib` (`SensorType.Control`) is supported automatically.
  - Fan curves and custom fan names are **scoped per motherboard ID** (`HardwareProfiles`), so moving your configuration file to a different PC will never apply curves to the wrong controller.
  - If a motherboard exposes RPM tachometers without writable PWM controls, WOOF Display Hub automatically switches the **Fan Control** tab to **Read-Only** mode and never attempts experimental writes.
- **Generic CPUs & GPUs**:
  - Intel, AMD, and NVIDIA CPUs/GPUs supported by `LibreHardwareMonitorLib` (`0.9.6`).
  - RAM usage always uses native Windows `GlobalMemoryStatusEx` (works on 100% of Windows 10/11 PCs regardless of motherboard or sensor driver).
- **ARGB Devices via OpenRGB SDK**:
  - Any motherboard, RAM, GPU, fan hub, or peripheral supported by **OpenRGB** (`127.0.0.1:6742`).
- **Wireless Peripherals & Smart Battery Monitoring**:
  - **Xbox / XInput controllers** (`xinput1_4.dll` — native Windows battery level & wireless/wired type).
  - **Bluetooth Classic & BLE peripherals** (mice, keyboards, headsets, gamepads) exposing standard Windows PnP `DEVPKEY_Device_BatteryLevel` or Bluetooth GATT Battery Service (`0x180F` / `0x2A19` + Battery Power State `0x2A1A`).
  - **Real-time plug/unplug events** via Windows `WM_DEVICECHANGE` and WinRT BLE `DeviceWatcher`, combined with lightweight 45-second polling.
  - **Cable / Wireless Deduplication**: when a wireless peripheral is plugged in via USB to charge and shares a reliable hardware identity (`ContainerId`, serial, or VID/PID), WOOF Display Hub merges it into a single entry instead of duplicating it.
  - **Honest Capability Reporting**: each device reports its actual Windows support tier (`Full`, `Partial`, `Unsupported`). If a peripheral does not expose charging status to Windows (common with proprietary 2.4 GHz USB dongles), WOOF Display Hub displays *Charging state unavailable* rather than guessing or inventing percentages.

---

## 3. Known Limitations

- **Windows Only**: Requires Windows 10 (build 19041+) or Windows 11 (x64).
- **Non-`0402:3922` USB LCDs**: HID-based or proprietary non-SCSI displays (e.g., NZXT Kraken, Corsair iCUE LCD, or different Thermalright VID/PID revisions) are not currently supported. You can still test all layouts and use Fan/ARGB/Telemetry features via **Mock / Simulator Display Mode**.
- **Motherboards with Locked / EC-Only Fan Controllers**: Some laptops and OEM prebuilts lock PWM writes in firmware; those systems gracefully degrade to **Read-Only** or **Unsupported** in the Fan Control tab.
- **Windows 11 Dynamic Lighting**: Can override OpenRGB SDK writes on compatible motherboards/peripherals unless disabled in Windows Settings (*Personalization → Dynamic Lighting*).
- **Proprietary 2.4 GHz Wireless Dongles**: Some Logitech/Razer/SteelSeries/Corsair wireless mice and headsets only expose battery percentage and charging status over vendor-proprietary HID protocols rather than standard Windows PnP/GATT APIs. On those devices, Windows does not provide battery or charging telemetry natively, and WOOF Display Hub cleanly reports the exact level of support available without installing custom drivers or fabricating readings.
