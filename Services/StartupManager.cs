using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace ThermalBar.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "ThermalBar";

    public static bool IsAutoStartEnabled()
    {
        if (IsScheduledTaskEnabled())
            return true;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false);
            return key?.GetValue(AppName) != null;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetAutoStart(bool enable)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath)) return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            if (enable)
            {
                if (IsAdministrator() && TryCreateElevatedScheduledTask(exePath))
                {
                    key?.DeleteValue(AppName, false);
                    return true;
                }
                key?.SetValue(AppName, $"\"{exePath}\" --startup");
                return true;
            }
            else
            {
                key?.DeleteValue(AppName, false);
                TryDeleteScheduledTask();
                return true;
            }
        }
        catch
        {
            return false;
        }
    }

    public static bool IsScheduledTaskEnabled()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks", $"/query /tn \"{AppName}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(2000);
            return p?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryCreateElevatedScheduledTask(string exePath)
    {
        try
        {
            var psi = new ProcessStartInfo(
                "schtasks",
                $"/create /tn \"{AppName}\" /tr \"\\\"{exePath}\\\" --startup\" /sc ONLOGON /rl HIGHEST /f")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(4000);
            if (p?.ExitCode != 0) return false;

            using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, true);
            runKey?.DeleteValue(AppName, false);
            TryAllowTaskOnBattery();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void TryAllowTaskOnBattery()
    {
        try
        {
            var psi = new ProcessStartInfo(
                "powershell",
                $"-NoProfile -Command \"$s = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero); Set-ScheduledTask -TaskName '{AppName}' -Settings $s\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(4000);
        }
        catch { }
    }

    public static void TryDeleteScheduledTask()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks", $"/delete /tn \"{AppName}\" /f")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(3000);
        }
        catch { }
    }

    public static bool IsAdministrator()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static bool RestartElevated(bool createStartupTask = false)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath)) return false;

        try
        {
            var psi = new ProcessStartInfo(exePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = createStartupTask ? "--install-startup-task" : "--elevated-switch"
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
