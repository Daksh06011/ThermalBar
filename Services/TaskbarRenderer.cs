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

namespace ThermalBar.Services;

public static class TaskbarRenderer
{
    private static readonly WpfFontFamily UiFont = ResolveUiFont();

    private static WpfFontFamily ResolveUiFont()
    {
        try { return new WpfFontFamily("Segoe UI, Segoe UI Variable Text"); }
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
            string shortTag = ShortDeviceTag(primary.Name, connected.Count > 1 ? 4 : 6);
            string sub = connected.Count > 1 ? $"{shortTag} +{connected.Count - 1}" : ShortSubLabel(primary.Name);
            string lbl = connected.Count > 1 ? $"{shortTag}+{connected.Count - 1}" : shortTag;
            return (lbl, $"{primary.BatteryPercent}", sub, primary.BatteryPercent, true, primary.Kind, primary.IsCharging);
        }

        if (snap.LaptopBatteryPct.HasValue)
        {
            string sub = snap.LaptopCharging ? "Charging" : (snap.LaptopPluggedIn ? "AC" : "Battery");
            return ("BAT", $"{snap.LaptopBatteryPct.Value}", sub, snap.LaptopBatteryPct.Value, false, WirelessDeviceKind.Generic, snap.LaptopCharging || snap.LaptopPluggedIn);
        }

