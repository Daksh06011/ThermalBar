using System.IO;
using System.Text.Json;

namespace ThermalBar.Models;

public enum TaskbarStyleMode
{
    TwoLineNative = 0,
    CompactInline = 1,
    ProMetrics = 2
}

public enum BatteryDisplayMode
{
    AutoWirelessOrLaptop = 0,
    WirelessOnly = 1,
    Off = 2
}

public enum WirelessDeviceKind
{
    Generic = 0,
    Mouse = 1,
    Audio = 2,
    Controller = 3,
    Keyboard = 4
}

public sealed class WirelessBatteryDevice
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int BatteryPercent { get; init; }
    public bool IsConnected { get; init; }
    public bool IsCharging { get; init; }
    public string Source { get; init; } = "Bluetooth";
    public WirelessDeviceKind Kind { get; init; } = WirelessDeviceKind.Generic;
}

public sealed class AppSettings
{
    public TaskbarStyleMode StyleMode { get; set; } = TaskbarStyleMode.TwoLineNative;
    public BatteryDisplayMode BatteryMode { get; set; } = BatteryDisplayMode.WirelessOnly;
    public bool ReplaceBatteryHub { get; set; } = true;
    public bool UseFahrenheit { get; set; } = false;
    public int RefreshMs { get; set; } = 1000;
    public bool ShowTrayIcon { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool ShowPillBackground { get; set; } = true;
    public int WarningTempC { get; set; } = 85;
    public int CriticalTempC { get; set; } = 92;
    public int RightOffsetPx { get; set; } = 4;
    public double WidgetScale { get; set; } = 1.0;
    public bool UseCustomPosition { get; set; } = false;
    public double CustomXRatio { get; set; } = 0.72;

    private static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThermalBar", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath)!;
            Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch { }
    }
}

public sealed class TelemetrySnapshot
{
    public DateTime Timestamp { get; init; } = DateTime.Now;

    public string CpuName { get; init; } = "CPU";
    public double? CpuTempC { get; init; }
    public double? CpuCoreMaxTempC { get; init; }
    public string CpuTempSource { get; init; } = "Unavailable";
    public bool CpuPreciseMsrActive { get; init; }
    public double? CpuLoadPct { get; init; }
    public double? CpuPowerW { get; init; }
    public double? CpuClockMhz { get; init; }

    public string GpuName { get; init; } = "GPU";
    public double? GpuTempC { get; init; }
    public double? GpuHotSpotTempC { get; init; }
    public double? GpuLoadPct { get; init; }
    public double? GpuPowerW { get; init; }
    public double? GpuClockMhz { get; init; }
    public double? GpuMemClockMhz { get; init; }
    public double? GpuVramUsedMb { get; init; }
    public double? GpuVramTotalMb { get; init; }
    public bool GpuSleeping { get; init; }

    public int? LaptopBatteryPct { get; init; }
    public bool LaptopPluggedIn { get; init; }
    public bool LaptopCharging { get; init; }
    public int? LaptopRemainingMin { get; init; }
    public List<WirelessBatteryDevice> WirelessDevices { get; init; } = new();

    public double? CpuMinC { get; set; }
    public double? CpuMaxC { get; set; }
    public double? GpuMinC { get; set; }
    public double? GpuMaxC { get; set; }

    public bool IsElevated { get; init; }
}
