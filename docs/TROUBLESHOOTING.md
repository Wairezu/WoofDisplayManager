# Troubleshooting Guide

This guide covers the most common setup and runtime issues on Windows 10/11.

---

## 1. USB LCD (`0402:3922`) Not Detected or Image Looks Wrong

### Display stays on "Searching for 0402:3922 device..."
1. Verify the cooler's internal USB 2.0 header cable is firmly seated on the motherboard.
2. Open **Device Manager → Disk drives** and confirm the ALi `USBLCD` (`VID_0402&PID_3922`) device is enumerated. **Do NOT install Zadig/WinUSB drivers** — WOOF Display Hub uses the native Windows SCSI Pass-Through driver (`IOCTL_SCSI_PASS_THROUGH_DIRECT`).
3. Make sure no other LCD utility (e.g., official TRCC software) is holding an exclusive handle to the device at the same time.
4. Run WOOF Display Hub as **Administrator** (required by Windows for raw SCSI pass-through I/O on physical storage/SCSI devices).

### Colors look inverted (red and blue swapped)
- Open **LCD Display → Advanced Settings** (or **Settings → LCD Hardware & Diagnostics**) and toggle **Invert RGB565 Byte Order**.

### Image looks split, doubled, or sideways
- Click **Send Test Pattern** in **LCD Display → Advanced Settings**.
- Adjust **LCD Orientation** (`0° / 90° / 180° / 270°`; `90°` is the default for standard upright mounting).
- If the image still appears sheared/doubled, toggle **Swap hardware axes (240×320 / 320×240)** in **Settings → LCD Hardware & Diagnostics**.

---

## 2. ARGB Lighting (OpenRGB SDK) Issues

### "OpenRGB disconnected" or LEDs do not change color
1. Install and launch **OpenRGB** with the **SDK Server** enabled on `127.0.0.1:6742` (or configure OpenRGB auto-launch in **ARGB Lighting → OpenRGB Connection**).
2. On first setup in OpenRGB, ensure every ARGB motherboard header has its **LED count configured** (e.g., 20–40 LEDs per header — headers left at `0` LEDs cannot be lit).
3. If your motherboard LEDs stayed stuck in Rainbow after a cold PC reboot, WOOF Display Hub automatically re-syncs controllers at `+3s`, `+8s`, and `+15s` and sends `SET_CUSTOM_MODE` (`Direct`). You can also click **Reconnect** in the **ARGB Lighting** tab.

### Windows 11 Dynamic Lighting blocks ARGB control
- Windows 11's built-in **Dynamic Lighting** service can intercept and override OpenRGB SDK writes.
- Open **Windows Settings → Personalization → Dynamic Lighting** (or click the quick button shown in the WOOF warning banner) and turn **Use Dynamic Lighting on my devices** **Off**.

### Conflicting RGB software
- Close or disable competing RGB services (`ArmouryCrate`, `LightingService`, `iCUE`, `SignalRGB`, `LGHUB`, `RazerSynapse`) that simultaneously fight over motherboard/RAM SMBus & HID lighting controllers.

---

## 3. Fan Control: Read-Only or No PWM Channels Detected

### Banner says "Read-Only Mode" or "Fan control not supported"
1. **Check Administrator Privileges**: Reading/writing motherboard SuperIO registers via `LibreHardwareMonitorLib` requires running WOOF Display Hub as **Administrator**.
2. **BIOS / OEM Firmware Locks**: Some motherboards and most laptops expose fan RPM sensors as read-only or manage fans exclusively via the Embedded Controller (EC). In that case, WOOF Display Hub intentionally enters **Read-Only** mode and never performs unsafe experimental writes.
3. **BIOS Fail-Safe**: Whenever WOOF Display Hub exits cleanly, enters Sleep, or receives a Windows shutdown signal (`SessionEnding`), it automatically restores default motherboard BIOS control (`SetDefault()`). You can also trigger this manually at any time using **Return control to BIOS**.

---

## 4. Startup with Windows & System Tray

### App does not start automatically after reboot
1. Open **Settings → System & Sensors** and toggle **Start automatically with Windows (in background)** off and back on.
2. Verify the status pill below the checkbox reads **Active — Task Scheduler verified** (green dot).
3. Because WOOF Display Hub runs with elevated privileges (`HighestAvailable`), auto-start uses **Windows Task Scheduler** (`WOOF Display Hub`) rather than the standard Startup folder, with a 4-second logon delay so USB and OpenRGB services initialize first.

### Changing what happens when pressing the `X` button
- Go to **Settings → System & Sensors → Close Behavior → When I press the X button** and choose between:
  - **Ask every time** (default)
  - **Minimize to background** (hides window to the System Tray and pauses UI preview rendering)
  - **Exit application** (clean hardware shutdown)

---

## 5. Drag & Drop Backgrounds Not Working
- WOOF Display Hub registers Win32 `WM_DROPFILES` UIPI message filters (`ChangeWindowMessageFilterEx`) so dragging images (`.png`, `.jpg`, `.webp`, `.bmp`), GIFs (`.gif`), or short videos (`.mp4`, `.webm`, `.mov`) from File Explorer works even when running as Administrator.
- For video files (`.mp4`, `.webm`, `.mov`), ensure `ffmpeg.exe` is available on your `PATH` (or next to the app executable) for frame extraction, or use `.gif` / static images which require zero external tools.
