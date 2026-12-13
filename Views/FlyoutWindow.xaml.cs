using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ThermalBar.Models;
using ThermalBar.Services;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfBrushes = System.Windows.Media.Brushes;

namespace ThermalBar.Views;

public partial class FlyoutWindow : Window
{
    private readonly AppSettings _settings;
    private readonly HardwareMonitorService _monitor;
    private TelemetrySnapshot _lastSnap = new();
    private bool _allowClose;

    public event Action? SettingsChanged;
    public event Action? QuitRequested;

    public FlyoutWindow(AppSettings settings, HardwareMonitorService monitor)
    {
        _settings = settings;
        _monitor = monitor;
        InitializeComponent();
        Loaded += (_, _) => ApplyDwmWindowChrome();
        RefreshButtonLabels();
    }

    private void ApplyDwmWindowChrome()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int dark = 1;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int corner = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
    }

    public void PositionNearTaskbarWidget(System.Drawing.Rectangle widgetScreenRect)
    {
        UpdateLayout();
        var src = PresentationSource.FromVisual(this);
        double scaleX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        double widgetLeftDip = widgetScreenRect.Left / scaleX;
        double widgetWidthDip = widgetScreenRect.Width / scaleX;
        double widgetTopDip = widgetScreenRect.Top / scaleY;

        double workW = SystemParameters.WorkArea.Right;
        double workBottom = SystemParameters.WorkArea.Bottom;

        double targetLeft = widgetLeftDip + (widgetWidthDip - ActualWidth) / 2.0;
        targetLeft = Math.Max(8, Math.Min(targetLeft, workW - ActualWidth - 8));

        double desiredHeight = ActualHeight > 10 ? ActualHeight : 420;
        double targetTop = Math.Min(widgetTopDip, workBottom) - desiredHeight - 10;
        if (targetTop < 8) targetTop = 8;

        Left = targetLeft;
        Top = targetTop;
    }

    public void UpdateView(TelemetrySnapshot snap)
    {
        _lastSnap = snap;
        bool f = _settings.UseFahrenheit;

        HardwareSummaryText.Text = $"{snap.CpuName} · {snap.GpuName}";

        if (snap.CpuPreciseMsrActive)
        {
            PrecisionText.Text = "MSR + NVML";
            PrecisionText.Foreground = new SolidColorBrush(WpfColor.FromRgb(110, 231, 183));
            PrecisionBadge.Background = new SolidColorBrush(WpfColor.FromRgb(6, 78, 59));
            PrecisionBadge.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(16, 185, 129));
            PrecisionBadge.ToolTip = "Full Intel Package/Core MSR precision active";
        }
        else
        {
            PrecisionText.Text = "ACPI · Boost";
            PrecisionText.Foreground = new SolidColorBrush(WpfColor.FromRgb(147, 197, 253));
            PrecisionBadge.Background = new SolidColorBrush(WpfColor.FromRgb(30, 58, 138));
            PrecisionBadge.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(59, 130, 246));
            PrecisionBadge.ToolTip = "Click to elevate for direct per-core Intel MSR & CPU Watts";
        }

        // CPU
        CpuNameText.Text = snap.CpuName;
        var cpuBrush = ToWpfBrush(TaskbarRenderer.GetThermalColor(snap.CpuTempC, _settings, false));
        CpuTempBigText.Text = FormatTempExact(snap.CpuTempC, f);
        CpuTempBigText.Foreground = cpuBrush;
        (CpuStateText.Text, CpuStateText.Foreground) = GetThermalStatus(snap.CpuTempC);
        CpuLoadText.Text = snap.CpuLoadPct.HasValue ? $"{snap.CpuLoadPct:0}%" : "--%";

        if (snap.CpuPowerW.HasValue && snap.CpuPowerW.Value > 0.5)
        {
            CpuMidLabel.Text = "POWER / CLOCK";
            CpuMidText.Text = snap.CpuClockMhz.HasValue
                ? $"{snap.CpuPowerW:0.0}W · {snap.CpuClockMhz / 1000.0:0.00} GHz"
                : $"{snap.CpuPowerW:0.0} W";
        }
        else
        {
            CpuMidLabel.Text = "SENSOR";
            CpuMidText.Text = snap.CpuTempSource;
        }
        CpuMinMaxText.Text = $"{FormatTempShort(snap.CpuMinC, f)} / {FormatTempShort(snap.CpuMaxC, f)}";

        // GPU
        string gHotSuffix = snap.GpuHotSpotTempC.HasValue ? $" · Hot {FormatTempShort(snap.GpuHotSpotTempC, f)}" : "";
        GpuNameText.Text = snap.GpuName + gHotSuffix;
        if (snap.GpuSleeping && !snap.GpuTempC.HasValue)
        {
            GpuTempBigText.Text = "SLEEP";
            GpuTempBigText.Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184));
            GpuStateText.Text = "OPTIMUS IDLE";
            GpuStateText.Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184));
        }
        else
        {
            var gpuBrush = ToWpfBrush(TaskbarRenderer.GetThermalColor(snap.GpuTempC, _settings, false));
            GpuTempBigText.Text = FormatTempExact(snap.GpuTempC, f);
            GpuTempBigText.Foreground = gpuBrush;
            (GpuStateText.Text, GpuStateText.Foreground) = GetThermalStatus(snap.GpuTempC);
        }

        string gLoad = snap.GpuLoadPct.HasValue ? $"{snap.GpuLoadPct:0}%" : "--%";
        string gPow = snap.GpuPowerW.HasValue ? $"{snap.GpuPowerW:0.0}W" : "--W";
        GpuLoadPowerText.Text = snap.GpuSleeping ? "Optimus D3" : $"{gLoad} · {gPow}";

        string gClk = snap.GpuClockMhz.HasValue ? $"{snap.GpuClockMhz:0} MHz" : "--";
        if (snap.GpuVramUsedMb.HasValue && snap.GpuVramTotalMb.HasValue && snap.GpuVramTotalMb.Value > 0)
        {
            GpuMidLabel.Text = "CLOCK / VRAM";
            double usedMb = snap.GpuVramUsedMb.Value;
            double totalGb = snap.GpuVramTotalMb.Value / 1024.0;
            string vramStr = usedMb < 1024
                ? $"{usedMb:0}M/{totalGb:0}G"
                : $"{usedMb / 1024.0:0.1}/{totalGb:0}G";
            GpuClockHotText.Text = $"{gClk} · {vramStr}";
        }
        else
        {
            GpuMidLabel.Text = "CLOCK / HOTSPOT";
            string gHot = snap.GpuHotSpotTempC.HasValue ? FormatTempShort(snap.GpuHotSpotTempC, f) : "--";
            GpuClockHotText.Text = $"{gClk} · {gHot}";
        }

        GpuMinMaxText.Text = $"{FormatTempShort(snap.GpuMinC, f)} / {FormatTempShort(snap.GpuMaxC, f)}";

        DrawSparkline(CpuChartCanvas, CpuLinePath, CpuFillPath, CpuDot, _monitor.CpuHistory, TaskbarRenderer.GetThermalColor(snap.CpuTempC, _settings, false));
        DrawSparkline(GpuChartCanvas, GpuLinePath, GpuFillPath, GpuDot, _monitor.GpuHistory, TaskbarRenderer.GetThermalColor(snap.GpuTempC, _settings, false));

        UpdateBatteryHubSection(snap);
    }

    private void UpdateBatteryHubSection(TelemetrySnapshot snap)
    {
        if (snap.LaptopBatteryPct.HasValue)
        {
            string stateStr = snap.LaptopCharging ? "Charging"
                : (snap.LaptopPluggedIn ? "AC"
                : (snap.LaptopRemainingMin.HasValue ? $"{snap.LaptopRemainingMin / 60}h {snap.LaptopRemainingMin % 60}m left" : "On Battery"));
            LaptopBatText.Text = $"Laptop {snap.LaptopBatteryPct.Value}% · {stateStr}";
            LaptopBatText.Foreground = ToWpfBrush(TaskbarRenderer.GetBatteryColor(snap.LaptopBatteryPct, snap.LaptopCharging || snap.LaptopPluggedIn, false));
        }
        else
        {
            LaptopBatText.Text = "No System Battery";
            LaptopBatText.Foreground = new SolidColorBrush(WpfColor.FromRgb(148, 163, 184));
        }

        WirelessListPanel.Children.Clear();
        if (snap.WirelessDevices.Count == 0)
        {
            WirelessListPanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = "No wireless or Bluetooth battery devices detected yet.",
                Foreground = new SolidColorBrush(WpfColor.FromRgb(100, 116, 139)),
                FontSize = 11,
                Margin = new Thickness(0, 2, 0, 2)
            });
            return;
        }

        // Show up to 4 most relevant devices (connected first, then paired last-known)
        foreach (var dev in snap.WirelessDevices.Take(4))
        {
            var row = new System.Windows.Controls.Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });

            string icon = dev.Kind switch
            {
                WirelessDeviceKind.Mouse => "🖱",
                WirelessDeviceKind.Audio => "🎧",
                WirelessDeviceKind.Controller => "🎮",
                WirelessDeviceKind.Keyboard => "⌨",
                _ => "⚡"
            };

            var namePanel = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
            namePanel.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{icon} {dev.Name}",
                Foreground = new SolidColorBrush(dev.IsConnected
                    ? WpfColor.FromRgb(226, 232, 240)
                    : WpfColor.FromRgb(148, 163, 184)),
                FontSize = 11.5,
                FontWeight = dev.IsConnected ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 205
            });
            row.Children.Add(namePanel);

            var statusPill = new System.Windows.Controls.Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(6, 0, 8, 0),
                Background = new SolidColorBrush(dev.IsConnected
                    ? WpfColor.FromArgb(40, 16, 185, 129)
                    : WpfColor.FromArgb(24, 148, 163, 184)),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = dev.IsConnected ? (dev.IsCharging ? "CHARGING" : "CONNECTED") : "PAIRED",
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(dev.IsConnected
                        ? WpfColor.FromRgb(110, 231, 183)
                        : WpfColor.FromRgb(148, 163, 184))
                }
            };
            System.Windows.Controls.Grid.SetColumn(statusPill, 1);
            row.Children.Add(statusPill);

            var pctText = new System.Windows.Controls.TextBlock
            {
                Text = $"{dev.BatteryPercent}%",
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Foreground = dev.IsConnected
                    ? ToWpfBrush(TaskbarRenderer.GetBatteryColor(dev.BatteryPercent, dev.IsCharging, false))
                    : new SolidColorBrush(WpfColor.FromRgb(148, 163, 184)),
                MinWidth = 34,
                TextAlignment = TextAlignment.Right
            };
            System.Windows.Controls.Grid.SetColumn(pctText, 2);
            row.Children.Add(pctText);

            WirelessListPanel.Children.Add(row);
        }
    }

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        DrawSparkline(CpuChartCanvas, CpuLinePath, CpuFillPath, CpuDot, _monitor.CpuHistory, TaskbarRenderer.GetThermalColor(_lastSnap.CpuTempC, _settings, false));
        DrawSparkline(GpuChartCanvas, GpuLinePath, GpuFillPath, GpuDot, _monitor.GpuHistory, TaskbarRenderer.GetThermalColor(_lastSnap.GpuTempC, _settings, false));
    }

    private static void DrawSparkline(
        System.Windows.Controls.Canvas canvas,
        System.Windows.Shapes.Path linePath,
        System.Windows.Shapes.Path fillPath,
        System.Windows.Shapes.Ellipse dot,
        List<double> values,
        System.Drawing.Color color)
    {
        double w = canvas.ActualWidth;
        double h = canvas.ActualHeight;
        if (w <= 4 || h <= 4 || values.Count < 1)
        {
            linePath.Data = null;
            fillPath.Data = null;
            dot.Visibility = Visibility.Collapsed;
            return;
        }

        double min = Math.Min(35, values.Min() - 4);
        double max = Math.Max(min + 25, values.Max() + 4);
        double range = Math.Max(1, max - min);

        var lineFig = new PathFigure();
        var fillFig = new PathFigure();

        int n = values.Count;
        WpfPoint lastPt = new(w - 4, h / 2);
        for (int i = 0; i < n; i++)
        {
            double x = (double)i / (HardwareMonitorService.HistoryCapacity - 1) * (w - 6);
            double offsetRight = (double)(HardwareMonitorService.HistoryCapacity - n) / (HardwareMonitorService.HistoryCapacity - 1) * (w - 6);
            x += offsetRight;

            double norm = Math.Clamp((values[i] - min) / range, 0, 1);
            double y = h - 5 - norm * (h - 10);
            var pt = new WpfPoint(x, y);
            lastPt = pt;

            if (i == 0)
            {
                lineFig.StartPoint = pt;
                fillFig.StartPoint = new WpfPoint(x, h);
                fillFig.Segments.Add(new LineSegment(pt, true));
            }
            else
            {
                lineFig.Segments.Add(new LineSegment(pt, true));
                fillFig.Segments.Add(new LineSegment(pt, true));
            }

            if (i == n - 1)
            {
                fillFig.Segments.Add(new LineSegment(new WpfPoint(x, h), true));
                fillFig.IsClosed = true;
            }
        }

        dot.Fill = ToWpfBrush(color);
        System.Windows.Controls.Canvas.SetLeft(dot, lastPt.X - dot.Width / 2);
        System.Windows.Controls.Canvas.SetTop(dot, lastPt.Y - dot.Height / 2);
        dot.Visibility = Visibility.Visible;

        if (n < 2)
        {
            linePath.Data = null;
            fillPath.Data = null;
            return;
        }

        var lineGeo = new PathGeometry();
        lineGeo.Figures.Add(lineFig);
        linePath.Data = lineGeo;
        linePath.Stroke = ToWpfBrush(color);

        var fillGeo = new PathGeometry();
        fillGeo.Figures.Add(fillFig);
        fillPath.Data = fillGeo;
        fillPath.Fill = new LinearGradientBrush(
            WpfColor.FromArgb(95, color.R, color.G, color.B),
            WpfColor.FromArgb(6, color.R, color.G, color.B),
            new WpfPoint(0, 0),
            new WpfPoint(0, 1));
    }

    public void RefreshButtonLabels()
    {
        StyleBtn.Content = _settings.StyleMode switch
        {
            TaskbarStyleMode.CompactInline => "Style: Compact",
            TaskbarStyleMode.ProMetrics => "Style: Pro",
            _ => "Style: 2-Line"
        };
        UnitBtn.Content = _settings.UseFahrenheit ? "Unit: °F" : "Unit: °C";
        RateBtn.Content = $"Rate: {_settings.RefreshMs / 1000.0:0.0}s";
        GlassBtn.Content = _settings.ShowPillBackground ? "Pill: Glass" : "Pill: Minimal";
        BatBtn.Content = _settings.BatteryMode switch
        {
            BatteryDisplayMode.WirelessOnly => "Bar: Dynamic BT",
            BatteryDisplayMode.Off => "Bar: Temp Only",
            _ => "Bar: Always Bat"
        };
        StartupBtn.Content = StartupManager.IsAutoStartEnabled() ? "Auto-Start: On" : "Auto-Start: Off";
    }

    private (string label, SolidColorBrush brush) GetThermalStatus(double? tempC)
    {
        if (!tempC.HasValue)
            return ("UNAVAILABLE", new SolidColorBrush(WpfColor.FromRgb(148, 163, 184)));
        double t = tempC.Value;
        if (t >= _settings.CriticalTempC)
            return ("CRITICAL", new SolidColorBrush(WpfColor.FromRgb(252, 118, 118)));
        if (t >= _settings.WarningTempC)
            return ("HOT", new SolidColorBrush(WpfColor.FromRgb(253, 164, 72)));
        if (t >= 65)
            return ("WARM", new SolidColorBrush(WpfColor.FromRgb(253, 224, 71)));
        return ("COOL", new SolidColorBrush(WpfColor.FromRgb(110, 231, 183)));
    }

    private static string FormatTempExact(double? c, bool f) =>
        c.HasValue ? $"{TaskbarRenderer.ToDisplayUnit(c.Value, f):0.0}°{(f ? "F" : "C")}" : "--°";

    private static string FormatTempShort(double? c, bool f) =>
        c.HasValue ? $"{Math.Round(TaskbarRenderer.ToDisplayUnit(c.Value, f)):0}°" : "--";

    private static SolidColorBrush ToWpfBrush(System.Drawing.Color c) =>
        new(WpfColor.FromArgb(c.A, c.R, c.G, c.B));

    private void CycleStyle_Click(object sender, RoutedEventArgs e)
    {
        _settings.StyleMode = (TaskbarStyleMode)(((int)_settings.StyleMode + 1) % 3);
        _settings.Save();
        RefreshButtonLabels();
        SettingsChanged?.Invoke();
    }

    private void ToggleUnit_Click(object sender, RoutedEventArgs e)
    {
        _settings.UseFahrenheit = !_settings.UseFahrenheit;
        _settings.Save();
        RefreshButtonLabels();
        UpdateView(_lastSnap);
        SettingsChanged?.Invoke();
    }

    private void CycleRate_Click(object sender, RoutedEventArgs e)
    {
        _settings.RefreshMs = _settings.RefreshMs switch
        {
            500 => 1000,
            1000 => 2000,
            _ => 500
        };
        _settings.Save();
        RefreshButtonLabels();
        SettingsChanged?.Invoke();
    }

    private void CycleBattery_Click(object sender, RoutedEventArgs e)
    {
        _settings.BatteryMode = (BatteryDisplayMode)(((int)_settings.BatteryMode + 1) % 3);
        _settings.Save();
        RefreshButtonLabels();
        SettingsChanged?.Invoke();
    }

    private void RescanWireless_Click(object sender, RoutedEventArgs e)
    {
        _monitor.RefreshWirelessDevices();
        SettingsChanged?.Invoke();
    }

    private void ToggleGlass_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowPillBackground = !_settings.ShowPillBackground;
        _settings.Save();
        RefreshButtonLabels();
        SettingsChanged?.Invoke();
    }

    private void ToggleStartup_Click(object sender, RoutedEventArgs e)
    {
        bool next = !StartupManager.IsAutoStartEnabled();
        StartupManager.SetAutoStart(next);
        RefreshButtonLabels();
    }

    private void PrecisionBadge_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!_lastSnap.CpuPreciseMsrActive && StartupManager.RestartElevated(createStartupTask: false))
        {
            QuitRequested?.Invoke();
        }
    }

    private void ResetPeaks_Click(object sender, RoutedEventArgs e)
    {
        _monitor.ResetMinMax();
        UpdateView(_monitor.Sample());
    }

    private void HideFlyout_Click(object sender, RoutedEventArgs e) => Hide();

    private void QuitApp_Click(object sender, RoutedEventArgs e) => QuitRequested?.Invoke();

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_allowClose) Hide();
    }

    public void ForceClose()
    {
        _allowClose = true;
        Close();
    }
}
