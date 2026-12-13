using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using ThermalBar.Models;

namespace ThermalBar.Services;

public static class TaskbarRenderer
{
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
            // Pick lowest connected wireless battery so low battery is never hidden
            var primary = connected.OrderBy(d => d.BatteryPercent).First();
            string shortName = ShortDeviceTag(primary.Name);
            string sub = connected.Count > 1 ? $"{shortName} +{connected.Count - 1}" : shortName;
            string lbl = connected.Count > 1 ? $"BT·{connected.Count}" : "BT";
            return (lbl, $"{primary.BatteryPercent}%", sub, primary.BatteryPercent, true, primary.Kind, primary.IsCharging);
        }

        if (snap.LaptopBatteryPct.HasValue)
        {
            string sub = snap.LaptopCharging ? "Charging" : (snap.LaptopPluggedIn ? "AC" : "Battery");
            return ("BAT", $"{snap.LaptopBatteryPct.Value}%", sub, snap.LaptopBatteryPct.Value, false, WirelessDeviceKind.Generic, snap.LaptopCharging || snap.LaptopPluggedIn);
        }

        return ("BAT", "--%", "Offline", null, false, WirelessDeviceKind.Generic, false);
    }

    private static string ShortDeviceTag(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Wireless";
        var parts = name.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        return parts[0].Length > 10 ? parts[0][..10] : parts[0];
    }

    public static Size GetLogicalSize(TaskbarStyleMode mode, int taskbarHeightLogical, bool showBattery)
    {
        int h = Math.Max(36, taskbarHeightLogical);
        if (!showBattery)
        {
            return mode switch
            {
                TaskbarStyleMode.CompactInline => new Size(146, h),
                TaskbarStyleMode.ProMetrics => new Size(176, h),
                _ => new Size(124, h)
            };
        }

        return mode switch
        {
            TaskbarStyleMode.CompactInline => new Size(214, h),
            TaskbarStyleMode.ProMetrics => new Size(268, h),
            _ => new Size(182, h)
        };
    }

    public static Bitmap RenderTaskbarWidgetSized(
        TelemetrySnapshot snap,
        AppSettings settings,
        bool isHovered,
        bool isLightTaskbar,
        double scale,
        int widthPx,
        int heightPx)
    {
        var bmp = new Bitmap(widthPx, heightPx, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        // AntiAliasGridFit prevents ClearType subpixel fringes on transparent layered bitmaps
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        float s = (float)scale;

        int pillMarginX = (int)Math.Round(2 * s);
        int pillH = settings.StyleMode == TaskbarStyleMode.CompactInline
            ? Math.Min(heightPx - (int)Math.Round(10 * s), (int)Math.Round(34 * s))
            : Math.Min(heightPx - (int)Math.Round(6 * s), (int)Math.Round(40 * s));
        pillH = Math.Max(26, pillH);
        int pillY = (heightPx - pillH) / 2;
        var pillRect = new RectangleF(pillMarginX, pillY, widthPx - pillMarginX * 2, pillH);

        if (settings.ShowPillBackground || isHovered)
        {
            using var path = CreateRoundedRect(pillRect, 8f * s);
            Color topFill = isLightTaskbar
                ? Color.FromArgb(isHovered ? 215 : 178, 252, 253, 255)
                : Color.FromArgb(isHovered ? 168 : 132, 16, 24, 40);
            Color botFill = isLightTaskbar
                ? Color.FromArgb(isHovered ? 195 : 156, 238, 242, 248)
                : Color.FromArgb(isHovered ? 148 : 108, 8, 12, 22);
            using var brush = new LinearGradientBrush(pillRect, topFill, botFill, LinearGradientMode.Vertical);
            g.FillPath(brush, path);

            Color border = isLightTaskbar
                ? Color.FromArgb(isHovered ? 75 : 44, 15, 23, 42)
                : Color.FromArgb(isHovered ? 96 : 52, 255, 255, 255);
            using var pen = new Pen(border, Math.Max(1f, 1f * s));
            g.DrawPath(pen, path);
        }

        Color labelColor = isLightTaskbar
            ? Color.FromArgb(230, 51, 65, 85)
            : Color.FromArgb(235, 226, 232, 240);
        Color mutedColor = isLightTaskbar
            ? Color.FromArgb(190, 71, 85, 105)
            : Color.FromArgb(205, 165, 180, 203);
        Color dividerColor = isLightTaskbar
            ? Color.FromArgb(46, 15, 23, 42)
            : Color.FromArgb(52, 255, 255, 255);

        Color cpuColor = GetThermalColor(snap.CpuTempC, settings, isLightTaskbar);
        Color gpuColor = snap.GpuSleeping
            ? mutedColor
            : GetThermalColor(snap.GpuTempC, settings, isLightTaskbar);

        string cpuTempStr = FormatTemp(snap.CpuTempC, settings.UseFahrenheit);
        string gpuTempStr = snap.GpuSleeping && !snap.GpuTempC.HasValue
            ? "IDLE"
            : FormatTemp(snap.GpuTempC, settings.UseFahrenheit);

        bool hasBat = ShouldShowBatteryColumn(snap, settings);
        int cols = hasBat ? 3 : 2;
        float colW = pillRect.Width / cols;

        using (var divPen = new Pen(dividerColor, Math.Max(1f, 1f * s)))
        {
            float padY = pillRect.Height * 0.20f;
            for (int c = 1; c < cols; c++)
            {
                float dx = pillRect.Left + colW * c;
                g.DrawLine(divPen, dx, pillRect.Top + padY, dx, pillRect.Bottom - padY);
            }
        }

        var col0 = new RectangleF(pillRect.Left + 2 * s, pillRect.Top + 2 * s, colW - 3.5f * s, pillRect.Height - 4 * s);
        var col1 = new RectangleF(pillRect.Left + colW + 1.5f * s, pillRect.Top + 2 * s, colW - 3.5f * s, pillRect.Height - 4 * s);
        var col2 = new RectangleF(pillRect.Left + colW * 2 + 1.5f * s, pillRect.Top + 2 * s, colW - 3.5f * s, pillRect.Height - 4 * s);

        var (batLbl, batVal, batSub, batPct, batWireless, batKind, batPlugged) = GetBatteryColumnData(snap);
        Color batColor = GetBatteryColor(batPct, batPlugged, isLightTaskbar);

        if (settings.StyleMode == TaskbarStyleMode.CompactInline)
        {
            DrawCompactColumn(g, col0, "CPU", cpuTempStr, cpuColor, labelColor, s);
            DrawCompactColumn(g, col1, "GPU", gpuTempStr, gpuColor, labelColor, s);
            if (hasBat)
                DrawCompactColumn(g, col2, batLbl, batVal, batColor, labelColor, s);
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

            DrawProColumn(g, col0, "CPU", cpuTempStr, cpuSub, cpuColor, labelColor, mutedColor, s);
            DrawProColumn(g, col1, "GPU", gpuTempStr, gpuSub, gpuColor, labelColor, mutedColor, s);
            if (hasBat)
                DrawProColumn(g, col2, batLbl, batVal, batSub, batColor, labelColor, mutedColor, s);
        }
        else
        {
            DrawTwoLineNativeColumn(g, col0, 0, "CPU", cpuTempStr,
                snap.CpuTempC.HasValue ? Math.Clamp((snap.CpuTempC.Value - 30.0) / 68.0, 0.08, 1.0) : null,
                cpuColor, labelColor, isLightTaskbar, WirelessDeviceKind.Generic, false, s);

            DrawTwoLineNativeColumn(g, col1, 1, "GPU", gpuTempStr,
                snap.GpuTempC.HasValue ? Math.Clamp((snap.GpuTempC.Value - 30.0) / 68.0, 0.08, 1.0) : null,
                gpuColor, labelColor, isLightTaskbar, WirelessDeviceKind.Generic, false, s);

            if (hasBat)
            {
                DrawTwoLineNativeColumn(g, col2, 2, batLbl, batVal,
                    batPct.HasValue ? Math.Clamp(batPct.Value / 100.0, 0.06, 1.0) : null,
                    batColor, labelColor, isLightTaskbar, batKind, batWireless, s);
            }
        }

        return bmp;
    }

    private static void DrawTwoLineNativeColumn(
        Graphics g,
        RectangleF box,
        int kindIndex, // 0=CPU, 1=GPU, 2=Battery/Wireless
        string title,
        string valueText,
        double? barRatio,
        Color valueColor,
        Color labelColor,
        bool isLight,
        WirelessDeviceKind batKind,
        bool isWireless,
        float s)
    {
        using var fontLabel = CreateBestFont(8.4f * s, FontStyle.Bold);
        using var fontVal = CreateBestFont(12.4f * s, FontStyle.Bold);
        using var labelBrush = new SolidBrush(labelColor);
        using var valBrush = new SolidBrush(valueColor);

        float iconSize = 8.5f * s;
        float topY = box.Top + 1.0f * s;
        var labelSize = g.MeasureString(title, fontLabel);
        float groupW = iconSize + 2.5f * s + labelSize.Width;
        float groupX = box.Left + (box.Width - groupW) / 2f;

        var iconRect = new RectangleF(groupX, topY + (labelSize.Height - iconSize) / 2f, iconSize, iconSize);
        if (kindIndex == 0)
            DrawCpuIcon(g, iconRect, labelColor, s);
        else if (kindIndex == 1)
            DrawGpuIcon(g, iconRect, labelColor, s);
        else
            DrawBatteryOrDeviceIcon(g, iconRect, labelColor, valueColor, batKind, isWireless, s);

        g.DrawString(title, fontLabel, labelBrush, groupX + iconSize + 2.0f * s, topY);

        using var sf = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Near
        };
        float valY = topY + labelSize.Height - 2.0f * s;
        var valRect = new RectangleF(box.Left, valY, box.Width, box.Bottom - valY - 3 * s);
        g.DrawString(valueText, fontVal, valBrush, valRect, sf);

        float barH = Math.Max(2.2f, 2.2f * s);
        float barW = box.Width - 10 * s;
        float barX = box.Left + 5 * s;
        float barY = box.Bottom - barH - 0.5f * s;
        var trackRect = new RectangleF(barX, barY, barW, barH);
        Color trackColor = isLight ? Color.FromArgb(35, 15, 23, 42) : Color.FromArgb(46, 255, 255, 255);
        using (var trackPath = CreateRoundedRect(trackRect, barH / 2f))
        using (var trackBrush = new SolidBrush(trackColor))
            g.FillPath(trackBrush, trackPath);

        if (barRatio.HasValue)
        {
            var fillRect = new RectangleF(barX, barY, (float)(barW * barRatio.Value), barH);
            using var fillPath = CreateRoundedRect(fillRect, barH / 2f);
            using var fillBrush = new SolidBrush(valueColor);
            g.FillPath(fillBrush, fillPath);
        }
    }

    private static void DrawCompactColumn(
        Graphics g,
        RectangleF box,
        string label,
        string valueText,
        Color valueColor,
        Color labelColor,
        float s)
    {
        using var fontLabel = CreateBestFont(8.5f * s, FontStyle.Bold);
        using var fontVal = CreateBestFont(11.4f * s, FontStyle.Bold);
        using var labelBrush = new SolidBrush(labelColor);
        using var valBrush = new SolidBrush(valueColor);
        using var dotBrush = new SolidBrush(valueColor);

        float dotSize = 5f * s;
        var lSz = g.MeasureString(label, fontLabel);
        var tSz = g.MeasureString(valueText, fontVal);
        float totalW = dotSize + 2.8f * s + lSz.Width + 1.2f * s + tSz.Width;
        float startX = box.Left + Math.Max(0, (box.Width - totalW) / 2f);

        float cy = box.Top + box.Height / 2f;
        g.FillEllipse(dotBrush, startX, cy - dotSize / 2f, dotSize, dotSize);
        g.DrawString(label, fontLabel, labelBrush, startX + dotSize + 2.2f * s, cy - lSz.Height / 2f + 0.5f * s);
        g.DrawString(valueText, fontVal, valBrush, startX + dotSize + 2.2f * s + lSz.Width + 0.4f * s, cy - tSz.Height / 2f);
    }

    private static void DrawProColumn(
        Graphics g,
        RectangleF box,
        string label,
        string valueText,
        string subText,
        Color valueColor,
        Color labelColor,
        Color mutedColor,
        float s)
    {
        using var fontLabel = CreateBestFont(8.4f * s, FontStyle.Bold);
        using var fontVal = CreateBestFont(11.0f * s, FontStyle.Bold);
        using var fontSub = CreateBestFont(7.9f * s, FontStyle.Regular);
        using var labelBrush = new SolidBrush(labelColor);
        using var valBrush = new SolidBrush(valueColor);
        using var subBrush = new SolidBrush(mutedColor);

        float topY = box.Top + 1.5f * s;
        var lSz = g.MeasureString(label, fontLabel);
        var tSz = g.MeasureString(valueText, fontVal);
        float row1W = lSz.Width + 2f * s + tSz.Width;
        float row1X = box.Left + Math.Max(0, (box.Width - row1W) / 2f);

        g.DrawString(label, fontLabel, labelBrush, row1X, topY + (tSz.Height - lSz.Height) / 2f);
        g.DrawString(valueText, fontVal, valBrush, row1X + lSz.Width + 1.8f * s, topY);

        using var sf = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Near,
            Trimming = StringTrimming.EllipsisCharacter
        };
        float subY = topY + tSz.Height - 1.5f * s;
        g.DrawString(subText, fontSub, subBrush, new RectangleF(box.Left, subY, box.Width, box.Bottom - subY), sf);
    }

    public static Icon CreateTrayBadgeIcon(double? cpuC, double? gpuC, AppSettings settings)
    {
        const int sz = 32;
        using var bmp = new Bitmap(sz, sz, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        double maxT = Math.Max(cpuC ?? 0, gpuC ?? 0);
        Color accent = GetThermalColor(maxT > 0 ? maxT : null, settings, isLight: false);

        using (var bgPath = CreateRoundedRect(new RectangleF(1, 1, sz - 2, sz - 2), 6))
        using (var bgBrush = new SolidBrush(Color.FromArgb(240, 15, 22, 36)))
        using (var borderPen = new Pen(accent, 2f))
        {
            g.FillPath(bgBrush, bgPath);
            g.DrawPath(borderPen, bgPath);
        }

        string top = cpuC.HasValue ? $"{Math.Round(ToDisplayUnit(cpuC.Value, settings.UseFahrenheit)):0}" : "--";
        string bot = gpuC.HasValue ? $"{Math.Round(ToDisplayUnit(gpuC.Value, settings.UseFahrenheit)):0}" : "--";

        using var font = CreateBestFont(10.5f, FontStyle.Bold);
        using var sf = new StringFormat { Alignment = StringAlignment.Center };
        using var cBrush = new SolidBrush(GetThermalColor(cpuC, settings, false));
        using var gBrush = new SolidBrush(GetThermalColor(gpuC, settings, false));

        g.DrawString(top, font, cBrush, new RectangleF(0, 2, sz, 14), sf);
        g.DrawString(bot, font, gBrush, new RectangleF(0, 16, sz, 14), sf);

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static void DrawCpuIcon(Graphics g, RectangleF r, Color color, float s)
    {
        using var pen = new Pen(color, Math.Max(1.1f, 1.15f * s));
        var inner = new RectangleF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.22f, r.Width * 0.56f, r.Height * 0.56f);
        g.DrawRectangle(pen, inner.X, inner.Y, inner.Width, inner.Height);

        float cx = r.X + r.Width / 2f;
        float cy = r.Y + r.Height / 2f;
        g.DrawLine(pen, cx, r.Top, cx, inner.Top);
        g.DrawLine(pen, cx, inner.Bottom, cx, r.Bottom);
        g.DrawLine(pen, r.Left, cy, inner.Left, cy);
        g.DrawLine(pen, inner.Right, cy, r.Right, cy);
    }

    private static void DrawGpuIcon(Graphics g, RectangleF r, Color color, float s)
    {
        using var pen = new Pen(color, Math.Max(1.1f, 1.15f * s));
        var body = new RectangleF(r.X + r.Width * 0.08f, r.Y + r.Height * 0.20f, r.Width * 0.84f, r.Height * 0.60f);
        g.DrawRectangle(pen, body.X, body.Y, body.Width, body.Height);
        float fanD = Math.Min(body.Width, body.Height) * 0.56f;
        g.DrawEllipse(pen, body.X + body.Width * 0.16f, body.Y + (body.Height - fanD) / 2f, fanD, fanD);
        g.DrawLine(pen, body.Right - body.Width * 0.22f, body.Top + 1.5f * s, body.Right - body.Width * 0.22f, body.Bottom - 1.5f * s);
    }

    private static void DrawBatteryOrDeviceIcon(
        Graphics g,
        RectangleF r,
        Color labelColor,
        Color fillAccent,
        WirelessDeviceKind kind,
        bool isWireless,
        float s)
    {
        using var pen = new Pen(labelColor, Math.Max(1.1f, 1.1f * s));
        if (isWireless && kind == WirelessDeviceKind.Audio)
        {
            g.DrawArc(pen, r.X + r.Width * 0.14f, r.Y + r.Height * 0.14f, r.Width * 0.72f, r.Height * 0.72f, 180, 180);
            g.DrawRectangle(pen, r.X + r.Width * 0.10f, r.Y + r.Height * 0.48f, r.Width * 0.20f, r.Height * 0.36f);
            g.DrawRectangle(pen, r.X + r.Width * 0.70f, r.Y + r.Height * 0.48f, r.Width * 0.20f, r.Height * 0.36f);
            return;
        }
        if (isWireless && kind == WirelessDeviceKind.Mouse)
        {
            var mBody = new RectangleF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.08f, r.Width * 0.56f, r.Height * 0.84f);
            using var path = CreateRoundedRect(mBody, 2.2f * s);
            g.DrawPath(pen, path);
            g.DrawLine(pen, r.X + r.Width * 0.5f, mBody.Top + 1.5f * s, r.X + r.Width * 0.5f, mBody.Top + mBody.Height * 0.42f);
            return;
        }

        // Crisp horizontal battery glyph
        var batRect = new RectangleF(r.X + r.Width * 0.06f, r.Y + r.Height * 0.22f, r.Width * 0.78f, r.Height * 0.56f);
        g.DrawRectangle(pen, batRect.X, batRect.Y, batRect.Width, batRect.Height);
        using (var nubBrush = new SolidBrush(labelColor))
            g.FillRectangle(nubBrush, batRect.Right + 0.5f * s, r.Y + r.Height * 0.36f, r.Width * 0.12f, r.Height * 0.28f);
        using (var innerBrush = new SolidBrush(fillAccent))
            g.FillRectangle(innerBrush, batRect.X + 1.6f * s, batRect.Y + 1.6f * s, Math.Max(1f, batRect.Width - 3.2f * s), Math.Max(1f, batRect.Height - 3.2f * s));
    }

    public static Color GetBatteryColor(int? pct, bool pluggedOrCharging, bool isLight)
    {
        if (!pct.HasValue)
            return isLight ? Color.FromArgb(180, 71, 85, 105) : Color.FromArgb(210, 180, 196, 218);
        if (pct.Value <= 20)
            return isLight ? Color.FromArgb(255, 220, 38, 38) : Color.FromArgb(255, 252, 118, 118);
        if (pct.Value <= 40)
            return isLight ? Color.FromArgb(255, 180, 115, 0) : Color.FromArgb(255, 253, 224, 71);
        return pluggedOrCharging
            ? (isLight ? Color.FromArgb(255, 2, 132, 199) : Color.FromArgb(255, 103, 232, 249))
            : (isLight ? Color.FromArgb(255, 21, 128, 61) : Color.FromArgb(255, 110, 231, 183));
    }

    public static Color GetThermalColor(double? tempC, AppSettings settings, bool isLight)
    {
        if (!tempC.HasValue)
            return isLight ? Color.FromArgb(180, 71, 85, 105) : Color.FromArgb(210, 180, 196, 218);

        double t = tempC.Value;
        if (t >= settings.CriticalTempC)
            return isLight ? Color.FromArgb(255, 220, 38, 38) : Color.FromArgb(255, 252, 118, 118);
        if (t >= settings.WarningTempC)
            return isLight ? Color.FromArgb(255, 194, 65, 12) : Color.FromArgb(255, 253, 164, 72);
        if (t >= 65)
            return isLight ? Color.FromArgb(255, 180, 115, 0) : Color.FromArgb(255, 253, 224, 71);
        return isLight ? Color.FromArgb(255, 21, 128, 61) : Color.FromArgb(255, 110, 231, 183);
    }

    public static string FormatTemp(double? tempC, bool fahrenheit)
    {
        if (!tempC.HasValue) return "--°";
        double val = ToDisplayUnit(tempC.Value, fahrenheit);
        return $"{Math.Round(val):0}°{(fahrenheit ? "F" : "C")}";
    }

    public static double ToDisplayUnit(double celsius, bool fahrenheit) =>
        fahrenheit ? (celsius * 9.0 / 5.0) + 32.0 : celsius;

    private static Font CreateBestFont(float pxSize, FontStyle style)
    {
        try
        {
            return new Font("Segoe UI Variable Text", pxSize, style, GraphicsUnit.Pixel);
        }
        catch
        {
            return new Font("Segoe UI", pxSize, style, GraphicsUnit.Pixel);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Max(1f, radius * 2f);
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;

        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
