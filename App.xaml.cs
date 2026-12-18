using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using ThermalBar.Models;
using ThermalBar.Services;
using ThermalBar.Views;

namespace ThermalBar;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private EventWaitHandle? _showFlyoutSignal;
    private AppSettings _settings = new();
    private HardwareMonitorService? _monitor;
    private TaskbarWidgetWindow? _taskbarWidget;
    private FlyoutWindow? _flyout;
    private NotifyIcon? _trayIcon;
    private ContextMenuStrip? _menu;
    private DispatcherTimer? _timer;
    private Icon? _currentTrayIcon;

    private static void LogDiag(string msg)
    {
        try
        {
            var dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ThermalBar");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "app.log"), $"[{DateTime.Now:HH:mm:ss.fff}] {msg}\n");
        }
        catch { }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, exArgs) =>
        {
            LogDiag("DispatcherUnhandledException: " + exArgs.Exception);
            exArgs.Handled = false;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, exArgs) =>
        {
            LogDiag("UnhandledException: " + exArgs.ExceptionObject);
        };

        try
        {
            LogDiag("Starting ThermalBar...");
            bool isSilentLaunch = e.Args.Contains("--startup", StringComparer.OrdinalIgnoreCase)
                || e.Args.Contains("--elevated-switch", StringComparer.OrdinalIgnoreCase)
                || e.Args.Contains("--install-startup-task", StringComparer.OrdinalIgnoreCase);

            if (e.Args.Contains("--elevated-switch") || e.Args.Contains("--install-startup-task"))
            {
                Thread.Sleep(550);
                if (e.Args.Contains("--install-startup-task") && StartupManager.IsAdministrator() && Environment.ProcessPath != null)
                {
                    StartupManager.TryCreateElevatedScheduledTask(Environment.ProcessPath);
                }
            }

            _mutex = new Mutex(true, @"Local\ThermalBar_SingleInstance_Mutex", out bool createdNew);
            if (!createdNew)
            {
                if (!isSilentLaunch)
                {
                    try
                    {
                        using var sig = EventWaitHandle.OpenExisting(@"Local\ThermalBar_ShowFlyout_Event");
                        sig.Set();
                    }
                    catch { }
                    LogDiag("Another instance already holds mutex. Signaled and exiting.");
                }
                else
                {
                    LogDiag("Another instance already holds mutex (silent launch). Exiting.");
                }
                Shutdown();
                return;
            }

            _showFlyoutSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ThermalBar_ShowFlyout_Event");
            ThreadPool.RegisterWaitForSingleObject(_showFlyoutSignal, (_, _) =>
            {
                Dispatcher.BeginInvoke(ToggleFlyout);
            }, null, -1, false);

            _settings = AppSettings.Load();
            if (_settings.ReplaceBatteryHub)
            {
                CloseDuplicateBatteryHub();
            }
            LogDiag("Creating monitor...");
            _monitor = new HardwareMonitorService();
            LogDiag("Creating taskbar widget...");
            _taskbarWidget = new TaskbarWidgetWindow(_settings);
            LogDiag($"TaskbarWidget handle={_taskbarWidget.Handle} rect={_taskbarWidget.GetScreenRect()}");
            LogDiag("Creating flyout...");
            _flyout = new FlyoutWindow(_settings, _monitor, _taskbarWidget);
            LogDiag("Building menu...");
            BuildContextMenu();
            LogDiag("Initializing tray icon...");
            InitTrayIcon();

            _taskbarWidget.LeftClicked += ToggleFlyout;
            _taskbarWidget.RightClicked += pt => ShowContextMenu(pt);
            _taskbarWidget.PositionMoved += () =>
            {
                if (_flyout.IsVisible)
                {
                    _flyout.SyncLayoutControls();
                    _flyout.PositionNearTaskbarWidget(_taskbarWidget.GetScreenRect());
                }
                SyncMenuChecks();
            };
            _taskbarWidget.DeviceTopologyChanged += () =>
            {
                _monitor?.RefreshWirelessDevices();
                Dispatcher.BeginInvoke(TickSample);
            };
            _taskbarWidget.HandleRecreated += () =>
            {
                LogDiag($"TaskbarWidget recreated handle={_taskbarWidget.Handle} rect={_taskbarWidget.GetScreenRect()}");
                if (_trayIcon != null && _settings.ShowTrayIcon)
                {
                    _trayIcon.Visible = false;
                    _trayIcon.Visible = true;
                }
            };

            _flyout.SettingsChanged += () =>
            {
                UpdateTimerInterval();
                _taskbarWidget.ForceRefresh();
                SyncMenuChecks();
                TickSample();
            };
            _flyout.QuitRequested += ExitCleanly;

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.RefreshMs, 300, 5000))
            };
            _timer.Tick += (_, _) => TickSample();
            _timer.Start();

            TickSample();
            LogDiag("Startup complete.");

            if (e.Args.Contains("--show-flyout"))
            {
                Dispatcher.BeginInvoke(() => ToggleFlyout(), DispatcherPriority.Background);
            }
        }
        catch (Exception ex)
        {
            LogDiag("Startup crash: " + ex);
            Shutdown();
        }
    }

    private bool _loggedFirstSample;

    private TelemetrySnapshot? _lastSnap;

    private TelemetrySnapshot? TickSample()
    {
        if (_monitor == null || _taskbarWidget == null) return null;

        var snap = _monitor.Sample();
        _lastSnap = snap;
        if (!_loggedFirstSample)
        {
            _loggedFirstSample = true;
            LogDiag($"Sample: CPU={snap.CpuTempC:0.0}C ({snap.CpuTempSource}) Load={snap.CpuLoadPct:0.0}% | GPU={snap.GpuTempC:0.0}C Load={snap.GpuLoadPct:0.0}% Pwr={snap.GpuPowerW:0.0}W | LapBat={snap.LaptopBatteryPct}% WirelessCount={snap.WirelessDevices.Count} [{string.Join(", ", snap.WirelessDevices.Select(d => $"{d.Name}:{d.BatteryPercent}%({(d.IsConnected ? "On" : "Off")})"))}]");
        }
        _taskbarWidget.UpdateTelemetry(snap);

        if (_flyout != null && _flyout.IsVisible)
            _flyout.UpdateView(snap);

        UpdateTrayIcon(snap);
        return snap;
    }

    private static void CloseDuplicateBatteryHub()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("BatteryHub"))
            {
                try
                {
                    if (!p.HasExited)
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(350))
                            p.Kill();
                    }
                }
                catch { }
                finally { p.Dispose(); }
            }
        }
        catch { }
    }

    private void UpdateTrayIcon(TelemetrySnapshot snap)
    {
        if (_trayIcon == null) return;
        _trayIcon.Visible = _settings.ShowTrayIcon;
        if (!_settings.ShowTrayIcon) return;

        string cTxt = TaskbarRenderer.FormatTemp(snap.CpuTempC, _settings.UseFahrenheit);
        string gTxt = snap.GpuSleeping && !snap.GpuTempC.HasValue
            ? "IDLE"
            : TaskbarRenderer.FormatTemp(snap.GpuTempC, _settings.UseFahrenheit);
        var bat = TaskbarRenderer.GetBatteryColumnData(snap);
        string tip = $"ThermalBar\nCPU: {cTxt} ({snap.CpuLoadPct ?? 0:0}%) | GPU: {gTxt}\n{bat.label}: {bat.value} ({bat.sub})";
        _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;

        var nextIcon = TaskbarRenderer.CreateTrayBadgeIcon(snap.CpuTempC, snap.GpuTempC, _settings);
        var old = _currentTrayIcon;
        _currentTrayIcon = nextIcon;
        _trayIcon.Icon = nextIcon;
        old?.Dispose();
    }

    private void ToggleFlyout()
    {
        if (_flyout == null || _taskbarWidget == null || _monitor == null) return;

        if (_flyout.IsVisible)
        {
            _flyout.Hide();
            return;
        }

        if (_taskbarWidget.Handle == IntPtr.Zero)
            _taskbarWidget.RepositionAndRender(forceRender: true);
        _flyout.RefreshButtonLabels();
        var snap = TickSample() ?? _lastSnap ?? _monitor.Sample();
        _flyout.UpdateView(snap);
        _flyout.Show();
        _flyout.PositionNearTaskbarWidget(_taskbarWidget.GetScreenRect());
        _flyout.Activate();
    }

    private void InitTrayIcon()
    {
        _trayIcon = new NotifyIcon
        {
            Text = "ThermalBar — CPU & GPU Monitor",
            Visible = _settings.ShowTrayIcon,
            ContextMenuStrip = _menu
        };
        _trayIcon.MouseUp += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
                ToggleFlyout();
        };
    }

    private ToolStripMenuItem? _miTwoLine, _miCompact, _miPro, _miBatAuto, _miBatWireless, _miBatOff, _miReplaceBh, _miFahrenheit, _miPill, _miTray, _miStartup, _miElevate, _miDragMove;

    private void BuildContextMenu()
    {
        _menu = new ContextMenuStrip
        {
            ShowImageMargin = true,
            Renderer = new FluentDarkMenuRenderer(),
            Font = new Font("Segoe UI", 9.5f)
        };
        LogDiag("BuildContextMenu: created strip");

        var openItem = new ToolStripMenuItem("Open Live Dashboard", null, (_, _) => ToggleFlyout());
        openItem.Font = new Font(openItem.Font, System.Drawing.FontStyle.Bold);
        _menu.Items.Add(openItem);
        _menu.Items.Add("Resize & Move...", null, (_, _) =>
        {
            if (_flyout == null || _taskbarWidget == null || _monitor == null) return;
            if (!_flyout.IsVisible) ToggleFlyout();
            _flyout.OpenLayoutSection();
        });
        _miDragMove = new ToolStripMenuItem("Drag to Move on Taskbar", null, (_, _) =>
        {
            if (_taskbarWidget == null) return;
            _taskbarWidget.DragUnlocked = !_taskbarWidget.DragUnlocked;
            if (_flyout != null && _flyout.IsVisible) _flyout.SyncLayoutControls();
            SyncMenuChecks();
        });
        _menu.Items.Add(_miDragMove);
        _menu.Items.Add("Reset Size & Position", null, (_, _) =>
        {
            _settings.WidgetScale = 1.0;
            _settings.UseCustomPosition = false;
            if (_taskbarWidget != null) _taskbarWidget.DragUnlocked = false;
            _settings.Save();
            _taskbarWidget?.ForceRefresh();
            if (_flyout != null && _flyout.IsVisible) _flyout.SyncLayoutControls();
            SyncMenuChecks();
        });
        _menu.Items.Add("Rescan Wireless Batteries", null, (_, _) =>
        {
            _monitor?.RefreshWirelessDevices();
            TickSample();
        });
        _menu.Items.Add(new ToolStripSeparator());

        var styleMenu = new ToolStripMenuItem("Taskbar Layout");
        _miTwoLine = new ToolStripMenuItem("2-Line Native (Default)", null, (_, _) => SetStyle(TaskbarStyleMode.TwoLineNative));
        _miCompact = new ToolStripMenuItem("Compact Single-Line", null, (_, _) => SetStyle(TaskbarStyleMode.CompactInline));
        _miPro = new ToolStripMenuItem("Pro (+ Load% & Watts)", null, (_, _) => SetStyle(TaskbarStyleMode.ProMetrics));
        styleMenu.DropDownItems.AddRange(new ToolStripItem[] { _miTwoLine, _miCompact, _miPro });
        _menu.Items.Add(styleMenu);

        var batMenu = new ToolStripMenuItem("Battery Hub Column");
        _miBatWireless = new ToolStripMenuItem("Dynamic (Show Only When Wireless Connected)", null, (_, _) => SetBatteryMode(BatteryDisplayMode.WirelessOnly));
        _miBatAuto = new ToolStripMenuItem("Always Show (Wireless → Laptop Fallback)", null, (_, _) => SetBatteryMode(BatteryDisplayMode.AutoWirelessOrLaptop));
        _miBatOff = new ToolStripMenuItem("Off (CPU + GPU Only)", null, (_, _) => SetBatteryMode(BatteryDisplayMode.Off));
        batMenu.DropDownItems.AddRange(new ToolStripItem[] { _miBatWireless, _miBatAuto, _miBatOff });
        _menu.Items.Add(batMenu);

        _miFahrenheit = new ToolStripMenuItem("Use Fahrenheit (°F)", null, (_, _) =>
        {
            _settings.UseFahrenheit = !_settings.UseFahrenheit;
            _settings.Save();
            _taskbarWidget?.ForceRefresh();
            SyncMenuChecks();
            TickSample();
        });
        _miPill = new ToolStripMenuItem("Show Glass Pill Background", null, (_, _) =>
        {
            _settings.ShowPillBackground = !_settings.ShowPillBackground;
            _settings.Save();
            _taskbarWidget?.ForceRefresh();
            SyncMenuChecks();
        });
        _miTray = new ToolStripMenuItem("Show System Tray Badge", null, (_, _) =>
        {
            _settings.ShowTrayIcon = !_settings.ShowTrayIcon;
            _settings.Save();
            SyncMenuChecks();
            TickSample();
        });
        _miReplaceBh = new ToolStripMenuItem("Replace Standalone BatteryHub", null, (_, _) =>
        {
            _settings.ReplaceBatteryHub = !_settings.ReplaceBatteryHub;
            _settings.Save();
            if (_settings.ReplaceBatteryHub) CloseDuplicateBatteryHub();
            _taskbarWidget?.ForceRefresh();
            SyncMenuChecks();
        });
        _miStartup = new ToolStripMenuItem("Start with Windows", null, (_, _) =>
        {
            StartupManager.SetAutoStart(!StartupManager.IsAutoStartEnabled());
            SyncMenuChecks();
        });
        _miElevate = new ToolStripMenuItem("Boost CPU Precision (Admin MSR)", null, (_, _) =>
        {
            if (StartupManager.RestartElevated(createStartupTask: false))
                ExitCleanly();
        });

        _menu.Items.AddRange(new ToolStripItem[] { _miFahrenheit, _miPill, _miTray, _miReplaceBh, _miStartup, _miElevate });
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Exit ThermalBar", null, (_, _) => ExitCleanly());

        LogDiag("BuildContextMenu: syncing checks");
        SyncMenuChecks();
        LogDiag("BuildContextMenu: done");
    }

    private void SetStyle(TaskbarStyleMode mode)
    {
        _settings.StyleMode = mode;
        _settings.Save();
        _taskbarWidget?.ForceRefresh();
        SyncMenuChecks();
        TickSample();
    }

    private void SetBatteryMode(BatteryDisplayMode mode)
    {
        _settings.BatteryMode = mode;
        _settings.Save();
        _taskbarWidget?.ForceRefresh();
        SyncMenuChecks();
        TickSample();
    }

    private void SyncMenuChecks()
    {
        if (_miTwoLine != null) _miTwoLine.Checked = _settings.StyleMode == TaskbarStyleMode.TwoLineNative;
        if (_miCompact != null) _miCompact.Checked = _settings.StyleMode == TaskbarStyleMode.CompactInline;
        if (_miPro != null) _miPro.Checked = _settings.StyleMode == TaskbarStyleMode.ProMetrics;
        if (_miBatAuto != null) _miBatAuto.Checked = _settings.BatteryMode == BatteryDisplayMode.AutoWirelessOrLaptop;
        if (_miBatWireless != null) _miBatWireless.Checked = _settings.BatteryMode == BatteryDisplayMode.WirelessOnly;
        if (_miBatOff != null) _miBatOff.Checked = _settings.BatteryMode == BatteryDisplayMode.Off;
        if (_miFahrenheit != null) _miFahrenheit.Checked = _settings.UseFahrenheit;
        if (_miPill != null) _miPill.Checked = _settings.ShowPillBackground;
        if (_miTray != null) _miTray.Checked = _settings.ShowTrayIcon;
        if (_miReplaceBh != null) _miReplaceBh.Checked = _settings.ReplaceBatteryHub;
        if (_miDragMove != null) _miDragMove.Checked = _taskbarWidget?.DragUnlocked ?? false;
        if (_miStartup != null) _miStartup.Checked = StartupManager.IsAutoStartEnabled();
        if (_miElevate != null) _miElevate.Visible = !StartupManager.IsAdministrator();
    }

    private void ShowContextMenu(System.Drawing.Point screenPt)
    {
        if (_menu == null || _taskbarWidget == null) return;
        SyncMenuChecks();
        // Required Win32 trick so ContextMenuStrip dismisses when clicking outside
        NativeMethods.SetForegroundWindow(_taskbarWidget.Handle);
        _menu.Show(screenPt);
    }

    private void UpdateTimerInterval()
    {
        if (_timer != null)
            _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.RefreshMs, 300, 5000));
    }

    private void ExitCleanly()
    {
        _timer?.Stop();
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
        _currentTrayIcon?.Dispose();
        _flyout?.ForceClose();
        _taskbarWidget?.Dispose();
        _monitor?.Dispose();
        _showFlyoutSignal?.Dispose();
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        Shutdown();
    }
}
