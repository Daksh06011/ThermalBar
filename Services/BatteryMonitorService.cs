using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using ThermalBar.Models;

namespace ThermalBar.Services;

public sealed class BatteryMonitorService
{
    private const uint DIGCF_PRESENT = 0x02;
    private const uint DIGCF_ALLCLASSES = 0x04;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public uint cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    private static readonly DEVPROPKEY DEVPKEY_Device_FriendlyName = new()
    {
        fmtid = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),
        pid = 14
    };
    private static readonly DEVPROPKEY DEVPKEY_NAME = new()
    {
        fmtid = new Guid("B725F130-47EF-101A-A5F1-02608C9EEBAC"),
        pid = 10
    };
    private static readonly DEVPROPKEY DEVPKEY_Device_InstanceId = new()
    {
        fmtid = new Guid("78C34FC8-104A-4ACA-9EA4-524D52996E57"),
        pid = 256
    };
    private static readonly DEVPROPKEY DEVPKEY_Device_BatteryPercentage = new()
    {
        fmtid = new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"),
        pid = 2
    };
    private static readonly DEVPROPKEY DEVPKEY_Device_IsConnected = new()
    {
        fmtid = new Guid("83DA6326-97A6-4088-9453-A1923F573B29"),
        pid = 15
    };
    private static readonly DEVPROPKEY DEVPKEY_Device_DevNodeStatus = new()
    {
        fmtid = new Guid("4340A6C5-93FA-4706-972C-7B648008A5A7"),
        pid = 2
    };
    private static readonly DEVPROPKEY DEVPKEY_Device_ContainerId = new()
    {
        fmtid = new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),
        pid = 2
    };

    private const uint DN_STARTED = 0x00000008;

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr SetupDiGetClassDevs(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool SetupDiGetDeviceProperty(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey,
        out uint propertyType,
        byte[]? propertyBuffer,
        int propertyBufferSize,
        out int requiredSize,
        uint flags);

    private DateTime _lastScanUtc = DateTime.MinValue;
    private List<WirelessBatteryDevice> _cachedWireless = new();
    private readonly string? _headsetControlPath;

    public BatteryMonitorService()
    {
        _headsetControlPath = FindHeadsetControl();
    }

    public void InvalidateCache() => _lastScanUtc = DateTime.MinValue;

    public (int? pct, bool pluggedIn, bool charging, int? remainingMin, List<WirelessBatteryDevice> wireless) Sample(bool forceRefresh = false)
    {
        var ps = SystemInformation.PowerStatus;
        int? laptopPct = ps.BatteryChargeStatus.HasFlag(BatteryChargeStatus.NoSystemBattery) || ps.BatteryLifePercent > 1.0f
            ? null
            : (int)Math.Round(Math.Clamp(ps.BatteryLifePercent * 100f, 0f, 100f));
        bool pluggedIn = ps.PowerLineStatus == PowerLineStatus.Online;
        bool charging = ps.BatteryChargeStatus.HasFlag(BatteryChargeStatus.Charging);
        int? remMin = ps.BatteryLifeRemaining > 0 ? ps.BatteryLifeRemaining / 60 : null;

        if (forceRefresh || (DateTime.UtcNow - _lastScanUtc).TotalSeconds >= 2.0)
        {
            _lastScanUtc = DateTime.UtcNow;
            _cachedWireless = ScanWirelessDevices();
        }

        return (laptopPct, pluggedIn, charging, remMin, _cachedWireless);
    }

    private List<WirelessBatteryDevice> ScanWirelessDevices()
    {
        var results = new List<WirelessBatteryDevice>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (var d in QueryPnpBatteryDevices())
            {
                if (seenNames.Add(d.Name))
                    results.Add(d);
            }
        }
        catch { }

        if (_headsetControlPath != null)
        {
            try
            {
                foreach (var d in QueryHeadsetControl(_headsetControlPath))
                {
                    if (seenNames.Add(d.Name))
                        results.Add(d);
                }
            }
            catch { }
        }

        // Connected devices first, then highest/most recent cleanly
        results.Sort((a, b) =>
        {
            int cmp = b.IsConnected.CompareTo(a.IsConnected);
            if (cmp != 0) return cmp;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return results;
    }

    private sealed record PnpBatteryCandidate(
        string InstanceId,
        string CleanName,
        string RawName,
        int BatteryPct,
        bool? IsConnProp,
        uint? NodeStatus,
        Guid ContainerId,
        string? BtMac);

    private static List<WirelessBatteryDevice> QueryPnpBatteryDevices()
    {
        var list = new List<WirelessBatteryDevice>();
        IntPtr devInfo = SetupDiGetClassDevs(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES | DIGCF_PRESENT);
        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
            return list;

        var connectedContainers = new HashSet<Guid>();
        var connectedMacs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<PnpBatteryCandidate>();

        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInfo(devInfo, i, ref data); i++)
            {
                string? instanceId = ReadStringProp(devInfo, ref data, DEVPKEY_Device_InstanceId);
                bool? isConnProp = ReadBoolProp(devInfo, ref data, DEVPKEY_Device_IsConnected);
                Guid containerId = ReadGuidProp(devInfo, ref data, DEVPKEY_Device_ContainerId);
                string? mac = ExtractBluetoothMac(instanceId);

                // Windows 11 places BatteryPercentage on child HFP Hands-Free AG nodes whose own
                // IsConnected may stay False while the parent Bluetooth radio node or AudioEndpoint
                // sharing the same ContainerId / BT MAC reports IsConnected = True.
                if (isConnProp == true && instanceId != null &&
                    (instanceId.StartsWith("BTH", StringComparison.OrdinalIgnoreCase) ||
                     instanceId.StartsWith(@"SWD\MMDEVAPI", StringComparison.OrdinalIgnoreCase)))
                {
                    if (containerId != Guid.Empty)
                        connectedContainers.Add(containerId);
                    if (mac != null)
                        connectedMacs.Add(mac);
                }

                int? bat = ReadIntProp(devInfo, ref data, DEVPKEY_Device_BatteryPercentage);
                if (!bat.HasValue || bat.Value < 0 || bat.Value > 100)
                    continue;

                string inst = instanceId ?? $"dev-{i}";
                // Ignore Microsoft ACPI laptop internal battery nodes if any surface this key
                if (inst.StartsWith(@"ACPI\PNP0C0A", StringComparison.OrdinalIgnoreCase))
                    continue;

                string rawName = ReadStringProp(devInfo, ref data, DEVPKEY_Device_FriendlyName)
                              ?? ReadStringProp(devInfo, ref data, DEVPKEY_NAME)
                              ?? inst;
                string cleanName = CleanDeviceName(rawName);
                uint? nodeStatus = ReadUIntProp(devInfo, ref data, DEVPKEY_Device_DevNodeStatus);

                candidates.Add(new PnpBatteryCandidate(
                    inst, cleanName, rawName, bat.Value, isConnProp, nodeStatus, containerId, mac));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfo);
        }

        foreach (var c in candidates)
        {
            bool isConnected = c.IsConnProp == true
                || (c.ContainerId != Guid.Empty && connectedContainers.Contains(c.ContainerId))
                || (c.BtMac != null && connectedMacs.Contains(c.BtMac))
                || (!c.IsConnProp.HasValue && c.InstanceId.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase) && c.NodeStatus.HasValue && (c.NodeStatus.Value & DN_STARTED) != 0);

            list.Add(new WirelessBatteryDevice
            {
                Id = c.InstanceId,
                Name = c.CleanName,
                BatteryPercent = c.BatteryPct,
                IsConnected = isConnected,
                Source = c.InstanceId.Contains("BTHLE", StringComparison.OrdinalIgnoreCase) ? "Bluetooth LE" : "Bluetooth",
                Kind = InferDeviceKind(c.RawName, c.InstanceId)
            });
        }

        // Ensure connected entries win deduplication over offline duplicates with the same CleanName
        list.Sort((a, b) => b.IsConnected.CompareTo(a.IsConnected));
        return list;
    }

    private static string? ExtractBluetoothMac(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return null;
        int idx = instanceId.IndexOf("DEV_", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0 && idx + 16 <= instanceId.Length)
        {
            string candidate = instanceId.Substring(idx + 4, 12);
            if (IsHex12(candidate)) return candidate;
        }
        int amp = instanceId.IndexOf("0&", StringComparison.Ordinal);
        if (amp >= 0 && amp + 14 <= instanceId.Length)
        {
            string candidate = instanceId.Substring(amp + 2, 12);
            if (IsHex12(candidate)) return candidate;
        }
        return null;
    }

    private static bool IsHex12(string s)
    {
        if (s.Length != 12) return false;
        foreach (char ch in s)
        {
            if (!((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f') || (ch >= 'A' && ch <= 'F')))
                return false;
        }
        return true;
    }

    private static List<WirelessBatteryDevice> QueryHeadsetControl(string exePath)
    {
        var list = new List<WirelessBatteryDevice>();
        var psi = new ProcessStartInfo(exePath, "-b -o json")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var p = Process.Start(psi);
        if (p == null) return list;

        string json = p.StandardOutput.ReadToEnd();
        p.WaitForExit(1500);
        if (string.IsNullOrWhiteSpace(json)) return list;

        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("devices", out var devs) || devs.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var dev in devs.EnumerateArray())
        {
            string name = dev.TryGetProperty("device", out var dn) ? dn.GetString() ?? "Wireless Audio" : "Wireless Audio";
            if (!dev.TryGetProperty("battery", out var batObj)) continue;

            string status = batObj.TryGetProperty("status", out var st) ? st.GetString() ?? "" : "";
            int level = batObj.TryGetProperty("level", out var lv) && lv.TryGetInt32(out int lval) ? lval : -1;
            if (level < 0 || level > 100 || status.Equals("BATTERY_UNAVAILABLE", StringComparison.OrdinalIgnoreCase))
                continue;

            bool charging = status.Equals("BATTERY_CHARGING", StringComparison.OrdinalIgnoreCase);
            list.Add(new WirelessBatteryDevice
            {
                Id = $"hc:{name}",
                Name = CleanDeviceName(name),
                BatteryPercent = level,
                IsConnected = true,
                IsCharging = charging,
                Source = "Wireless USB",
                Kind = InferDeviceKind(name, "hid")
            });
        }
        return list;
    }

    private static string? FindHeadsetControl()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "headsetcontrol.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "BatteryHub", "headsetcontrol.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static WirelessDeviceKind InferDeviceKind(string name, string id)
    {
        string lower = name.ToLowerInvariant();
        if (lower.Contains("mouse") || lower.Contains("btm") || lower.Contains("viper") || lower.Contains("deathadder") || lower.Contains("g pro") || lower.Contains("arcticfox"))
            return WirelessDeviceKind.Mouse;
        if (lower.Contains("buds") || lower.Contains("headset") || lower.Contains("hands-free") || lower.Contains("enco") || lower.Contains("jbl") || lower.Contains("tune") || lower.Contains("miniso") || lower.Contains("airpods") || lower.Contains("arctis"))
            return WirelessDeviceKind.Audio;
        if (lower.Contains("xbox") || lower.Contains("dualsense") || lower.Contains("controller") || lower.Contains("gamepad"))
            return WirelessDeviceKind.Controller;
        if (lower.Contains("keyboard") || lower.Contains("keychron") || lower.Contains("k380"))
            return WirelessDeviceKind.Keyboard;
        if (id.Contains("BTHLE", StringComparison.OrdinalIgnoreCase))
            return WirelessDeviceKind.Mouse;
        return WirelessDeviceKind.Generic;
    }

    private static string CleanDeviceName(string raw)
    {
        return raw.Replace(" Hands-Free AG", "", StringComparison.OrdinalIgnoreCase)
                  .Replace(" Stereo", "", StringComparison.OrdinalIgnoreCase)
                  .Replace(" Avrcp Transport", "", StringComparison.OrdinalIgnoreCase)
                  .Trim();
    }

    private static byte[]? ReadPropBytes(IntPtr devInfo, ref SP_DEVINFO_DATA data, DEVPROPKEY key, out uint propType)
    {
        propType = 0;
        SetupDiGetDeviceProperty(devInfo, ref data, ref key, out propType, null, 0, out int req, 0);
        if (req <= 0 || Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER)
            return null;

        var buf = new byte[req];
        return SetupDiGetDeviceProperty(devInfo, ref data, ref key, out propType, buf, buf.Length, out _, 0)
            ? buf
            : null;
    }

    private static string? ReadStringProp(IntPtr devInfo, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = ReadPropBytes(devInfo, ref data, key, out _);
        if (buf == null || buf.Length < 2) return null;
        return Encoding.Unicode.GetString(buf).TrimEnd('\0');
    }

    private static int? ReadIntProp(IntPtr devInfo, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = ReadPropBytes(devInfo, ref data, key, out _);
        if (buf == null || buf.Length == 0) return null;
        if (buf.Length == 1) return buf[0];
        if (buf.Length >= 4) return BitConverter.ToInt32(buf, 0);
        return null;
    }

    private static uint? ReadUIntProp(IntPtr devInfo, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = ReadPropBytes(devInfo, ref data, key, out _);
        if (buf == null || buf.Length < 4) return null;
        return BitConverter.ToUInt32(buf, 0);
    }

    private static bool? ReadBoolProp(IntPtr devInfo, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = ReadPropBytes(devInfo, ref data, key, out _);
        if (buf == null || buf.Length == 0) return null;
        return buf[0] != 0;
    }

    private static Guid ReadGuidProp(IntPtr devInfo, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = ReadPropBytes(devInfo, ref data, key, out _);
        if (buf == null || buf.Length != 16) return Guid.Empty;
        return new Guid(buf);
    }
}
