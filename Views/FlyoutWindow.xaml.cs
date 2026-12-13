using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ThermalBar.Models;
using ThermalBar.Services;
using WpfColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;

namespace ThermalBar.Views;

public partial class FlyoutWindow : Window
{
    private readonly AppSettings _settings;
    private readonly HardwareMonitorService _monitor;
    private readonly TaskbarWidgetWindow? _widgetWindow;
    private TelemetrySnapshot _lastSnap = new();
    private System.Drawing.Rectangle? _lastWidgetRect;
    private bool _allowClose;
    private bool _syncingLayoutSliders;
    private bool _initialized;

    public event Action? SettingsChanged;
    public event Action? QuitRequested;

    public FlyoutWindow(AppSettings settings, HardwareMonitorService monitor, TaskbarWidgetWindow? widgetWindow = null)
    {
        _settings = settings;
        _monitor = monitor;
        _widgetWindow = widgetWindow;
        InitializeComponent();
        Loaded += (_, _) => ApplyDwmWindowChrome();
        RefreshButtonLabels();
        _initialized = true;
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
        _lastWidgetRect = widgetScreenRect;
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

        double desiredHeight = ActualHeight > 10 ? ActualHeight : 520;
        double targetTop = Math.Min(widgetTopDip, workBottom) - desiredHeight - 10;
        if (targetTop < 8) targetTop = 8;

        Left = targetLeft;
        Top = targetTop;
    }