        return ("BT", "--", "Offline", null, false, WirelessDeviceKind.Generic, false);
    }

    private static readonly Dictionary<string, string> BrandShortMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["oneplus"] = "OP", ["realme"] = "R", ["oppo"] = "O", ["samsung"] = "SM",
        ["xiaomi"] = "XM", ["redmi"] = "RM", ["apple"] = "AP", ["airpods"] = "AP",
        ["sony"] = "SN", ["logitech"] = "LG", ["steelseries"] = "SS", ["arcticfox"] = "AF",
        ["miniso"] = "MN", ["noise"] = "NS", ["nothing"] = "NT", ["boat"] = "BT",
        ["jbl"] = "J", ["asus"] = "AS", ["razer"] = "RZ", ["hyperx"] = "HX",
        ["corsair"] = "CR", ["anker"] = "AK", ["soundcore"] = "SC", ["skullcandy"] = "SK",
        ["sennheiser"] = "SH", ["bose"] = "BS", ["beats"] = "BE", ["marshall"] = "MS",
        ["cmf"] = "CMF", ["hp"] = "HP", ["dell"] = "DL", ["lenovo"] = "LN",
    };

    private static readonly Dictionary<string, string> WordShortMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["buds"] = "B", ["bud"] = "B", ["pods"] = "P", ["pod"] = "P",
        ["pro"] = "P", ["max"] = "M", ["plus"] = "+", ["lite"] = "L",
        ["mini"] = "M", ["ultra"] = "U", ["neo"] = "N", ["tune"] = "T",
        ["wave"] = "W", ["live"] = "L", ["enco"] = "E", ["nord"] = "N",
        ["air"] = "A", ["mouse"] = "M", ["keyboard"] = "KB",
    };

    private static readonly HashSet<string> DropWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "le", "bt", "ble", "bluetooth", "wireless", "tws", "audio",
        "stereo", "headset", "headphone", "headphones", "earbuds",
        "earphones", "hands-free", "handsfree", "series", "edition", "gen"
    };

    public static string ShortDeviceTag(string name, int maxLen = 6)
    {
        if (string.IsNullOrWhiteSpace(name)) return "BT";

        string normalized = System.Text.RegularExpressions.Regex.Replace(name.Trim(), @"\bone\s+plus\b", "OnePlus", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, @"(?<=\d)bt\b", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        normalized = System.Text.RegularExpressions.Regex.Replace(normalized, @"\bair(\d+)\b", "Air $1", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        var rawTokens = normalized.Split(new[] { ' ', '-', '_', '/', '.' }, StringSplitOptions.RemoveEmptyEntries);
        bool hasBudsWord = rawTokens.Any(t => t.Equals("buds", StringComparison.OrdinalIgnoreCase) || t.Equals("bud", StringComparison.OrdinalIgnoreCase));

        var tokens = new List<string>();
        foreach (var tok in rawTokens)
        {
            if (DropWords.Contains(tok)) continue;
            if (hasBudsWord && tok.Equals("air", StringComparison.OrdinalIgnoreCase)) continue;
            tokens.Add(tok);
        }

        if (tokens.Count == 0) tokens.AddRange(rawTokens);
        if (tokens.Count == 0) return "BT";

        if (tokens.Count == 1)
        {
            string only = BrandShortMap.TryGetValue(tokens[0], out var b) ? b : tokens[0].ToUpperInvariant();
            return only.Length > maxLen ? only[..maxLen] : only;
        }

        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < tokens.Count; i++)
        {
            string tok = tokens[i];
            if (i == 0 && BrandShortMap.TryGetValue(tok, out var brandShort))
            {
                sb.Append(brandShort);
            }
            else if (WordShortMap.TryGetValue(tok, out var wordShort))
            {
                sb.Append(wordShort);
            }
            else if (tok.Any(char.IsDigit))
            {
                sb.Append(tok.ToUpperInvariant());
            }
            else if (i == tokens.Count - 1 && tok.Length <= 3)
            {
                sb.Append(tok.ToUpperInvariant());
            }
            else
            {
                sb.Append(char.ToUpperInvariant(tok[0]));
            }
        }

        string tag = sb.ToString();
        if (string.IsNullOrWhiteSpace(tag)) return "BT";
        return tag.Length > maxLen ? tag[..maxLen] : tag;
    }

    private static string ShortSubLabel(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Wireless";
        var parts = name.Split(new[] { ' ', '-' }, StringSplitOptions.RemoveEmptyEntries);
        return parts[0].Length > 10 ? parts[0][..10] : parts[0];
    }

    public static System.Drawing.Size GetLogicalSize(TaskbarStyleMode mode, int taskbarHeightLogical, bool showBattery, double widgetScale = 1.0)
    {
        int h = Math.Max(36, taskbarHeightLogical);
        double ws = Math.Clamp(widgetScale, 0.75, 1.40);
        int baseW;
        if (!showBattery)
        {
            baseW = mode switch
            {
                TaskbarStyleMode.CompactInline => 162,
                TaskbarStyleMode.ProMetrics => 204,
                _ => 136
            };
        }
        else
        {
            baseW = mode switch
            {
                TaskbarStyleMode.CompactInline => 246,
                TaskbarStyleMode.ProMetrics => 296,
                _ => 204
            };
        }
        return new System.Drawing.Size((int)Math.Round(baseW * ws), h);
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
        double ws = Math.Clamp(settings.WidgetScale, 0.75, 1.40);

        var visual = new DrawingVisual();
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);

        using (var dc = visual.RenderOpen())
        {
            double pillMarginX = 2.0;
            double basePillH = settings.StyleMode == TaskbarStyleMode.CompactInline ? 34.0 : 40.0;
            double pillH = Math.Clamp(basePillH * (0.65 + 0.35 * ws), 26.0, Math.Max(28.0, hDip - 2.0));
            double pillY = Math.Round((hDip - pillH) / 2.0);
            var pillRect = new WpfRect(pillMarginX, pillY, wDip - pillMarginX * 2, pillH);

            if (settings.ShowPillBackground || isHovered)
            {
                // High-contrast Windows 11 Fluent glass pill: rich dark slate backdrop keeps small telemetry text razor sharp
                WpfColor topFill = isLightTaskbar
                    ? WpfColor.FromArgb((byte)(isHovered ? 245 : 224), 255, 255, 255)
                    : WpfColor.FromArgb((byte)(isHovered ? 228 : 198), 13, 20, 35);
                WpfColor botFill = isLightTaskbar
                    ? WpfColor.FromArgb((byte)(isHovered ? 232 : 206), 241, 245, 249)
                    : WpfColor.FromArgb((byte)(isHovered ? 214 : 182), 7, 11, 22);

                var bgBrush = new LinearGradientBrush(topFill, botFill, new WpfPoint(0, 0), new WpfPoint(0, 1));
                bgBrush.Freeze();

                WpfColor borderCol = isLightTaskbar
                    ? WpfColor.FromArgb((byte)(isHovered ? 88 : 54), 15, 23, 42)
                    : WpfColor.FromArgb((byte)(isHovered ? 116 : 68), 255, 255, 255);
                var borderPen = new WpfPen(new SolidColorBrush(borderCol), 1.0);
                borderPen.Freeze();

                // Pixel-aligned half-pixel stroke inset so borders look razor sharp at 100% DPI
                var strokeRect = new WpfRect(pillRect.X + 0.5, pillRect.Y + 0.5, pillRect.Width - 1.0, pillRect.Height - 1.0);
                dc.DrawRoundedRectangle(bgBrush, borderPen, strokeRect, 8.0, 8.0);

                // Subtle 1px inner top sheen for depth
                if (!isLightTaskbar)
                {
                    var sheenPen = new WpfPen(new SolidColorBrush(WpfColor.FromArgb((byte)(isHovered ? 52 : 30), 255, 255, 255)), 1.0);
                    sheenPen.Freeze();
                    dc.DrawLine(sheenPen, new WpfPoint(pillRect.Left + 8, pillRect.Top + 1.5), new WpfPoint(pillRect.Right - 8, pillRect.Top + 1.5));
                }
            }

            WpfColor labelCol = isLightTaskbar ? WpfColor.FromArgb(245, 30, 41, 59) : WpfColor.FromArgb(252, 241, 245, 249);
            WpfColor mutedCol = isLightTaskbar ? WpfColor.FromArgb(230, 51, 65, 85) : WpfColor.FromArgb(245, 203, 213, 225);
            WpfColor divCol = isLightTaskbar ? WpfColor.FromArgb(48, 15, 23, 42) : WpfColor.FromArgb(52, 255, 255, 255);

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
                dc.DrawLine(divPen, new WpfPoint(dx, pillRect.Top + 7), new WpfPoint(dx, pillRect.Bottom - 7));
            }

            var col0 = new WpfRect(pillRect.Left + 3, pillRect.Top + 2, colW - 6, pillRect.Height - 4);
            var col1 = new WpfRect(pillRect.Left + colW + 3, pillRect.Top + 2, colW - 6, pillRect.Height - 4);
            var col2 = new WpfRect(pillRect.Left + colW * 2 + 3, pillRect.Top + 2, colW - 6, pillRect.Height - 4);

            var (batLbl, batNum, batSub, batPct, batWireless, batKind, batPlugged) = GetBatteryColumnData(snap);
            WpfColor batCol = ToWpfColor(GetBatteryColor(batPct, batPlugged, isLightTaskbar));

            // Scale typography cleanly while preserving readability inside taskbar height
            double ts = Math.Clamp(0.45 + 0.55 * ws, 0.86, Math.Min(1.25, (pillRect.Height - 2.0) / 36.0));

            if (settings.StyleMode == TaskbarStyleMode.CompactInline)
            {
                DrawCompactColumn(dc, col0, "CPU", cpuNum, snap.CpuTempC.HasValue ? unitStr : "", cpuCol, labelBrush, mutedBrush, dpi, ts);
                DrawCompactColumn(dc, col1, "GPU", gpuNum, gpuNum == "IDLE" || !snap.GpuTempC.HasValue ? "" : unitStr, gpuCol, labelBrush, mutedBrush, dpi, ts);
                if (hasBat)
                    DrawCompactColumn(dc, col2, batLbl, batNum, batPct.HasValue ? "%" : "", batCol, labelBrush, mutedBrush, dpi, ts);
            }
            else if (settings.StyleMode == TaskbarStyleMode.ProMetrics)
            {
                string cpuSub = snap.CpuPowerW.HasValue && snap.CpuPowerW.Value > 0.5
                    ? $"{snap.CpuLoadPct ?? 0:0}% | {snap.CpuPowerW:0}W"
                    : $"{snap.CpuLoadPct ?? 0:0}%";
                string gpuSub = snap.GpuSleeping
                    ? "Optimus"
                    : (snap.GpuPowerW.HasValue
                        ? $"{snap.GpuLoadPct ?? 0:0}% | {snap.GpuPowerW:0}W"
                        : $"{snap.GpuLoadPct ?? 0:0}%");

                DrawProColumn(dc, col0, "CPU", cpuNum, snap.CpuTempC.HasValue ? unitStr : "", cpuSub, cpuCol, labelBrush, mutedBrush, dpi, ts);
                DrawProColumn(dc, col1, "GPU", gpuNum, gpuNum == "IDLE" || !snap.GpuTempC.HasValue ? "" : unitStr, gpuSub, gpuCol, labelBrush, mutedBrush, dpi, ts);
                if (hasBat)
                    DrawProColumn(dc, col2, batLbl, batNum, batPct.HasValue ? "%" : "", batSub, batCol, labelBrush, mutedBrush, dpi, ts);
            }
            else
            {
                double? cpuRatio = snap.CpuTempC.HasValue ? Math.Clamp((snap.CpuTempC.Value - 30.0) / 68.0, 0.08, 1.0) : null;
                double? gpuRatio = snap.GpuTempC.HasValue ? Math.Clamp((snap.GpuTempC.Value - 30.0) / 68.0, 0.08, 1.0) : null;
                double? batRatio = batPct.HasValue ? Math.Clamp(batPct.Value / 100.0, 0.06, 1.0) : null;

                DrawTwoLineColumn(dc, col0, "CPU", cpuNum, snap.CpuTempC.HasValue ? unitStr : "", cpuRatio, cpuCol, labelCol, isLightTaskbar, dpi, ts);
                DrawTwoLineColumn(dc, col1, "GPU", gpuNum, gpuNum == "IDLE" || !snap.GpuTempC.HasValue ? "" : unitStr, gpuRatio, gpuCol, labelCol, isLightTaskbar, dpi, ts);
                if (hasBat)
                    DrawTwoLineColumn(dc, col2, batLbl, batNum, batPct.HasValue ? "%" : "", batRatio, batCol, labelCol, isLightTaskbar, dpi, ts);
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
        string label,
        string mainNum,
        string unitText,
        double? barRatio,
        WpfColor accentCol,
        WpfColor labelCol,
        bool isLight,
        double dpi,
        double ts)
    {
        var labelFt = MakeText(label, 9.0 * ts, FontWeights.Bold, FrozenBrush(labelCol), dpi);
        var numFt = MakeText(mainNum, 13.8 * ts, FontWeights.Bold, FrozenBrush(accentCol), dpi);
        WpfColor unitCol = WpfColor.FromArgb(235, accentCol.R, accentCol.G, accentCol.B);
        var unitFt = MakeText(unitText, 9.4 * ts, FontWeights.Bold, FrozenBrush(unitCol), dpi);

        // Top row: unified 5px status dot + crisp uppercase label across CPU, GPU, and Battery
        double topY = box.Top + 0.5;
        double dotSize = Math.Max(4.0, 5.0 * ts);
        double dotGap = 3.5 * ts;
        if (dotSize + dotGap + labelFt.Width > box.Width)
        {
            double fitScale = Math.Max(0.72, (box.Width - dotSize - dotGap) / Math.Max(1.0, labelFt.Width));
            labelFt = MakeText(label, 9.0 * ts * fitScale, FontWeights.Bold, FrozenBrush(labelCol), dpi);
        }
        double row1W = dotSize + dotGap + labelFt.Width;
        double row1X = box.Left + Math.Max(0.0, (box.Width - row1W) / 2.0);

        var dotBrush = FrozenBrush(accentCol);
        double cy = topY + labelFt.Height / 2.0;
        dc.DrawEllipse(dotBrush, null, new WpfPoint(row1X + dotSize / 2.0, cy), dotSize / 2.0, dotSize / 2.0);
        dc.DrawText(labelFt, new WpfPoint(Math.Round(row1X + dotSize + dotGap), Math.Round(topY)));

        // Middle row: Large crisp number + lighter unit suffix
        double row2W = numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 1.0 + unitFt.Width);
        double row2X = Math.Round(box.Left + (box.Width - row2W) / 2.0);
        double row2Y = Math.Round(topY + labelFt.Height - 2.0 * ts);
        dc.DrawText(numFt, new WpfPoint(row2X, row2Y));
        if (!string.IsNullOrEmpty(unitText))
        {
            dc.DrawText(unitFt, new WpfPoint(row2X + numFt.Width + 1.0, row2Y + numFt.Baseline - unitFt.Baseline));
        }

        // Bottom razor-clean 2px progress bar
        double barH = Math.Max(2.0, 2.0 * ts);
        double barW = Math.Max(14, box.Width - 14.0 * ts);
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
        double dpi,
        double ts)
    {
        var lblFt = MakeText(label, 9.4 * ts, FontWeights.Bold, labelBrush, dpi);
        var numFt = MakeText(mainNum, 13.2 * ts, FontWeights.Bold, FrozenBrush(accentCol), dpi);
        var unitFt = MakeText(unitText, 9.4 * ts, FontWeights.Bold, FrozenBrush(WpfColor.FromArgb(235, accentCol.R, accentCol.G, accentCol.B)), dpi);

        double dotD = Math.Max(4.5, 5.0 * ts);
        double dotGap = 4.0 * ts;
        double lblGap = 4.5 * ts;
        double totalW = dotD + dotGap + lblFt.Width + lblGap + numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 1.0 + unitFt.Width);
        if (totalW > box.Width)
        {
            double fit = Math.Max(0.75, box.Width / totalW);
            lblFt = MakeText(label, 9.4 * ts * fit, FontWeights.Bold, labelBrush, dpi);
            numFt = MakeText(mainNum, 13.2 * ts * fit, FontWeights.Bold, FrozenBrush(accentCol), dpi);
            unitFt = MakeText(unitText, 9.4 * ts * fit, FontWeights.Bold, FrozenBrush(WpfColor.FromArgb(235, accentCol.R, accentCol.G, accentCol.B)), dpi);
            totalW = dotD + dotGap + lblFt.Width + lblGap + numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 1.0 + unitFt.Width);
        }

        double x = Math.Round(box.Left + Math.Max(0, (box.Width - totalW) / 2.0));
        double cy = box.Top + box.Height / 2.0;

        dc.DrawEllipse(FrozenBrush(accentCol), null, new WpfPoint(x + dotD / 2.0, cy), dotD / 2.0, dotD / 2.0);
        x = Math.Round(x + dotD + dotGap);
        double numY = Math.Round(cy - numFt.Height / 2.0);
        dc.DrawText(lblFt, new WpfPoint(x, Math.Round(numY + numFt.Baseline - lblFt.Baseline)));
        x = Math.Round(x + lblFt.Width + lblGap);
        dc.DrawText(numFt, new WpfPoint(x, numY));
        if (!string.IsNullOrEmpty(unitText))
        {
            dc.DrawText(unitFt, new WpfPoint(Math.Round(x + numFt.Width + 1.0), Math.Round(numY + numFt.Baseline - unitFt.Baseline)));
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
        double dpi,
        double ts)
    {
        var lblFt = MakeText(label, 9.5 * ts, FontWeights.Bold, labelBrush, dpi);
        var numFt = MakeText(mainNum, 13.0 * ts, FontWeights.Bold, FrozenBrush(accentCol), dpi);
        var unitFt = MakeText(unitText, 9.5 * ts, FontWeights.Bold, FrozenBrush(WpfColor.FromArgb(235, accentCol.R, accentCol.G, accentCol.B)), dpi);
        var subFt = MakeText(subText, 9.5 * ts, FontWeights.SemiBold, mutedBrush, dpi);

        double dotD = Math.Max(4.5, 5.0 * ts);
        double dotGap = 4.0 * ts;
        double lblGap = 4.5 * ts;
        double row1W = dotD + dotGap + lblFt.Width + lblGap + numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 1.0 + unitFt.Width);
        if (row1W > box.Width)
        {
            double fit = Math.Max(0.75, box.Width / row1W);
            lblFt = MakeText(label, 9.5 * ts * fit, FontWeights.Bold, labelBrush, dpi);
            numFt = MakeText(mainNum, 13.0 * ts * fit, FontWeights.Bold, FrozenBrush(accentCol), dpi);
            unitFt = MakeText(unitText, 9.5 * ts * fit, FontWeights.Bold, FrozenBrush(WpfColor.FromArgb(235, accentCol.R, accentCol.G, accentCol.B)), dpi);
            row1W = dotD + dotGap + lblFt.Width + lblGap + numFt.Width + (string.IsNullOrEmpty(unitText) ? 0 : 1.0 + unitFt.Width);
        }
        if (subFt.Width > box.Width)
        {
            double fit = Math.Max(0.75, box.Width / subFt.Width);
            subFt = MakeText(subText, 9.5 * ts * fit, FontWeights.SemiBold, mutedBrush, dpi);
        }

        double rowGap = -2.5 * ts;
        double totalH = numFt.Height + rowGap + subFt.Height;
        double topY = Math.Round(box.Top + Math.Max(0.0, (box.Height - totalH) / 2.0) - 2.0);

        double x = Math.Round(box.Left + Math.Max(0, (box.Width - row1W) / 2.0));
        double lblY = Math.Round(topY + numFt.Baseline - lblFt.Baseline);
        double dotCy = lblY + lblFt.Height / 2.0;
        dc.DrawEllipse(FrozenBrush(accentCol), null, new WpfPoint(x + dotD / 2.0, dotCy), dotD / 2.0, dotD / 2.0);
        x = Math.Round(x + dotD + dotGap);
        dc.DrawText(lblFt, new WpfPoint(x, lblY));
        double numX = Math.Round(x + lblFt.Width + lblGap);
        dc.DrawText(numFt, new WpfPoint(numX, topY));
        if (!string.IsNullOrEmpty(unitText))
            dc.DrawText(unitFt, new WpfPoint(Math.Round(numX + numFt.Width + 1.0), Math.Round(topY + numFt.Baseline - unitFt.Baseline)));

        double subX = Math.Round(box.Left + Math.Max(0, (box.Width - subFt.Width) / 2.0));
        double subY = Math.Round(topY + numFt.Height + rowGap);
        dc.DrawText(subFt, new WpfPoint(subX, subY));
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
        // Same emerald -> gold -> orange -> red palette as temperature telemetry
        if (pct.Value <= 15)
            return isLight ? DColor.FromArgb(255, 220, 38, 38) : DColor.FromArgb(255, 252, 118, 118);
        if (pct.Value <= 25)
            return isLight ? DColor.FromArgb(255, 194, 65, 12) : DColor.FromArgb(255, 253, 164, 72);
        if (pct.Value <= 45)
            return isLight ? DColor.FromArgb(255, 180, 115, 0) : DColor.FromArgb(255, 253, 224, 71);
        return isLight ? DColor.FromArgb(255, 21, 128, 61) : DColor.FromArgb(255, 110, 231, 183);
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
