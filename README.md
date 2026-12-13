# ThermalBar

Lightweight, native-looking Windows 11 taskbar monitor combining live **CPU & GPU temperatures**, **GPU/CPU load & power telemetry**, and **Wireless/Bluetooth + Laptop Battery Hub** inside one frosted glass pill.

![Taskbar Layouts Preview](docs/unified_preview_sheet.png)

## Features

- **Native Windows 11 Taskbar Integration:** Renders cleanly inside `Shell_TrayWnd` (`WS_CHILD | WS_EX_LAYERED`, `PerMonitorV2` DPI aware) with frosted glass styling, automatic Light/Dark theme adaptation, zero overlap with tray widgets, and automatic hide in fullscreen apps/games.
- **3 Taskbar Layouts:**
  - **2-Line Native** — Matches the Windows 11 taskbar clock cadence with micro icons, tabular readings, and color-coded gauge bars (`Cool`, `Warm`, `Hot`, `Critical`).
  - **Compact Single-Line** — Ultra-slim pill (`CPU | GPU | BAT/BT`).
  - **Pro Metrics** — Includes live load %, watts, and active wireless device name.
- **Zero-UAC Sensor Engine + Optional MSR Boost:**
  - **GPU:** Core temperature, hotspot, load %, wattage, clocks, and VRAM usage via `LibreHardwareMonitorLib` (NVML/ADL/Intel) with Optimus sleep detection.
  - **CPU:** Live temperature via `LibreHardwareMonitorLib` (Package/Core MSR when elevated) with automatic unprivileged Windows `Thermal Zone Information` (`High Precision Temperature`) fallback + CPU load %.
- **Integrated Wireless & Laptop Battery Hub:**
  - Fast Win32 `SetupAPI` discovery (`DEVPKEY_Device_BatteryPercentage` & connection state) for Bluetooth Classic/LE mice, headsets, earbuds, and controllers.
  - Optional [`HeadsetControl`](https://github.com/Sapd/HeadsetControl) (`headsetcontrol.exe -b -o json`) auto-detection for 2.4 GHz USB wireless gaming headsets/peripherals.
  - Smart taskbar priority (`Connected Wireless → Laptop Battery fallback`), plus optional automatic replacement of standalone BatteryHub taskbar clutter.
- **Fluent Flyout Dashboard & Dark Context Menu:**
  - Left-click opens a rounded dashboard with **60-second live sparklines**, Min/Peak session tracking, connected/paired wireless device list, `°C`/`°F` toggle, refresh rate (`0.5s`/`1.0s`/`2.0s`), and Windows Auto-Start.

![Live Dashboard Flyout](docs/thermalbar_v4_flyout.png)

## Requirements

- Windows 11 (x64)
- [.NET 10 Desktop Runtime / SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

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
