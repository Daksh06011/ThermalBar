using System.Diagnostics;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using ThermalBar.Models;

namespace ThermalBar.Services;

public sealed class HardwareMonitorService : IDisposable
{
    private readonly Computer _computer;
    private readonly bool _isElevated;
    private readonly List<(PerformanceCounter counter, bool highPrecision)> _tzCounters = new();
    private readonly PerformanceCounter? _cpuLoadCounter;
    private readonly BatteryMonitorService _batteryMonitor = new();
    private bool _disposed;

    private double? _cpuMin;
    private double? _cpuMax;
    private double? _gpuMin;
    private double? _gpuMax;
    private double? _lastKnownGpuTemp;

    public const int HistoryCapacity = 60;
    public List<double> CpuHistory { get; } = new(HistoryCapacity);
    public List<double> GpuHistory { get; } = new(HistoryCapacity);

    public bool IsElevated => _isElevated;

    public HardwareMonitorService()
    {
        using var identity = WindowsIdentity.GetCurrent();
        _isElevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);

        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = false,
            IsMotherboardEnabled = false,
            IsControllerEnabled = false,
            IsNetworkEnabled = false,
            IsStorageEnabled = false
        };

        try { _computer.Open(); } catch { }

        InitThermalZoneCounters();

        try
        {
            _cpuLoadCounter = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total", true);
            _cpuLoadCounter.NextValue();
        }
        catch
        {
            try
            {
                _cpuLoadCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                _cpuLoadCounter.NextValue();
            }
            catch { }
        }
    }

    private void InitThermalZoneCounters()
    {
        try
        {
            var cat = new PerformanceCounterCategory("Thermal Zone Information");
            foreach (var inst in cat.GetInstanceNames())
            {
                try
                {
                    if (cat.CounterExists("High Precision Temperature"))
                    {
                        var pc = new PerformanceCounter("Thermal Zone Information", "High Precision Temperature", inst, true);
                        _ = pc.NextValue();
                        _tzCounters.Add((pc, true));
                    }
                    else if (cat.CounterExists("Temperature"))
                    {
                        var pc = new PerformanceCounter("Thermal Zone Information", "Temperature", inst, true);
                        _ = pc.NextValue();
                        _tzCounters.Add((pc, false));
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    public TelemetrySnapshot Sample()
    {
        if (_disposed)
            return new TelemetrySnapshot { IsElevated = _isElevated };

        string cpuName = "CPU";
        double? cpuTemp = null;
        double? cpuCoreMax = null;
        double? cpuLoad = null;
        double? cpuPower = null;
        double? cpuClock = null;
        string cpuSource = "ACPI Thermal Zone";
        bool msrActive = false;

        string gpuName = "GPU";
        double? gpuTemp = null;
        double? gpuHotSpot = null;
        double? gpuLoad = null;
        double? gpuPower = null;
        double? gpuClock = null;
        double? gpuMemClock = null;
        double? gpuVramUsed = null;
        double? gpuVramTotal = null;
        bool gpuSleeping = false;

        try
        {
            IHardware? discreteGpu = null;
            IHardware? integratedGpu = null;

            foreach (var hw in _computer.Hardware)
            {
                try { hw.Update(); } catch { continue; }

                if (hw.HardwareType == HardwareType.Cpu)
                {
                    cpuName = CleanCpuName(hw.Name);
                    double clockSum = 0;
                    int clockCount = 0;

                    foreach (var s in hw.Sensors)
                    {
                        if (!s.Value.HasValue) continue;
                        double v = s.Value.Value;

                        switch (s.SensorType)
                        {
                            case SensorType.Temperature:
                                if (s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase) ||
                                    s.Name.Equals("Core (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase) ||
                                    s.Name.Equals("CPU (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase))
                                {
                                    cpuTemp = v;
                                    msrActive = true;
                                    cpuSource = s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                                        ? "AMD Tctl/Tdie (MSR)"
                                        : "CPU Package (MSR)";
                                }
                                else if (s.Name.Equals("Core Max", StringComparison.OrdinalIgnoreCase) ||
                                         s.Name.Equals("CCD1 (Tdie)", StringComparison.OrdinalIgnoreCase) ||
                                         s.Name.Equals("CCDs Average (Tdie)", StringComparison.OrdinalIgnoreCase))
                                {
                                    cpuCoreMax = cpuCoreMax.HasValue ? Math.Max(cpuCoreMax.Value, v) : v;
                                }
                                else if (cpuTemp == null &&
                                         (s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                          s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase) ||
                                          s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)) &&
                                         !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase))
                                {
                                    cpuCoreMax = cpuCoreMax.HasValue ? Math.Max(cpuCoreMax.Value, v) : v;
                                }
                                break;

                            case SensorType.Load:
                                if (s.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase))
                                    cpuLoad = v;
                                break;

                            case SensorType.Power:
                                if ((s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase) ||
                                     s.Name.Equals("Package", StringComparison.OrdinalIgnoreCase)) && v > 0)
                                    cpuPower = v;
                                break;

                            case SensorType.Clock:
                                if ((s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                     s.Name.Contains("Clock", StringComparison.OrdinalIgnoreCase)) && v > 100)
                                {
                                    clockSum += v;
                                    clockCount++;
                                }
                                break;
                        }
                    }

                    if (!cpuTemp.HasValue && cpuCoreMax.HasValue)
                    {
                        cpuTemp = cpuCoreMax;
                        msrActive = true;
                        cpuSource = "CPU Core Max (MSR)";
                    }
                    if (clockCount > 0)
                        cpuClock = clockSum / clockCount;
                }
                else if (hw.HardwareType == HardwareType.GpuNvidia || hw.HardwareType == HardwareType.GpuAmd)
                {
                    discreteGpu = hw;
                }
                else if (hw.HardwareType == HardwareType.GpuIntel)
                {
                    integratedGpu = hw;
                }
            }

            var targetGpu = discreteGpu ?? integratedGpu;
            if (targetGpu != null)
            {
                gpuName = CleanGpuName(targetGpu.Name);

                foreach (var s in targetGpu.Sensors)
                {
                    if (!s.Value.HasValue) continue;
                    double v = s.Value.Value;

                    switch (s.SensorType)
                    {
                        case SensorType.Temperature:
                            if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                s.Name.Equals("GPU Edge", StringComparison.OrdinalIgnoreCase))
                                gpuTemp = v;
                            else if (s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                                gpuHotSpot = v;
                            else if (!gpuTemp.HasValue)
                                gpuTemp = v;
                            break;

                        case SensorType.Load:
                            if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                (!gpuLoad.HasValue && s.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase)))
                                gpuLoad = v;
                            break;

                        case SensorType.Power:
                            if (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                s.Name.Contains("GPU Power", StringComparison.OrdinalIgnoreCase))
                                gpuPower = v;
                            break;

                        case SensorType.Clock:
                            if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase))
                                gpuClock = v;
                            else if (s.Name.Equals("GPU Memory", StringComparison.OrdinalIgnoreCase))
                                gpuMemClock = v;
                            break;

                        case SensorType.SmallData:
                            if (s.Name.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase))
                                gpuVramUsed = v;
                            else if (s.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase))
                                gpuVramTotal = v;
                            break;
                    }
                }

                if (!gpuTemp.HasValue && discreteGpu != null)
                {
                    gpuSleeping = true;
                    gpuTemp = _lastKnownGpuTemp;
                }
                else if (gpuTemp.HasValue)
                {
                    _lastKnownGpuTemp = gpuTemp;
                }
            }
        }
        catch { }

        // Unprivileged fallback for CPU temperature via Windows ACPI PECI thermal zone counter
        if (!cpuTemp.HasValue)
        {
            cpuTemp = ReadThermalZoneCelsius();
            cpuSource = cpuTemp.HasValue ? "ACPI PECI Zone" : "Unavailable";
        }

        if (!cpuLoad.HasValue && _cpuLoadCounter != null)
        {
            try { cpuLoad = Math.Clamp(_cpuLoadCounter.NextValue(), 0, 100); } catch { }
        }

        if (cpuTemp.HasValue)
        {
            _cpuMin = _cpuMin.HasValue ? Math.Min(_cpuMin.Value, cpuTemp.Value) : cpuTemp.Value;
            _cpuMax = _cpuMax.HasValue ? Math.Max(_cpuMax.Value, cpuTemp.Value) : cpuTemp.Value;
            PushHistory(CpuHistory, cpuTemp.Value);
        }

        if (gpuTemp.HasValue)
        {
            _gpuMin = _gpuMin.HasValue ? Math.Min(_gpuMin.Value, gpuTemp.Value) : gpuTemp.Value;
            _gpuMax = _gpuMax.HasValue ? Math.Max(_gpuMax.Value, gpuTemp.Value) : gpuTemp.Value;
            PushHistory(GpuHistory, gpuTemp.Value);
        }

        var (lapPct, lapPlug, lapChg, lapRem, wireless) = _batteryMonitor.Sample();

        return new TelemetrySnapshot
        {
            Timestamp = DateTime.Now,
            CpuName = cpuName,
            CpuTempC = cpuTemp,
            CpuCoreMaxTempC = cpuCoreMax,
            CpuTempSource = cpuSource,
            CpuPreciseMsrActive = msrActive,
            CpuLoadPct = cpuLoad,
            CpuPowerW = cpuPower,
            CpuClockMhz = cpuClock,
            GpuName = gpuName,
            GpuTempC = gpuTemp,
            GpuHotSpotTempC = gpuHotSpot,
            GpuLoadPct = gpuLoad,
            GpuPowerW = gpuPower,
            GpuClockMhz = gpuClock,
            GpuMemClockMhz = gpuMemClock,
            GpuVramUsedMb = gpuVramUsed,
            GpuVramTotalMb = gpuVramTotal,
            GpuSleeping = gpuSleeping,
            LaptopBatteryPct = lapPct,
            LaptopPluggedIn = lapPlug,
            LaptopCharging = lapChg,
            LaptopRemainingMin = lapRem,
            WirelessDevices = wireless,
            CpuMinC = _cpuMin,
            CpuMaxC = _cpuMax,
            GpuMinC = _gpuMin,
            GpuMaxC = _gpuMax,
            IsElevated = _isElevated
        };
    }

    public void ResetMinMax()
    {
        _cpuMin = null;
        _cpuMax = null;
        _gpuMin = null;
        _gpuMax = null;
    }

    public void RefreshWirelessDevices() => _batteryMonitor.InvalidateCache();

    private double? ReadThermalZoneCelsius()
    {
        double? maxTemp = null;
        foreach (var (counter, highPrecision) in _tzCounters)
        {
            try
            {
                float raw = counter.NextValue();
                double c = highPrecision ? (raw / 10.0 - 273.15) : (raw - 273.15);
                if (c is > 5 and < 125)
                    maxTemp = maxTemp.HasValue ? Math.Max(maxTemp.Value, c) : c;
            }
            catch { }
        }
        return maxTemp;
    }

    private static void PushHistory(List<double> list, double val)
    {
        if (list.Count >= HistoryCapacity)
            list.RemoveAt(0);
        list.Add(val);
    }

    private static string CleanCpuName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "CPU";
        var cleaned = raw.Replace("13th Gen ", "").Replace("12th Gen ", "").Replace("14th Gen ", "")
                         .Replace("Intel(R) ", "").Replace("Core(TM) ", "Core ").Trim();
        int procIdx = cleaned.IndexOf("-Core Processor", StringComparison.OrdinalIgnoreCase);
        if (procIdx > 0)
        {
            int sp = cleaned.LastIndexOf(' ', procIdx);
            if (sp > 4) cleaned = cleaned[..sp];
        }
        return cleaned.Replace(" with Radeon Graphics", "", StringComparison.OrdinalIgnoreCase).Trim();
    }

    private static string CleanGpuName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "GPU";
        return raw.Replace("NVIDIA GeForce ", "").Replace("AMD Radeon ", "Radeon ")
                  .Replace("Intel(R) ", "Intel ").Trim();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var (c, _) in _tzCounters)
        {
            try { c.Dispose(); } catch { }
        }
        try { _cpuLoadCounter?.Dispose(); } catch { }
        try { _computer.Close(); } catch { }
    }
}
