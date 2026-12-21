# Third-Party Notices

**WOOF Display Hub** is licensed under the MIT License (see [LICENSE](LICENSE)).  
This application incorporates or depends on the following open-source libraries, services, and system components. Their respective licenses and copyright notices remain in full effect.

---

## Runtime & UI NuGet Dependencies

| Package | Version | License | Upstream Project |
| :--- | :--- | :--- | :--- |
| **WPF-UI** | `4.2.0` | MIT | https://github.com/lepoco/wpfui |
| **CommunityToolkit.Mvvm** | `8.4.0` | MIT | https://github.com/CommunityToolkit/dotnet |
| **Hardcodet.NotifyIcon.Wpf** | `2.0.1` | MIT | https://github.com/hardcodet/wpf-notifyicon |
| **SkiaSharp** | `3.119.0` | MIT | https://github.com/mono/SkiaSharp |
| **LibreHardwareMonitorLib** | `0.9.6` | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| **Microsoft.Diagnostics.Tracing.TraceEvent** | `3.1.22` | MIT | https://github.com/microsoft/perfview |
| **NAudio.Wasapi** | `2.2.1` | MIT | https://github.com/naudio/NAudio |
| **System.Management** | `10.0.2` | MIT | https://github.com/dotnet/runtime |

### Mozilla Public License 2.0 Notice (`LibreHardwareMonitorLib`)
`LibreHardwareMonitorLib` is licensed under the **Mozilla Public License, v. 2.0**. You can obtain a copy of the MPL-2.0 license at https://mozilla.org/MPL/2.0/ and the corresponding source code at https://github.com/LibreHardwareMonitor/LibreHardwareMonitor. WOOF Display Hub consumes `LibreHardwareMonitorLib` as an unmodified NuGet package.

---

## Test Dependencies (Development / CI Only)

| Package | Version | License | Upstream Project |
| :--- | :--- | :--- | :--- |
| **Microsoft.NET.Test.Sdk** | `17.13.0` | MIT | https://github.com/microsoft/vstest |
| **xUnit** | `2.9.3` | Apache-2.0 | https://github.com/xunit/xunit |
| **xunit.runner.visualstudio** | `2.8.2` | Apache-2.0 | https://github.com/xunit/xunit |
| **SkiaSharp.NativeAssets.Linux.NoDependencies** | `3.119.0` | MIT | https://github.com/mono/SkiaSharp |

---

## External APIs & Protocols

- **Open-Meteo Weather & Geocoding API** (https://open-meteo.com/): Weather data used by *Ambient Weather* mode is provided under CC BY 4.0 for non-commercial use. No API key or account is required.
- **OpenRGB SDK Protocol** (https://openrgb.org/): Communicates locally over TCP (`127.0.0.1:6742`) with a user-installed OpenRGB instance. OpenRGB is not bundled in this repository.

---

## Typography & Graphic Assets

- All 12 themes in **WOOF Visual Theme Engine 2.0** use **100% original procedural SkiaSharp vector artwork** and standard Windows system fonts (`Segoe UI`, `Georgia`, `Consolas`, `Impact`, `Trebuchet MS`).
- No third-party copyrighted logos, trademarks, or commercial font files are included in this repository.
