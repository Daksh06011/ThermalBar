using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThermalBar.Models;
using DColor = System.Drawing.Color;
using DIcon = System.Drawing.Icon;
using WpfBrush = System.Windows.Media.Brush;
using WpfColor = System.Windows.Media.Color;
using WpfFontFamily = System.Windows.Media.FontFamily;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;
using WpfSize = System.Windows.Size;

namespace ThermalBar.Services;

public static class TaskbarRenderer
{
    private static readonly WpfFontFamily UiFont = ResolveUiFont();

    private static WpfFontFamily ResolveUiFont()
    {
        try { return new WpfFontFamily("Segoe UI Variable Text, Segoe UI"); }
        catch { return new WpfFontFamily("Segoe UI"); }
    }

    public static bool ShouldShowBatteryColumn(TelemetrySnapshot snap, AppSettings settings)
    {
        if (settings.BatteryMode == BatteryDisplayMode.Off)
            return false;
        if (settings.BatteryMode == BatteryDisplayMode.WirelessOnly)
            return snap.WirelessDevices.Any(d => d.IsConnected);
        return snap.WirelessDevices.Any(d => d.IsConnected) || snap.LaptopBatteryPct.HasValue;
    }

    public static (string label, string value, string sub, int? pct, bool isWireless, WirelessDeviceKind kind, bool charging)
        GetBatteryColumnData(TelemetrySnapshot snap)
    {
        var connected = snap.WirelessDevices.Where(d => d.IsConnected).ToList();
        if (connected.Count > 0)
        {
            var primary = connected.OrderBy(d => d.BatteryPercent).First();
            string shortName = ShortDeviceTag(primary.Name);
            string sub = connected.Count > 1 ? $"{shortName} +{connected.Count - 1}" : shortName;
            string lbl = primary.Kind switch
            {
                WirelessDeviceKind.Mouse => "MOUSE",
                WirelessDeviceKind.Audio => "AUDIO",
                WirelessDeviceKind.Controller => "PAD",
                WirelessDeviceKind.Keyboard => "KEYB",
                _ => "BT"
            };
            if (connected.Count > 1) lbl = $"BT·{connected.Count}";
            return (lbl, $"{primary.BatteryPercent}", sub, primary.BatteryPercent, true, primary.Kind, primary.IsCharging);
        }

        if (snap.LaptopBatteryPct.HasValue)
        {
            string sub = snap.LaptopCharging ? "Charging" : (snap.LaptopPluggedIn ? "AC" : "Battery");
            return ("BAT", $"{snap.LaptopBatteryPct.Value}", sub, snap.LaptopBatteryPct.Value, false, WirelessDeviceKind.Generic, snap.LaptopCharging || snap.LaptopPluggedIn);
        }

        return ("BT", "--", "Offline", null, false, WirelessDeviceKind.Generic, false);
    }

    private static string ShortDeviceTag(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Wireless";
        var parts = name.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        return parts[0].Length > 10 ? parts[0][..10] : parts[0];
    }

    public static System.Drawing.Size GetLogicalSize(TaskbarStyleMode mode, int taskbarHeightLogical, bool showBattery)
    {
        int h = Math.Max(36, taskbarHeightLogical);
        if (!showBattery)
        {
            return mode switch
            {
                TaskbarStyleMode.CompactInline => new System.Drawing.Size(148, h),
                TaskbarStyleMode.ProMetrics => new System.Drawing.Size(176, h),
                _ => new System.Drawing.Size(128, h)
            };
        }

        return mode switch
        {
            TaskbarStyleMode.CompactInline => new System.Drawing.Size(224, h),
            TaskbarStyleMode.ProMetrics => new System.Drawing.Size(268, h),
            _ => new System.Drawing.Size(190, h)
        };
    }

    public static byte[] RenderTaskbarPbgraBytes(
        TelemetrySnapshot snap,
        AppSettings settings,
        bool isHovered,
        bool isLightTaskbar,
        double scale,
        int widthPx,
        int heightPx)
    {
        double wDip = widthPx / scale;
        double hDip = heightPx / scale;
        double dpi = 96.0 * scale;

        var visual = new DrawingVisual();
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);