    public void UpdateView(TelemetrySnapshot snap)
    {
        _lastSnap = snap;
        bool f = _settings.UseFahrenheit;
        string unit = f ? "°F" : "°C";

        HardwareSummaryText.Text = $"{snap.CpuName}  •  {snap.GpuName}";

        if (snap.CpuPreciseMsrActive)
        {
            PrecisionText.Text = "MSR + NVML";
            PrecisionText.Foreground = new SolidColorBrush(WpfColor.FromRgb(110, 231, 183));
            PrecisionBadge.Background = new SolidColorBrush(WpfColor.FromArgb(32, 16, 185, 129));
            PrecisionBadge.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(85, 16, 185, 129));
            PrecisionBadge.ToolTip = "Full Intel Package/Core MSR precision active";
        }
        else
        {
            PrecisionText.Text = "ACPI · Boost";
            PrecisionText.Foreground = new SolidColorBrush(WpfColor.FromRgb(147, 197, 253));
            PrecisionBadge.Background = new SolidColorBrush(WpfColor.FromArgb(30, 59, 130, 246));
            PrecisionBadge.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(85, 96, 165, 250));
            PrecisionBadge.ToolTip = "Click to elevate for direct Intel MSR & CPU wattage";
        }

        // CPU Panel (same design language across all 3 cards)
        CpuNameText.Text = snap.CpuName;
        var cpuDCol = TaskbarRenderer.GetThermalColor(snap.CpuTempC, _settings, false);
        var cpuWpfCol = WpfColor.FromRgb(cpuDCol.R, cpuDCol.G, cpuDCol.B);
        var cpuBrush = new SolidColorBrush(cpuWpfCol);
        CpuHeaderDot.Fill = cpuBrush;
        CpuTempBigText.Text = snap.CpuTempC.HasValue ? $"{TaskbarRenderer.ToDisplayUnit(snap.CpuTempC.Value, f):0.0}" : "--";
        CpuTempBigText.Foreground = cpuBrush;
        CpuTempUnitText.Text = snap.CpuTempC.HasValue ? unit : "";
        CpuTempUnitText.Foreground = new SolidColorBrush(WpfColor.FromArgb(170, cpuWpfCol.R, cpuWpfCol.G, cpuWpfCol.B));
        ApplyBadgeStyle(CpuStateBadge, CpuStateText, GetThermalStatusLabel(snap.CpuTempC), cpuWpfCol);

        CpuLoadText.Text = snap.CpuLoadPct.HasValue ? $"{snap.CpuLoadPct:0}%" : "--%";
        if (snap.CpuPowerW.HasValue && snap.CpuPowerW.Value > 0.5)
        {
            CpuMidLabel.Text = "POWER / CLOCK";
            CpuMidText.Text = snap.CpuClockMhz.HasValue
                ? $"{snap.CpuPowerW:0.0}W / {snap.CpuClockMhz / 1000.0:0.00} GHz"
                : $"{snap.CpuPowerW:0.0} W";
        }
        else
        {
            CpuMidLabel.Text = "SENSOR";
            CpuMidText.Text = snap.CpuTempSource;
        }
        CpuMinMaxText.Text = $"{FormatTempShort(snap.CpuMinC, f)} / {FormatTempShort(snap.CpuMaxC, f)}";

        // GPU Panel
        string gHotSuffix = snap.GpuHotSpotTempC.HasValue ? $" (Hot {FormatTempShort(snap.GpuHotSpotTempC, f)})" : "";
        GpuNameText.Text = snap.GpuName + gHotSuffix;
        var gpuDCol = TaskbarRenderer.GetThermalColor(snap.GpuTempC, _settings, false);
        var gpuWpfCol = snap.GpuSleeping && !snap.GpuTempC.HasValue
            ? WpfColor.FromRgb(148, 163, 184)
            : WpfColor.FromRgb(gpuDCol.R, gpuDCol.G, gpuDCol.B);
        var gpuBrush = new SolidColorBrush(gpuWpfCol);
        GpuHeaderDot.Fill = gpuBrush;

        if (snap.GpuSleeping && !snap.GpuTempC.HasValue)
        {
            GpuTempBigText.Text = "IDLE";
            GpuTempBigText.Foreground = gpuBrush;
            GpuTempUnitText.Text = "";
            ApplyBadgeStyle(GpuStateBadge, GpuStateText, "OPTIMUS", gpuWpfCol);
        }
        else
        {
            GpuTempBigText.Text = snap.GpuTempC.HasValue ? $"{TaskbarRenderer.ToDisplayUnit(snap.GpuTempC.Value, f):0.0}" : "--";
            GpuTempBigText.Foreground = gpuBrush;
            GpuTempUnitText.Text = snap.GpuTempC.HasValue ? unit : "";
            GpuTempUnitText.Foreground = new SolidColorBrush(WpfColor.FromArgb(170, gpuWpfCol.R, gpuWpfCol.G, gpuWpfCol.B));
            ApplyBadgeStyle(GpuStateBadge, GpuStateText, GetThermalStatusLabel(snap.GpuTempC), gpuWpfCol);
        }

        string gLoad = snap.GpuLoadPct.HasValue ? $"{snap.GpuLoadPct:0}%" : "--%";
        string gPow = snap.GpuPowerW.HasValue ? $"{snap.GpuPowerW:0.0}W" : "--W";
        GpuLoadPowerText.Text = snap.GpuSleeping ? "Optimus D3" : $"{gLoad} / {gPow}";

        string gClk = snap.GpuClockMhz.HasValue ? $"{snap.GpuClockMhz:0} MHz" : "--";
        if (snap.GpuVramUsedMb.HasValue && snap.GpuVramTotalMb.HasValue && snap.GpuVramTotalMb.Value > 0)
        {
            GpuMidLabel.Text = "CLOCK / VRAM";
            double usedMb = snap.GpuVramUsedMb.Value;
            double totalGb = snap.GpuVramTotalMb.Value / 1024.0;
            string vramStr = usedMb < 1024
                ? $"{usedMb:0}M/{totalGb:0}G"
                : $"{usedMb / 1024.0:0.1}/{totalGb:0}G";
            GpuClockHotText.Text = $"{gClk} / {vramStr}";
        }
        else
        {
            GpuMidLabel.Text = "CLOCK / HOTSPOT";
            string gHot = snap.GpuHotSpotTempC.HasValue ? FormatTempShort(snap.GpuHotSpotTempC, f) : "--";
            GpuClockHotText.Text = $"{gClk} / {gHot}";
        }
        GpuMinMaxText.Text = $"{FormatTempShort(snap.GpuMinC, f)} / {FormatTempShort(snap.GpuMaxC, f)}";

        DrawSparkline(CpuChartCanvas, CpuLinePath, CpuFillPath, CpuDot, _monitor.CpuHistory, cpuDCol);
        DrawSparkline(GpuChartCanvas, GpuLinePath, GpuFillPath, GpuDot, _monitor.GpuHistory, gpuDCol);

        UpdateBatteryHubCard(snap);
    }

    private void UpdateBatteryHubCard(TelemetrySnapshot snap)
    {
        var connected = snap.WirelessDevices.Where(d => d.IsConnected).ToList();
        bool showCard = _settings.BatteryMode switch
        {
            BatteryDisplayMode.Off => false,
            BatteryDisplayMode.WirelessOnly => connected.Count > 0,
            _ => connected.Count > 0 || snap.LaptopBatteryPct.HasValue
        };

        var prevVis = BatteryCard.Visibility;
        BatteryCard.Visibility = showCard ? Visibility.Visible : Visibility.Collapsed;
        if (!showCard)
        {
            if (prevVis != Visibility.Collapsed && IsVisible && _lastWidgetRect.HasValue)
                PositionNearTaskbarWidget(_lastWidgetRect.Value);
            return;
        }

        var primaryWireless = connected.OrderBy(d => d.BatteryPercent).FirstOrDefault();

        int? heroPct = primaryWireless?.BatteryPercent ?? snap.LaptopBatteryPct;
        string heroName = primaryWireless != null
            ? primaryWireless.Name
            : "System Battery";
        string badgeLabel = primaryWireless != null
            ? (primaryWireless.IsCharging ? "CHARGING" : "ONLINE")
            : (snap.LaptopCharging ? "CHARGING" : (snap.LaptopPluggedIn ? "AC POWER" : "BATTERY"));

        var batDCol = TaskbarRenderer.GetBatteryColor(heroPct, false, false);
        var batWpfCol = WpfColor.FromRgb(batDCol.R, batDCol.G, batDCol.B);
        var batBrush = new SolidColorBrush(batWpfCol);

        BatHeaderDot.Fill = batBrush;
        BatNameText.Text = heroName;
        BatBigPctText.Text = heroPct.HasValue ? $"{heroPct.Value}" : "--";
        BatBigPctText.Foreground = batBrush;
        BatBigUnitText.Text = heroPct.HasValue ? "%" : "";
        BatBigUnitText.Foreground = new SolidColorBrush(WpfColor.FromArgb(170, batWpfCol.R, batWpfCol.G, batWpfCol.B));
        ApplyBadgeStyle(BatStateBadge, BatStateText, badgeLabel, batWpfCol);

        double trackAvailW = BatTrackGrid.ActualWidth > 8 ? BatTrackGrid.ActualWidth - 3.0 : 342.0;
        double ratio = heroPct.HasValue ? Math.Clamp(heroPct.Value / 100.0, 0.04, 1.0) : 0.0;
        BatLevelFill.Width = Math.Max(4, trackAvailW * ratio);
        BatGradStart.Color = WpfColor.FromArgb(65, batWpfCol.R, batWpfCol.G, batWpfCol.B);
        BatGradEnd.Color = WpfColor.FromArgb(220, batWpfCol.R, batWpfCol.G, batWpfCol.B);

        if (primaryWireless != null)
        {
            BatLaptopStatText.Text = primaryWireless.Source;
            BatWirelessStatText.Text = $"{connected.Count} connected";
        }
        else
        {
            string lState = snap.LaptopCharging ? "Charging"
                : (snap.LaptopPluggedIn ? "AC"
                : (snap.LaptopRemainingMin.HasValue ? $"{snap.LaptopRemainingMin / 60}h {snap.LaptopRemainingMin % 60}m" : "Battery"));
            BatLaptopStatText.Text = snap.LaptopBatteryPct.HasValue ? $"{snap.LaptopBatteryPct.Value}% ({lState})" : "Unavailable";
            BatWirelessStatText.Text = "No wireless";
        }

        WirelessListPanel.Children.Clear();
        foreach (var dev in connected.Take(4))
            WirelessListPanel.Children.Add(BuildDeviceRow(dev));

        if (prevVis != BatteryCard.Visibility && IsVisible && _lastWidgetRect.HasValue)
            PositionNearTaskbarWidget(_lastWidgetRect.Value);
    }

    private UIElement BuildDeviceRow(WirelessBatteryDevice dev)
    {
        var dCol = dev.IsConnected
            ? TaskbarRenderer.GetBatteryColor(dev.BatteryPercent, false, false)
            : System.Drawing.Color.FromArgb(255, 148, 163, 184);
        var wCol = WpfColor.FromRgb(dCol.R, dCol.G, dCol.B);

        var row = new System.Windows.Controls.Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });

        var left = new System.Windows.Controls.StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        left.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 5,
            Height = 5,
            Fill = new SolidColorBrush(wCol),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0)
        });
        left.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = dev.Name,
            Foreground = new SolidColorBrush(dev.IsConnected
                ? WpfColor.FromRgb(226, 232, 240)
                : WpfColor.FromRgb(148, 163, 184)),
            FontSize = 11.2,
            FontWeight = dev.IsConnected ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 225,
            VerticalAlignment = VerticalAlignment.Center
        });
        row.Children.Add(left);

        var stateBadge = new System.Windows.Controls.Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(6, 0, 8, 0),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(dev.IsConnected
                ? WpfColor.FromArgb(60, wCol.R, wCol.G, wCol.B)
                : WpfColor.FromArgb(30, 148, 163, 184)),
            Background = new SolidColorBrush(dev.IsConnected
                ? WpfColor.FromArgb(26, wCol.R, wCol.G, wCol.B)
                : WpfColor.FromArgb(16, 148, 163, 184)),
            Child = new System.Windows.Controls.TextBlock
            {
                Text = dev.IsConnected ? (dev.IsCharging ? "CHARGING" : "ONLINE") : "PAIRED",
                FontSize = 8.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(wCol)
            }
        };
        System.Windows.Controls.Grid.SetColumn(stateBadge, 1);
        row.Children.Add(stateBadge);

        var pctText = new System.Windows.Controls.TextBlock
        {
            Text = $"{dev.BatteryPercent}%",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(wCol),
            MinWidth = 34,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Controls.Grid.SetColumn(pctText, 2);
        row.Children.Add(pctText);

        return row;
    }

    private static void ApplyBadgeStyle(
        System.Windows.Controls.Border badge,
        System.Windows.Controls.TextBlock textBlock,
        string text,
        WpfColor col)
    {
        textBlock.Text = text;
        textBlock.Foreground = new SolidColorBrush(col);
        badge.Background = new SolidColorBrush(WpfColor.FromArgb(26, col.R, col.G, col.B));
        badge.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(65, col.R, col.G, col.B));
    }

    private void BatTrackGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBatteryHubCard(_lastSnap);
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

        var wCol = WpfColor.FromRgb(color.R, color.G, color.B);
        dot.Fill = new SolidColorBrush(wCol);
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
        linePath.Stroke = new SolidColorBrush(wCol);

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
        SyncLayoutControls();
    }

    public void OpenLayoutSection()
    {
        LayoutCard.Visibility = Visibility.Visible;
        ResizeMoveBtn.Content = "Hide Resize & Move";
        SyncLayoutControls();
        if (IsVisible && _lastWidgetRect.HasValue)
            PositionNearTaskbarWidget(_lastWidgetRect.Value);
    }

    public void SyncLayoutControls()
    {
        _syncingLayoutSliders = true;
        try
        {
            double clampedScale = Math.Clamp(_settings.WidgetScale, 0.75, 1.40);
            ScaleSlider.Value = clampedScale;
            ScaleValueText.Text = $"{Math.Round(clampedScale * 100):0}%";

            var (curX, maxX) = _widgetWindow != null ? _widgetWindow.GetPositionBounds() : (1400, 1790);
            double ratio = _settings.UseCustomPosition
                ? Math.Clamp(_settings.CustomXRatio, 0.0, 1.0)
                : (maxX > 0 ? Math.Clamp((double)curX / maxX, 0.0, 1.0) : 0.75);
            PosSlider.Value = ratio;

            if (_settings.UseCustomPosition)
            {
                int px = (int)Math.Round(ratio * Math.Max(1, maxX));
                PosValueText.Text = $"X: {px} px";
                ApplyBadgeStyle(PosModeBadge, PosModeText, "CUSTOM", WpfColor.FromRgb(253, 224, 71));
            }
            else
            {
                PosValueText.Text = "Auto (Left of Tray)";
                ApplyBadgeStyle(PosModeBadge, PosModeText, "AUTO", WpfColor.FromRgb(110, 231, 183));
            }

            bool dragOn = _widgetWindow?.DragUnlocked ?? false;
            DragToggleBtn.Content = dragOn ? "Drag on Taskbar: ON" : "Drag on Taskbar: Off";
            DragToggleBtn.Foreground = new SolidColorBrush(dragOn
                ? WpfColor.FromRgb(110, 231, 183)
                : WpfColor.FromRgb(203, 213, 225));
        }
        finally
        {
            _syncingLayoutSliders = false;
        }
    }

    private void ToggleLayoutCard_Click(object sender, RoutedEventArgs e)
    {
        bool nextVis = LayoutCard.Visibility != Visibility.Visible;
        LayoutCard.Visibility = nextVis ? Visibility.Visible : Visibility.Collapsed;
        ResizeMoveBtn.Content = nextVis ? "Hide Resize & Move" : "Resize & Move";
        if (nextVis) SyncLayoutControls();
        if (IsVisible && _lastWidgetRect.HasValue)
            PositionNearTaskbarWidget(_lastWidgetRect.Value);
    }

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized || _syncingLayoutSliders) return;
        double snapped = Math.Round(e.NewValue * 20.0) / 20.0; // 5% steps
        _settings.WidgetScale = Math.Clamp(snapped, 0.75, 1.40);
        ScaleValueText.Text = $"{Math.Round(_settings.WidgetScale * 100):0}%";
        _settings.Save();
        SettingsChanged?.Invoke();
        if (_widgetWindow != null && IsVisible)
            PositionNearTaskbarWidget(_widgetWindow.GetScreenRect());
    }

    private void PosSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_initialized || _syncingLayoutSliders) return;
        _settings.UseCustomPosition = true;
        _settings.CustomXRatio = Math.Clamp(e.NewValue, 0.0, 1.0);
        _settings.Save();
        SettingsChanged?.Invoke();
        SyncLayoutControls();
        if (_widgetWindow != null && IsVisible)
            PositionNearTaskbarWidget(_widgetWindow.GetScreenRect());
    }

    private void ToggleDragMove_Click(object sender, RoutedEventArgs e)
    {
        if (_widgetWindow == null) return;
        _widgetWindow.DragUnlocked = !_widgetWindow.DragUnlocked;
        SyncLayoutControls();
        SettingsChanged?.Invoke();
    }

    private void SnapAutoPos_Click(object sender, RoutedEventArgs e)
    {
        _settings.UseCustomPosition = false;
        if (_widgetWindow != null) _widgetWindow.DragUnlocked = false;
        _settings.Save();
        SettingsChanged?.Invoke();
        SyncLayoutControls();
        if (_widgetWindow != null && IsVisible)
            PositionNearTaskbarWidget(_widgetWindow.GetScreenRect());
    }

    private void ResetLayout_Click(object sender, RoutedEventArgs e)
    {
        _settings.WidgetScale = 1.0;
        _settings.UseCustomPosition = false;
        if (_widgetWindow != null) _widgetWindow.DragUnlocked = false;
        _settings.Save();
        SettingsChanged?.Invoke();
        SyncLayoutControls();
        if (_widgetWindow != null && IsVisible)
            PositionNearTaskbarWidget(_widgetWindow.GetScreenRect());
    }

    private string GetThermalStatusLabel(double? tempC)
    {
        if (!tempC.HasValue) return "UNAVAILABLE";
        double t = tempC.Value;
        if (t >= _settings.CriticalTempC) return "CRITICAL";
        if (t >= _settings.WarningTempC) return "HOT";
        if (t >= 65) return "WARM";
        return "COOL";
    }

    private static string FormatTempShort(double? c, bool f) =>
        c.HasValue ? $"{Math.Round(TaskbarRenderer.ToDisplayUnit(c.Value, f)):0}°" : "--";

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
