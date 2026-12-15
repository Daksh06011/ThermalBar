using System.Diagnostics;
using System.Security.Principal;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;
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
    private volatile bool _pendingReopen;
    private int _consecutiveMsrMisses;
    private DateTime _lastReopenUtc = DateTime.MinValue;

    private double? _cpuMin;
    private double? _cpuMax;
    private double? _gpuMin;
    private double? _gpuMax;
    private double? _cpuEma;
    private double? _gpuEma;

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

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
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

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            _pendingReopen = true;
    }

    private void TryReopenHardware()
    {
        if ((DateTime.UtcNow - _lastReopenUtc).TotalSeconds < 30)
            return;

        _lastReopenUtc = DateTime.UtcNow;
        _pendingReopen = false;
        _consecutiveMsrMisses = 0;
        _cpuEma = null;
        _gpuEma = null;

        try { _computer.Close(); } catch { }
        try { _computer.Open(); } catch { }
    }

    public TelemetrySnapshot Sample()
    {
        if (_disposed)
            return new TelemetrySnapshot { IsElevated = _isElevated };

        if (_pendingReopen)
            TryReopenHardware();

        string cpuName = "CPU";
        double? cpuTemp = null;
        double? cpuCoreAvg = null;
        double? cpuPackage = null;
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
                    double coreTempSum = 0;
                    int coreTempCount = 0;
                    bool isAmd = hw.Name.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
                                 hw.Name.Contains("Ryzen", StringComparison.OrdinalIgnoreCase);

                    foreach (var s in hw.Sensors)
                    {
                        if (!s.Value.HasValue || double.IsNaN(s.Value.Value) || double.IsInfinity(s.Value.Value))
                            continue;
                        double v = s.Value.Value;

                        switch (s.SensorType)
                        {
                            case SensorType.Temperature:
                                if (v is <= 5 or >= 120) break;

                                if (s.Name.Equals("Core Average", StringComparison.OrdinalIgnoreCase) ||
                                    s.Name.Equals("CCDs Average (Tdie)", StringComparison.OrdinalIgnoreCase) ||
                                    (isAmd && (s.Name.Equals("Core (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase) ||
                                               s.Name.Equals("CPU (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase))))
                                {
                                    cpuCoreAvg = v;
                                }
                                else if (s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase))
                                {
                                    cpuPackage = v;
                                }
                                else if (s.Name.Equals("Core Max", StringComparison.OrdinalIgnoreCase) ||
                                         s.Name.Equals("CCD1 (Tdie)", StringComparison.OrdinalIgnoreCase))
                                {
                                    cpuCoreMax = cpuCoreMax.HasValue ? Math.Max(cpuCoreMax.Value, v) : v;
                                }
                                else if ((s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                          s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)) &&
                                         !s.Name.Contains("Distance", StringComparison.OrdinalIgnoreCase) &&
                                         !s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase))
                                {
                                    coreTempSum += v;
                                    coreTempCount++;
                                    cpuCoreMax = cpuCoreMax.HasValue ? Math.Max(cpuCoreMax.Value, v) : v;
                                }
                                break;

                            case SensorType.Load:
                                if (s.Name.Equals("CPU Total", StringComparison.OrdinalIgnoreCase))
                                    cpuLoad = Math.Clamp(v, 0, 100);
                                break;

                            case SensorType.Power:
                                if ((s.Name.Equals("CPU Package", StringComparison.OrdinalIgnoreCase) ||
                                     s.Name.Equals("Package", StringComparison.OrdinalIgnoreCase)) &&
                                    v is > 0 and <= 350)
                                    cpuPower = v;
                                break;

                            case SensorType.Clock:
                                if ((s.Name.Contains("Core", StringComparison.OrdinalIgnoreCase) ||
                                     s.Name.Contains("Clock", StringComparison.OrdinalIgnoreCase)) &&
                                    !s.Name.Contains("Bus", StringComparison.OrdinalIgnoreCase) &&
                                    v is > 100 and < 8000)
                                {
                                    clockSum += v;
                                    clockCount++;
                                }
                                break;
                        }
                    }

                    // Prefer Core Average (or computed mean of cores) so transient 1-core turbo spikes in CPU Package don't skew readings
                    if (cpuCoreAvg.HasValue)
                    {
                        cpuTemp = cpuCoreAvg;
                        msrActive = true;
                        cpuSource = isAmd ? "AMD Tdie (MSR)" : "Core Average (MSR)";
                    }
                    else if (coreTempCount > 0)
                    {
                        cpuTemp = coreTempSum / coreTempCount;
                        msrActive = true;
                        cpuSource = "Core Average (MSR)";
                    }
                    else if (cpuPackage.HasValue)
                    {
                        cpuTemp = cpuPackage;
                        msrActive = true;
                        cpuSource = "CPU Package (MSR)";
                    }
                    else if (cpuCoreMax.HasValue)
                    {
                        cpuTemp = cpuCoreMax;
                        msrActive = true;
                        cpuSource = "Core Max (MSR)";
                    }

                    cpuCoreMax ??= cpuPackage;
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

            if (_isElevated && !msrActive)
            {
                if (++_consecutiveMsrMisses >= 5)
                    TryReopenHardware();
            }
            else
            {
                _consecutiveMsrMisses = 0;
            }

            var targetGpu = discreteGpu ?? integratedGpu;
            if (targetGpu != null)
            {
                gpuName = CleanGpuName(targetGpu.Name);

                foreach (var s in targetGpu.Sensors)
                {
                    if (!s.Value.HasValue || double.IsNaN(s.Value.Value) || double.IsInfinity(s.Value.Value))
                        continue;
                    double v = s.Value.Value;

                    switch (s.SensorType)
                    {
                        case SensorType.Temperature:
                            if (v is <= 5 or >= 130) break;
                            if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                s.Name.Equals("GPU Edge", StringComparison.OrdinalIgnoreCase))
                                gpuTemp = v;
                            else if (s.Name.Contains("Hot Spot", StringComparison.OrdinalIgnoreCase))
                                gpuHotSpot = v;
                            else if (!gpuTemp.HasValue && v < 120)
                                gpuTemp = v;
                            break;

                        case SensorType.Load:
                            if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) ||
                                (!gpuLoad.HasValue && s.Name.Contains("D3D 3D", StringComparison.OrdinalIgnoreCase)))
                                gpuLoad = Math.Clamp(v, 0, 100);
                            break;

                        case SensorType.Power:
                            if ((s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) ||
                                 s.Name.Contains("GPU Power", StringComparison.OrdinalIgnoreCase)) &&
                                v is >= 0 and <= 250)
                                gpuPower = v;
                            break;

                        case SensorType.Clock:
                            if (s.Name.Equals("GPU Core", StringComparison.OrdinalIgnoreCase) && v is >= 0 and < 10000)
                                gpuClock = v;
                            else if (s.Name.Equals("GPU Memory", StringComparison.OrdinalIgnoreCase) && v is >= 0 and < 15000)
                                gpuMemClock = v;
                            break;

                        case SensorType.SmallData:
                            if (s.Name.Contains("GPU Memory Used", StringComparison.OrdinalIgnoreCase) && v >= 0)
                                gpuVramUsed = v;
                            else if (s.Name.Contains("GPU Memory Total", StringComparison.OrdinalIgnoreCase) && v > 0)
                                gpuVramTotal = v;
                            break;
                    }
                }

                if (!gpuTemp.HasValue && discreteGpu != null)
                {
                    gpuSleeping = true;
                    _gpuEma = null;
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

        cpuTemp = SmoothTemp(ref _cpuEma, cpuTemp, alpha: 0.45);
        gpuTemp = SmoothTemp(ref _gpuEma, gpuTemp, alpha: 0.50);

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

    private static double? SmoothTemp(ref double? ema, double? raw, double alpha)
    {
        if (!raw.HasValue)
        {
            ema = null;
            return null;
        }

        if (!ema.HasValue || Math.Abs(raw.Value - ema.Value) > 25.0)
            ema = raw.Value;
        else
            ema = ema.Value + alpha * (raw.Value - ema.Value);

        return ema;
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
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        foreach (var (c, _) in _tzCounters)
        {
            try { c.Dispose(); } catch { }
        }
        try { _cpuLoadCounter?.Dispose(); } catch { }
        try { _computer.Close(); } catch { }
    }
}