        using (var dc = visual.RenderOpen())
        {
            double pillMarginX = 2.0;
            double pillH = settings.StyleMode == TaskbarStyleMode.CompactInline
                ? Math.Min(hDip - 12.0, 32.0)
                : Math.Min(hDip - 8.0, 38.0);
            pillH = Math.Max(26.0, pillH);
            double pillY = Math.Round((hDip - pillH) / 2.0);
            var pillRect = new WpfRect(pillMarginX, pillY, wDip - pillMarginX * 2, pillH);

            if (settings.ShowPillBackground || isHovered)
            {
                // Sleek Windows 11 native Fluent glass pill: subtly darker translucent slate + crisp specular top highlight
                WpfColor topFill = isLightTaskbar
                    ? WpfColor.FromArgb((byte)(isHovered ? 225 : 190), 252, 253, 255)
                    : WpfColor.FromArgb((byte)(isHovered ? 158 : 112), 11, 17, 30);
                WpfColor botFill = isLightTaskbar
                    ? WpfColor.FromArgb((byte)(isHovered ? 205 : 168), 238, 242, 248)
                    : WpfColor.FromArgb((byte)(isHovered ? 140 : 94), 6, 10, 20);

                var bgBrush = new LinearGradientBrush(topFill, botFill, new WpfPoint(0, 0), new WpfPoint(0, 1));
                bgBrush.Freeze();

                WpfColor borderCol = isLightTaskbar
                    ? WpfColor.FromArgb((byte)(isHovered ? 72 : 42), 15, 23, 42)
                    : WpfColor.FromArgb((byte)(isHovered ? 92 : 44), 255, 255, 255);
                var borderPen = new WpfPen(new SolidColorBrush(borderCol), 1.0);
                borderPen.Freeze();

                // Pixel-aligned half-pixel stroke inset so borders look razor sharp at 100% DPI
                var strokeRect = new WpfRect(pillRect.X + 0.5, pillRect.Y + 0.5, pillRect.Width - 1.0, pillRect.Height - 1.0);
                dc.DrawRoundedRectangle(bgBrush, borderPen, strokeRect, 7.0, 7.0);

                // Subtle 1px inner top sheen for depth
                if (!isLightTaskbar)
                {
                    var sheenPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb((byte)(isHovered ? 46 : 26), 255, 255, 255)), 1.0);
                    sheenPen.Freeze();
                    dc.DrawLine(sheenPen, new WpfPoint(pillRect.Left + 8, pillRect.Top + 1.5), new WpfPoint(pillRect.Right - 8, pillRect.Top + 1.5));
                }
            }

            WpfColor labelCol = isLightTaskbar ? WpfColor.FromArgb(225, 51, 65, 85) : WpfColor.FromArgb(228, 214, 224, 238);
            WpfColor mutedCol = isLightTaskbar ? WpfColor.FromArgb(185, 71, 85, 105) : WpfColor.FromArgb(190, 158, 174, 198);
            WpfColor divCol = isLightTaskbar ? WpfColor.FromArgb(44, 15, 23, 42) : WpfColor.FromArgb(42, 255, 255, 255);

            var labelBrush = FrozenBrush(labelCol);
            var mutedBrush = FrozenBrush(mutedCol);

            WpfColor cpuCol = ToWpfColor(GetThermalColor(snap.CpuTempC, settings, isLightTaskbar));
            WpfColor gpuCol = snap.GpuSleeping
                ? mutedCol
                : ToWpfColor(GetThermalColor(snap.GpuTempC, settings, isLightTaskbar));

            string unitStr = settings.UseFahrenheit ? "°F" : "°C";
            string cpuNum = snap.CpuTempC.HasValue ? $"{Math.Round(ToDisplayUnit(snap.CpuTempC.Value, settings.UseFahrenheit)):0}" : "--";
            string gpuNum = snap.GpuSleeping && !snap.GpuTempC.HasValue
                ? "IDLE"
                : (snap.GpuTempC.HasValue ? $"{Math.Round(ToDisplayUnit(snap.GpuTempC.Value, settings.UseFahrenheit)):0}" : "--");

            bool hasBat = ShouldShowBatteryColumn(snap, settings);
            int cols = hasBat ? 3 : 2;
            double colW = pillRect.Width / cols;

            var divPen = new WpfPen(FrozenBrush(divCol), 1.0);
            divPen.Freeze();
            for (int c = 1; c < cols; c++)
            {
                double dx = Math.Round(pillRect.Left + colW * c) + 0.5;
                dc.DrawLine(divPen, new WpfPoint(dx, pillRect.Top + 8), new WpfPoint(dx, pillRect.Bottom - 8));
            }

            var col0 = new WpfRect(pillRect.Left + 2, pillRect.Top + 2, colW - 4, pillRect.Height - 4);
            var col1 = new WpfRect(pillRect.Left + colW + 2, pillRect.Top + 2, colW - 4, pillRect.Height - 4);
            var col2 = new WpfRect(pillRect.Left + colW * 2 + 2, pillRect.Top + 2, colW - 4, pillRect.Height - 4);

            var (batLbl, batNum, batSub, batPct, batWireless, batKind, batPlugged) = GetBatteryColumnData(snap);
            WpfColor batCol = ToWpfColor(GetBatteryColor(batPct, batPlugged, isLightTaskbar));

            if (settings.StyleMode == TaskbarStyleMode.CompactInline)
            {
                DrawCompactColumn(dc, col0, "CPU", cpuNum, snap.CpuTempC.HasValue ? unitStr : "", cpuCol, labelBrush, mutedBrush, dpi);
                DrawCompactColumn(dc, col1, "GPU", gpuNum, gpuNum == "IDLE" || !snap.GpuTempC.HasValue ? "" : unitStr, gpuCol, labelBrush, mutedBrush, dpi);
                if (hasBat)
                    DrawCompactColumn(dc, col2, batLbl, batNum, batPct.HasValue ? "%" : "", batCol, labelBrush, mutedBrush, dpi);
            }
            else if (settings.StyleMode == TaskbarStyleMode.ProMetrics)
            {
                string cpuSub = snap.CpuPowerW.HasValue && snap.CpuPowerW.Value > 0.5
                    ? $"{snap.CpuLoadPct ?? 0:0}% · {snap.CpuPowerW:0}W"
                    : $"{snap.CpuLoadPct ?? 0:0}%";
                string gpuSub = snap.GpuSleeping
                    ? "Optimus"
                    : (snap.GpuPowerW.HasValue
                        ? $"{snap.GpuLoadPct ?? 0:0}% · {snap.GpuPowerW:0}W"
                        : $"{snap.GpuLoadPct ?? 0:0}%");

                DrawProColumn(dc, col0, "CPU", cpuNum, snap.CpuTempC.HasValue ? unitStr : "", cpuSub, cpuCol, labelBrush, mutedBrush, dpi);
                DrawProColumn(dc, col1, "GPU", gpuNum, gpuNum == "IDLE" || !snap.GpuTempC.HasValue ? "" : unitStr, gpuSub, gpuCol, labelBrush, mutedBrush, dpi);
                if (hasBat)
                    DrawProColumn(dc, col2, batLbl, batNum, batPct.HasValue ? "%" : "", batSub, batCol, labelBrush, mutedBrush, dpi);
            }
            else
            {
                double? cpuRatio = snap.CpuTempC.HasValue ? Math.Clamp((snap.CpuTempC.Value - 30.0) / 68.0, 0.08, 1.0) : null;
                double? gpuRatio = snap.GpuTempC.HasValue ? Math.Clamp((snap.GpuTempC.Value - 30.0) / 68.0, 0.08, 1.0) : null;
                double? batRatio = batPct.HasValue ? Math.Clamp(batPct.Value / 100.0, 0.06, 1.0) : null;

                DrawTwoLineColumn(dc, col0, 0, "CPU", cpuNum, snap.CpuTempC.HasValue ? unitStr : "", cpuRatio, cpuCol, labelCol, isLightTaskbar, WirelessDeviceKind.Generic, dpi);
                DrawTwoLineColumn(dc, col1, 1, "GPU", gpuNum, gpuNum == "IDLE" || !snap.GpuTempC.HasValue ? "" : unitStr, gpuRatio, gpuCol, labelCol, isLightTaskbar, WirelessDeviceKind.Generic, dpi);
                if (hasBat)
                    DrawTwoLineColumn(dc, col2, 2, batLbl, batNum, batPct.HasValue ? "%" : "", batRatio, batCol, labelCol, isLightTaskbar, batKind, dpi);
            }
        }

        var rtb = new RenderTargetBitmap(widthPx, heightPx, dpi, dpi, PixelFormats.Pbgra32);
        rtb.Render(visual);
        var bytes = new byte[widthPx * heightPx * 4];
        rtb.CopyPixels(bytes, widthPx * 4, 0);
        return bytes;
    }

    private static void DrawTwoLineColumn(
        DrawingContext dc,
        WpfRect box,
        int kindIndex, // 0=CPU, 1=GPU, 2=Battery/Wireless
        string label,
        string mainNum,
        string unitText,
        double? barRatio,
        WpfColor accentCol,
        WpfColor labelCol,
        bool isLight,
        WirelessDeviceKind devKind,
        double dpi)
    {
        var labelFt = MakeText(label, 8.2, FontWeights.Bold, FrozenBrush(labelCol), dpi);
        var numFt = MakeText(mainNum, 13.5, FontWeights.Bold, FrozenBrush(accentCol), dpi);
        WpfColor unitCol = WpfColor.FromArgb(205, accentCol.R, accentCol.G, accentCol.B);
        var unitFt = MakeText(unitText, 9.2, FontWeights.SemiBold, FrozenBrush(unitCol), dpi);

        // Top row: crisp thermal dot or micro glyph + uppercase label
        double topY = box.Top + 0.5;
        double dotSize = 5.0;
        double iconSpace = kindIndex == 2 ? 9.5 : dotSize;
        double row1W = iconSpace + 3.5 + labelFt.Width;
        double row1X = box.Left + (box.Width - row1W) / 2.0;

        if (kindIndex == 2)
        {
            DrawCrispDeviceGlyph(dc, new WpfRect(row1X, topY + (labelFt.Height - 8.5) / 2.0, 9.0, 8.5), labelCol, accentCol, devKind);
        }
        else
        {
            var dotBrush = FrozenBrush(accentCol);
            double cy = topY + labelFt.Height / 2.0;
            dc.DrawEllipse(dotBrush, null, new WpfPoint(row1X + dotSize / 2.0, cy), dotSize / 2.0, dotSize / 2.0);
        }
        dc.DrawText(labelFt, new WpfPoint(Math.Round(row1X + iconSpace + 3.5), Math.Round(topY)));

        // Middle row: Large crisp number + lighter unit suffix
        double row2W = numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 1.0 + unitFt.Width);
        double row2X = Math.Round(box.Left + (box.Width - row2W) / 2.0);
        double row2Y = Math.Round(topY + labelFt.Height - 2.0);
        dc.DrawText(numFt, new WpfPoint(row2X, row2Y));
        if (!string.IsNullOrEmpty(unitText))
        {
            dc.DrawText(unitFt, new WpfPoint(row2X + numFt.Width + 1.0, row2Y + numFt.Baseline - unitFt.Baseline));
        }

        // Bottom razor-clean 2px progress bar
        double barH = 2.0;
        double barW = Math.Max(14, box.Width - 14.0);
        double barX = Math.Round(box.Left + (box.Width - barW) / 2.0);
        double barY = Math.Round(box.Bottom - barH - 0.5);

        WpfColor trackCol = isLight ? WpfColor.FromArgb(35, 15, 23, 42) : WpfColor.FromArgb(42, 255, 255, 255);
        dc.DrawRoundedRectangle(FrozenBrush(trackCol), null, new WpfRect(barX, barY, barW, barH), 1.0, 1.0);

        if (barRatio.HasValue)
        {
            double fw = Math.Max(3.0, Math.Round(barW * barRatio.Value));
            dc.DrawRoundedRectangle(FrozenBrush(accentCol), null, new WpfRect(barX, barY, fw, barH), 1.0, 1.0);
        }
    }

    private static void DrawCompactColumn(
        DrawingContext dc,
        WpfRect box,
        string label,
        string mainNum,
        string unitText,
        WpfColor accentCol,
        WpfBrush labelBrush,
        WpfBrush mutedBrush,
        double dpi)
    {
        var lblFt = MakeText(label, 8.5, FontWeights.Bold, labelBrush, dpi);
        var numFt = MakeText(mainNum, 12.0, FontWeights.Bold, FrozenBrush(accentCol), dpi);
        var unitFt = MakeText(unitText, 8.8, FontWeights.SemiBold, FrozenBrush(WpfColor.FromArgb(205, accentCol.R, accentCol.G, accentCol.B)), dpi);

        double dotD = 5.0;
        double totalW = dotD + 4.0 + lblFt.Width + 4.0 + numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 0.8 + unitFt.Width);
        double x = Math.Round(box.Left + Math.Max(0, (box.Width - totalW) / 2.0));
        double cy = box.Top + box.Height / 2.0;

        dc.DrawEllipse(FrozenBrush(accentCol), null, new WpfPoint(x + dotD / 2.0, cy), dotD / 2.0, dotD / 2.0);
        x += dotD + 4.0;
        dc.DrawText(lblFt, new WpfPoint(x, Math.Round(cy - lblFt.Height / 2.0 + 0.5)));
        x += lblFt.Width + 4.0;
        double numY = Math.Round(cy - numFt.Height / 2.0);
        dc.DrawText(numFt, new WpfPoint(x, numY));
        if (!string.IsNullOrEmpty(unitText))
        {
            dc.DrawText(unitFt, new WpfPoint(x + numFt.Width + 0.8, numY + numFt.Baseline - unitFt.Baseline));
        }
    }

    private static void DrawProColumn(
        DrawingContext dc,
        WpfRect box,
        string label,
        string mainNum,
        string unitText,
        string subText,
        WpfColor accentCol,
        WpfBrush labelBrush,
        WpfBrush mutedBrush,
        double dpi)
    {
        var lblFt = MakeText(label, 8.2, FontWeights.Bold, labelBrush, dpi);
        var numFt = MakeText(mainNum, 12.0, FontWeights.Bold, FrozenBrush(accentCol), dpi);
        var unitFt = MakeText(unitText, 8.8, FontWeights.SemiBold, FrozenBrush(WpfColor.FromArgb(205, accentCol.R, accentCol.G, accentCol.B)), dpi);
        var subFt = MakeText(subText, 8.2, FontWeights.Normal, mutedBrush, dpi);

        double row1W = lblFt.Width + 4.0 + numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 0.8 + unitFt.Width);
        double row1X = Math.Round(box.Left + Math.Max(0, (box.Width - row1W) / 2.0));
        double topY = Math.Round(box.Top + 1.5);

        dc.DrawText(lblFt, new WpfPoint(row1X, Math.Round(topY + numFt.Baseline - lblFt.Baseline)));
        double numX = row1X + lblFt.Width + 4.0;
        dc.DrawText(numFt, new WpfPoint(numX, topY));
        if (!string.IsNullOrEmpty(unitText))
            dc.DrawText(unitFt, new WpfPoint(numX + numFt.Width + 0.8, topY + numFt.Baseline - unitFt.Baseline));

        double subX = Math.Round(box.Left + Math.Max(0, (box.Width - subFt.Width) / 2.0));
        dc.DrawText(subFt, new WpfPoint(subX, Math.Round(topY + numFt.Height - 1.5)));
    }

    private static void DrawCrispDeviceGlyph(DrawingContext dc, WpfRect r, WpfColor strokeCol, WpfColor fillCol, WirelessDeviceKind kind)
    {
        var pen = new WpfPen(FrozenBrush(strokeCol), 1.0);
        pen.Freeze();

        if (kind == WirelessDeviceKind.Mouse)
        {
            var body = new WpfRect(Math.Round(r.X + 2) + 0.5, Math.Round(r.Y) + 0.5, 5.0, 8.0);
            dc.DrawRoundedRectangle(null, pen, body, 2.2, 2.2);
            dc.DrawLine(pen, new WpfPoint(body.X + 2.5, body.Y + 1.5), new WpfPoint(body.X + 2.5, body.Y + 3.5));
            return;
        }
        if (kind == WirelessDeviceKind.Audio)
        {
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(new WpfPoint(r.X + 1.5, r.Y + 5.5), false, false);
                ctx.ArcTo(new WpfPoint(r.X + 7.5, r.Y + 5.5), new WpfSize(3.0, 3.5), 0, false, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
            dc.DrawRoundedRectangle(FrozenBrush(fillCol), null, new WpfRect(r.X + 0.5, r.Y + 4.5, 2.0, 3.5), 0.8, 0.8);
            dc.DrawRoundedRectangle(FrozenBrush(fillCol), null, new WpfRect(r.X + 6.5, r.Y + 4.5, 2.0, 3.5), 0.8, 0.8);
            return;
        }

        // Crisp battery outline + filled cell
        var bat = new WpfRect(Math.Round(r.X) + 0.5, Math.Round(r.Y + 1.5) + 0.5, 7.0, 5.0);
        dc.DrawRoundedRectangle(null, pen, bat, 1.0, 1.0);
        dc.DrawRectangle(FrozenBrush(strokeCol), null, new WpfRect(bat.Right + 0.5, bat.Y + 1.5, 1.2, 2.2));
        dc.DrawRectangle(FrozenBrush(fillCol), null, new WpfRect(bat.X + 1.2, bat.Y + 1.2, 4.6, 2.6));
    }

    private static FormattedText MakeText(string text, double emSize, FontWeight weight, WpfBrush brush, double dpi)
    {
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(UiFont, FontStyles.Normal, weight, FontStretches.Normal),
            emSize,
            brush,
            dpi / 96.0);
    }

    private static SolidColorBrush FrozenBrush(WpfColor c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static WpfColor ToWpfColor(DColor c) => WpfColor.FromArgb(c.A, c.R, c.G, c.B);

    public static DIcon CreateTrayBadgeIcon(double? cpuC, double? gpuC, AppSettings settings)
    {
        const int sz = 32;
        using var bmp = new System.Drawing.Bitmap(sz, sz, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = System.Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(DColor.Transparent);

        double maxT = Math.Max(cpuC ?? 0, gpuC ?? 0);
        DColor accent = GetThermalColor(maxT > 0 ? maxT : null, settings, isLight: false);

        using (var bgBrush = new System.Drawing.SolidBrush(DColor.FromArgb(240, 15, 22, 36)))
        using (var borderPen = new System.Drawing.Pen(accent, 2f))
        {
            g.FillRectangle(bgBrush, 1, 1, sz - 2, sz - 2);
            g.DrawRectangle(borderPen, 1, 1, sz - 2, sz - 2);
        }

        string top = cpuC.HasValue ? $"{Math.Round(ToDisplayUnit(cpuC.Value, settings.UseFahrenheit)):0}" : "--";
        string bot = gpuC.HasValue ? $"{Math.Round(ToDisplayUnit(gpuC.Value, settings.UseFahrenheit)):0}" : "--";

        using var font = new System.Drawing.Font("Segoe UI", 10.5f, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
        using var sf = new System.Drawing.StringFormat { Alignment = System.Drawing.StringAlignment.Center };
        using var cBrush = new System.Drawing.SolidBrush(GetThermalColor(cpuC, settings, false));
        using var gBrush = new System.Drawing.SolidBrush(GetThermalColor(gpuC, settings, false));

        g.DrawString(top, font, cBrush, new System.Drawing.RectangleF(0, 2, sz, 14), sf);
        g.DrawString(bot, font, gBrush, new System.Drawing.RectangleF(0, 16, sz, 14), sf);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tmp = DIcon.FromHandle(hIcon);
            return (DIcon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static DColor GetBatteryColor(int? pct, bool pluggedOrCharging, bool isLight)
    {
        if (!pct.HasValue)
            return isLight ? DColor.FromArgb(180, 71, 85, 105) : DColor.FromArgb(210, 180, 196, 218);
        if (pct.Value <= 20)
            return isLight ? DColor.FromArgb(255, 220, 38, 38) : DColor.FromArgb(255, 252, 118, 118);
        if (pct.Value <= 40)
            return isLight ? DColor.FromArgb(255, 180, 115, 0) : DColor.FromArgb(255, 253, 224, 71);
        return pluggedOrCharging
            ? (isLight ? DColor.FromArgb(255, 2, 132, 199) : DColor.FromArgb(255, 103, 232, 249))
            : (isLight ? DColor.FromArgb(255, 21, 128, 61) : DColor.FromArgb(255, 110, 231, 183));
    }

    public static DColor GetThermalColor(double? tempC, AppSettings settings, bool isLight)
    {
        if (!tempC.HasValue)
            return isLight ? DColor.FromArgb(180, 71, 85, 105) : DColor.FromArgb(210, 180, 196, 218);

        double t = tempC.Value;
        if (t >= settings.CriticalTempC)
            return isLight ? DColor.FromArgb(255, 220, 38, 38) : DColor.FromArgb(255, 252, 118, 118);
        if (t >= settings.WarningTempC)
            return isLight ? DColor.FromArgb(255, 194, 65, 12) : DColor.FromArgb(255, 253, 164, 72);
        if (t >= 65)
            return isLight ? DColor.FromArgb(255, 180, 115, 0) : DColor.FromArgb(255, 253, 224, 71);
        return isLight ? DColor.FromArgb(255, 21, 128, 61) : DColor.FromArgb(255, 110, 231, 183);
    }

    public static string FormatTemp(double? tempC, bool fahrenheit)
    {
        if (!tempC.HasValue) return "--°";
        double val = ToDisplayUnit(tempC.Value, fahrenheit);
        return $"{Math.Round(val):0}°{(fahrenheit ? "F" : "C")}";
    }

    public static double ToDisplayUnit(double celsius, bool fahrenheit) =>
        fahrenheit ? (celsius * 9.0 / 5.0) + 32.0 : celsius;
}
