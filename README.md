# WOOF Display Hub

Native, lightweight Windows 10/11 desktop utility built with **.NET 8**, **WPF (WPF-UI)**, and **SkiaSharp** to unify:

- **USB AIO LCD Control (`320×240`)** for Thermalright Frozen Warframe 360 (`VID 0x0402 / PID 0x3922`, native Windows SCSI Pass-Through — no Zadig/WinUSB drivers required).
- **WOOF Visual Theme Engine 2.0** — 10 structurally distinct visual themes (`Clean`, `Cyberpunk`, `Matrix`, `S.P.Q.R.`, `Western`, `Lovecraft`, `Comics`, `Pompompurin`, `Zelda`, `8-Bit`) applied across LCD modes and wireless notifications.
- **Wireless Devices & Smart Notifications** — dedicated **Wireless Devices** tab and live **Home** battery widget with dynamic connect/disconnect detection, real charging state reporting, cable/wireless deduplication, persistent WOOF-internal device aliases, and 4 smart anti-spam notifications (low battery, charge complete, disconnect grace window, new connection) with Gaming Mode filtering.
- **Hardware Telemetry & Anti-Cheat Safe Live FPS** — CPU, GPU, exact physical RAM (`GlobalMemoryStatusEx`), and live FPS via Windows ETW (with optional RTSS Shared Memory fallback — zero DLL injection).
- **PWM Fan Curve Control** — interactive curve editor, global 1-click presets (*Auto Cooling*, *Silent*, *Balanced*, *Performance*, *Full Speed*, *BIOS Auto*), motherboard-scoped profiles, thermal fail-safe (85 °C → 100%), and automatic BIOS restoration on exit/sleep/shutdown.
- **ARGB Lighting Sync via OpenRGB SDK** — global sync or clear single-device customization with friendly localized effect names, 3 custom color presets, automatic `Direct` mode activation, and conflict diagnostics.
- **Low-Impact Gaming Performance Mode** — automatically pauses UI preview when minimized to the System Tray and throttles purely decorative LCD animations while a game is active, keeping telemetry and fan fail-safes 100% active.

---

## Requirements

- **OS**: Windows 10 (build 19041+) or Windows 11 (x64)
- **Runtime**: Self-contained release packages include .NET 8, or install the [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) when building from source.
- **Optional**:
  - [OpenRGB](https://openrgb.org/) (with SDK Server enabled on `127.0.0.1:6742`) for ARGB lighting sync.
  - `ffmpeg` on `PATH` only if you want to drop `.mp4`/`.webm`/`.mov` clips as LCD backgrounds (`.png`, `.jpg`, `.webp`, `.bmp`, and `.gif` work natively out of the box).

---

## Administrator Privileges Explained

WOOF Display Hub requests **Administrator** elevation because Windows requires it for low-level hardware access. Here is the exact breakdown:

| Feature | Requires Administrator? | Behavior Without Admin |
| :--- | :--- | :--- |
| **USB LCD (`0402:3922` SCSI Pass-Through)** | **Yes** | Physical SCSI device I/O is blocked by Windows; Mock/Simulator preview still works. |
| **Motherboard PWM Fan Control & CPU/SuperIO Sensors** | **Yes** | Fan Control gracefully degrades to **Read-Only / Unsupported** without errors; RAM telemetry still works via `GlobalMemoryStatusEx`. |
| **Windows ETW Live FPS Counter** | **Yes** | Falls back cleanly to RTSS Shared Memory (if running) or displays `--`. |
| **Task Scheduler Auto-Start (`HighestAvailable`)** | **Yes** | Toggle displays an error until elevated. |
| **Music (Windows SMTC + WASAPI Spectrum), Weather, Screen Cast, OpenRGB SDK, Wireless Devices** | **No** | Works normally in standard user mode. |

---

## Quick Start

1. Download the latest release ZIP from **GitHub Releases** and extract it to a permanent folder (e.g., `C:\Tools\WoofDisplayHub`).
2. Launch `WoofDisplayManager.exe`.
3. From **Home**:
   - Choose **Auto Display** (`Gaming Stats` in game → `Music` when playing audio → `Ambient Weather` when idle) or pick any manual mode (`Gaming Stats`, `Music`, `Ambient Weather`, `Screen Cast`).
   - Pick any of the **10 themes** under **Themes & Style**.
   - Monitor connected peripherals at a glance in **Device Batteries** or click **Show all** to open **Wireless Devices**.
   - Optionally configure **Fan Control** curves or **ARGB Lighting** (OpenRGB SDK).
4. Configure **Close Behavior** (*Settings → Startup & Close → When I press the X button*) to choose whether pressing `X` asks every time, minimizes to the System Tray, or exits cleanly.
5. Need to troubleshoot or start fresh? Use **Export diagnostic log** (sanitized, zero personal paths/secrets) or **Reset default settings** under *Settings → Display & Diagnostics*.

---

## Build & Test from Source

```bash
dotnet build WoofDisplayManager.sln -c Release
dotnet test tests/WoofDisplayManager.Tests/WoofDisplayManager.Tests.csproj -c Release --no-build
```

To publish a Windows x64 build:

```bash
dotnet publish src/WoofDisplayManager.App/WoofDisplayManager.App.csproj -c Release -r win-x64 --self-contained true
```

---

## Documentation

- [Hardware Compatibility](docs/HARDWARE_COMPATIBILITY.md) — Tested hardware vs. generic compatible hardware & known limitations.
- [Troubleshooting Guide](docs/TROUBLESHOOTING.md) — LCD detection, OpenRGB / Windows 11 Dynamic Lighting, fan controller diagnostics, and startup help.
- [Third-Party Notices](THIRD_PARTY_NOTICES.md) — Open-source dependencies and licenses.
- [Changelog](CHANGELOG.md) — Release history.

---

## License

Licensed under the **MIT License** — see [LICENSE](LICENSE).
