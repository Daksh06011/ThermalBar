# ThermalBar

Lightweight, native-looking Windows 11 taskbar monitor combining live **CPU & GPU temperatures**, **GPU/CPU load & power telemetry**, and **Wireless/Bluetooth + Laptop Battery Hub** inside one frosted glass pill.

![Taskbar Layouts Preview](docs/unified_preview_sheet.png)

## Features

- **Native Windows 11 Taskbar Integration:** Renders cleanly inside `Shell_TrayWnd` (`WS_CHILD | WS_EX_LAYERED`, `PerMonitorV2` DPI aware) with hardware-crisp WPF DirectWrite typography, snapped vector glyphs, frosted glass styling, automatic Light/Dark theme adaptation, zero overlap with tray widgets, and automatic hide in fullscreen apps/games.
- **3 Taskbar Layouts:**
  - **2-Line Native** — Matches the Windows 11 taskbar clock cadence with micro thermal indicators, tabular numerals, and color-coded gauge bars (`Cool`, `Warm`, `Hot`, `Critical`).
  - **Compact Single-Line** — Ultra-slim pill (`CPU | GPU` + dynamic wireless device).
  - **Pro Metrics** — Includes live load %, watts, and active wireless device name.
- **Zero-UAC Sensor Engine + Optional MSR Boost:**
  - **GPU:** Core temperature, hotspot, load %, wattage, clocks, and VRAM usage via `LibreHardwareMonitorLib` (NVML/ADL/Intel) with Optimus sleep detection.
  - **CPU:** Live temperature via `LibreHardwareMonitorLib` (Package/Core MSR when elevated) with automatic unprivileged Windows `Thermal Zone Information` (`High Precision Temperature`) fallback + CPU load %.
- **Dynamic Wireless & Laptop Battery Hub:**
  - **Dynamic Mode (Default):** Shows `[ CPU | GPU ]` when no wireless device is connected, and dynamically expands in the exact same glass theme (`[ CPU | GPU | MOUSE 97% ]`) the instant a Bluetooth/wireless peripheral connects (via `WM_DEVICECHANGE` + fast Win32 `SetupAPI` polling). Also switchable to `Always Show` or `Temp Only`.
  - Optional [`HeadsetControl`](https://github.com/Sapd/HeadsetControl) (`headsetcontrol.exe -b -o json`) auto-detection for 2.4 GHz USB wireless gaming headsets/peripherals, plus laptop battery telemetry inside the flyout and automatic cleanup of duplicate standalone BatteryHub widgets.
- **Fluent Flyout Dashboard & Dark Context Menu:**
  - Left-click opens a rounded dashboard with **60-second live sparklines**, Min/Peak session tracking, connected/paired wireless device list, `°C`/`°F` toggle, refresh rate (`0.5s`/`1.0s`/`2.0s`), and Windows Auto-Start.

![Live Dashboard Flyout](docs/thermalbar_v4_flyout.png)

## Download & Install

Download the latest release from **[GitHub Releases](https://github.com/Daksh06011/ThermalBar/releases/latest)**:

- **`ThermalBar-Setup-v1.3.1-win-x64.exe`** — Universal Windows 10/11 installer:
  - Scans and automatically installs any missing prerequisite (`.NET 10 Desktop Runtime`, `VC++ x64 Runtime`, `PawnIO` CPU sensor driver, and `HeadsetControl` wireless audio support) via `winget` or direct official Microsoft / GitHub downloads.
  - Installs to `%LOCALAPPDATA%\Programs\ThermalBar`, sets up Start Menu / Auto-Start / Windows Apps uninstaller, and replaces duplicate standalone `BatteryHub` widgets cleanly.
- **`ThermalBar-Portable-v1.3.1-win-x64.zip`** — Standalone single-file executable.
- **Live Resize & Move:** Adjust taskbar widget scale (`75%–140%`) and horizontal position cleanly via Settings sliders or direct drag-to-move along the taskbar.

## Universal Hardware & OS Support

- **Operating Systems:** Windows 11 & Windows 10 (x64)
- **CPUs:** Intel Core (Package/Core MSR + ACPI PECI fallback) & AMD Ryzen (`Tctl/Tdie` / `CCD` MSR)
- **GPUs:** NVIDIA GeForce (NVML + Optimus sleep state), AMD Radeon, and Intel Integrated / Arc
- **Wireless Batteries:** Bluetooth Classic/LE mice, headsets, earbuds, and controllers (`SetupAPI`) + 2.4 GHz wireless dongles (`HeadsetControl`)

## Build from Source

```powershell
dotnet build ThermalBar.csproj -c Release
```

Run:

```powershell
.\bin\Release\net10.0-windows\ThermalBar.exe
```

## Configuration

Settings are saved per user to `%LOCALAPPDATA%\ThermalBar\settings.json`.

## License

[MIT](LICENSE)
