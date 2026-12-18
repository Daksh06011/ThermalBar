using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using ThermalBar.Models;

namespace ThermalBar.Services;

public sealed class TaskbarWidgetWindow : NativeWindow, IDisposable
{
    private readonly AppSettings _settings;
    private TelemetrySnapshot _latestSnapshot = new();
    private IntPtr _taskbarHwnd = IntPtr.Zero;
    private uint _taskbarCreatedMsg;
    private bool _isHovered;
    private bool _mouseTracking;
    private bool _hiddenForFullscreen;
    private bool _disposed;
    private bool _dragUnlocked;
    private bool _isDragging;
    private int _dragStartScreenX;
    private int _dragStartWidgetX;
    private int _currentX;
    private int _maxTravelX = 1200;

    private string _lastRenderKey = "";
    private int _lastTargetX = int.MinValue;
    private int _lastTargetY = int.MinValue;
    private int _lastWidthPx;
    private int _lastHeightPx;

    public event Action? LeftClicked;
    public event Action<Point>? RightClicked;
    public event Action? DeviceTopologyChanged;
    public event Action? PositionMoved;
    public event Action? HandleRecreated;

    private const int WM_DEVICECHANGE = 0x0219;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_SETCURSOR = 0x0020;

    public bool DragUnlocked
    {
        get => _dragUnlocked;
        set => _dragUnlocked = value;
    }

    public (int x, int maxX) GetPositionBounds() => (_currentX, _maxTravelX);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd, IntPtr hdcDst, IntPtr pptDst, ref NativeMethods.SIZE psize,
        IntPtr hdcSrc, ref NativeMethods.POINT pprSrc, int crKey, ref NativeMethods.BLENDFUNCTION pblend, int dwFlags);

    public TaskbarWidgetWindow(AppSettings settings)
    {
        _settings = settings;
        _taskbarCreatedMsg = NativeMethods.RegisterWindowMessage("TaskbarCreated");

        IntPtr tb = FindAndPrepareTaskbarParent();
        if (tb != IntPtr.Zero)
        {
            CreateWidgetHandle(tb);
            RepositionAndRender(forceRender: true);
        }
    }

    private void CreateWidgetHandle(IntPtr taskbarHwnd)
    {
        if (Handle != IntPtr.Zero)
            ReleaseHandle();

        var cp = new CreateParams
        {
            ClassName = null,
            Caption = "ThermalBarWidget",
            Style = unchecked((int)(NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE | NativeMethods.WS_CLIPSIBLINGS)),
            ExStyle = NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE,
            X = 0,
            Y = 0,
            Width = 140,
            Height = 48,
            Parent = taskbarHwnd
        };

        CreateHandle(cp);
        _taskbarHwnd = taskbarHwnd;
    }

    private IntPtr FindAndPrepareTaskbarParent()
    {
        for (int i = 0; i < 40; i++)
        {
            _taskbarHwnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (_taskbarHwnd != IntPtr.Zero) return _taskbarHwnd;
            Thread.Sleep(250);
        }
        return _taskbarHwnd;
    }

    public Rectangle GetScreenRect()
    {
        if (Handle != IntPtr.Zero && NativeMethods.GetWindowRect(Handle, out var r))
            return new Rectangle(r.Left, r.Top, r.Width, r.Height);
        return new Rectangle(0, 0, 140, 48);
    }

    public void UpdateTelemetry(TelemetrySnapshot snap)
    {
        _latestSnapshot = snap;
        RepositionAndRender(forceRender: false);
    }

    public void ForceRefresh()
    {
        _lastRenderKey = "";
        RepositionAndRender(forceRender: true);
    }

    public void RepositionAndRender(bool forceRender)
    {
        if (_disposed) return;

        IntPtr tb = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (tb == IntPtr.Zero || !NativeMethods.GetWindowRect(tb, out var tbRect) || tbRect.Height <= 0)
            return;

        bool recreated = false;
        if (Handle == IntPtr.Zero || !NativeMethods.IsWindow(Handle))
        {
            // Explorer restarted and destroyed Shell_TrayWnd children; recreate on the new taskbar
            CreateWidgetHandle(tb);
            if (Handle == IntPtr.Zero) return;
            _lastRenderKey = "";
            _lastTargetX = int.MinValue;
            _lastTargetY = int.MinValue;
            _isHovered = false;
            _mouseTracking = false;
            _hiddenForFullscreen = false;
            recreated = true;
            forceRender = true;
        }
        else if (tb != _taskbarHwnd || NativeMethods.GetParent(Handle) != tb)
        {
            _taskbarHwnd = tb;
            NativeMethods.SetParent(Handle, tb);
            forceRender = true;
        }

        if (_settings.HideInFullscreen && IsFullscreenCoveringTaskbar())
        {
            if (!_hiddenForFullscreen)
            {
                _hiddenForFullscreen = true;
                NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0,
                    NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_HIDEWINDOW);
            }
            if (recreated) HandleRecreated?.Invoke();
            return;
        }
        else if (_hiddenForFullscreen)
        {
            _hiddenForFullscreen = false;
            forceRender = true;
        }

        uint dpi = NativeMethods.GetDpiForWindow(tb);
        double scale = dpi > 0 ? dpi / 96.0 : 1.0;

        bool showBat = TaskbarRenderer.ShouldShowBatteryColumn(_latestSnapshot, _settings);
        int heightPx = tbRect.Height;
        int logicalW = TaskbarRenderer.GetLogicalSize(_settings.StyleMode, (int)Math.Round(heightPx / scale), showBat, _settings.WidgetScale).Width;
        int widthPx = Math.Max(40, (int)Math.Round(logicalW * scale));

        _maxTravelX = Math.Max(1, tbRect.Width - widthPx);
        int targetX = _settings.UseCustomPosition
            ? Math.Clamp((int)Math.Round(_settings.CustomXRatio * _maxTravelX), 0, _maxTravelX)
            : ComputeLeftOfTrayX(tb, tbRect, widthPx, scale);
        _currentX = targetX;
        int targetY = 0;

        bool needsPos = forceRender
            || targetX != _lastTargetX
            || targetY != _lastTargetY
            || widthPx != _lastWidthPx
            || heightPx != _lastHeightPx
            || !NativeMethods.IsWindowVisible(Handle)
            || NativeMethods.GetWindow(tb, NativeMethods.GW_CHILD) != Handle;

        if (needsPos)
        {
            NativeMethods.SetWindowPos(
                Handle,
                IntPtr.Zero, // HWND_TOP so it sits above DesktopWindowContentBridge
                targetX,
                targetY,
                widthPx,
                heightPx,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
            _lastTargetX = targetX;
            _lastTargetY = targetY;
        }

        bool lightTaskbar = IsLightTaskbar();
        var batData = TaskbarRenderer.GetBatteryColumnData(_latestSnapshot);
        string renderKey = string.Join("|",
            _settings.StyleMode,
            _settings.BatteryMode,
            Math.Round(_settings.WidgetScale, 2),
            showBat,
            _settings.UseFahrenheit,
            _settings.ShowPillBackground,
            _isHovered,
            lightTaskbar,
            widthPx,
            heightPx,
            TaskbarRenderer.FormatTemp(_latestSnapshot.CpuTempC, _settings.UseFahrenheit),
            TaskbarRenderer.FormatTemp(_latestSnapshot.GpuTempC, _settings.UseFahrenheit),
            _latestSnapshot.GpuSleeping,
            (int)Math.Round(_latestSnapshot.CpuLoadPct ?? 0),
            (int)Math.Round(_latestSnapshot.GpuLoadPct ?? 0),
            (int)Math.Round(_latestSnapshot.CpuPowerW ?? 0),
            (int)Math.Round(_latestSnapshot.GpuPowerW ?? 0),
            batData.label,
            batData.value,
            batData.sub,
            TaskbarRenderer.GetThermalColor(_latestSnapshot.CpuTempC, _settings, lightTaskbar).ToArgb(),
            TaskbarRenderer.GetThermalColor(_latestSnapshot.GpuTempC, _settings, lightTaskbar).ToArgb());

        if (!forceRender && renderKey == _lastRenderKey && widthPx == _lastWidthPx && heightPx == _lastHeightPx)
        {
            if (recreated) HandleRecreated?.Invoke();
            return;
        }

        _lastRenderKey = renderKey;
        _lastWidthPx = widthPx;
        _lastHeightPx = heightPx;

        var pbgra = TaskbarRenderer.RenderTaskbarPbgraBytes(
            _latestSnapshot, _settings, _isHovered, lightTaskbar, scale, widthPx, heightPx);
        PushPbgraToLayeredWindow(pbgra, widthPx, heightPx);
        if (recreated) HandleRecreated?.Invoke();
    }

    private int ComputeLeftOfTrayX(IntPtr taskbarHwnd, NativeMethods.RECT tbRect, int widthPx, double scale)
    {
        int rightBoundaryScreenX = tbRect.Right - (int)Math.Round(120 * scale);
        int centerAppsRightScreenX = tbRect.Left;

        IntPtr trayWnd = NativeMethods.FindWindowEx(taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
        if (trayWnd != IntPtr.Zero && NativeMethods.GetWindowRect(trayWnd, out var trayRect) && trayRect.Left > tbRect.Left)
            rightBoundaryScreenX = trayRect.Left;

        // Inspect all sibling child windows so we avoid WirelessBatteryWidget & centered taskbar icons!
        NativeMethods.EnumChildWindows(taskbarHwnd, (child, _) =>
        {
            if (child == Handle || !NativeMethods.IsWindowVisible(child))
                return true;

            var sb = new StringBuilder(128);
            NativeMethods.GetClassName(child, sb, sb.Capacity);
            string cls = sb.ToString();

            if (cls is "Windows.UI.Composition.DesktopWindowContentBridge"
                or "Windows.UI.Input.InputSite.WindowClass"
                or "Windows.UI.Core.CoreWindow"
                or "TrayDummySearchControl")
                return true;

            if (!NativeMethods.GetWindowRect(child, out var cr) || cr.Width <= 0 || cr.Height <= 0)
                return true;

            if (cls is "MSTaskListWClass" or "MSTaskSwWClass" or "ReBarWindow32")
            {
                // On Windows 10 ReBarWindow32 spans nearly to TrayNotifyWnd; only clamp to task list when there is room
                if (cr.Right < rightBoundaryScreenX - (int)Math.Round(24 * scale))
                    centerAppsRightScreenX = Math.Max(centerAppsRightScreenX, cr.Right);
                return true;
            }

            // Any widget anchored in the right half of the taskbar (e.g. WirelessBatteryWidget, TrayNotifyWnd)
            if (cr.Left > tbRect.Left + tbRect.Width / 2 && cr.Width < tbRect.Width / 2)
            {
                rightBoundaryScreenX = Math.Min(rightBoundaryScreenX, cr.Left);
            }
            return true;
        }, IntPtr.Zero);

        int gapPx = (int)Math.Round(_settings.RightOffsetPx * scale);
        int desiredScreenX = rightBoundaryScreenX - widthPx - gapPx;

        // Avoid stepping onto centered Start/App icons
        if (centerAppsRightScreenX > tbRect.Left && desiredScreenX < centerAppsRightScreenX + (int)Math.Round(6 * scale))
        {
            int clamped = centerAppsRightScreenX + (int)Math.Round(6 * scale);
            if (clamped + widthPx <= rightBoundaryScreenX)
                desiredScreenX = clamped;
        }

        return Math.Max(0, desiredScreenX - tbRect.Left);
    }

    private void PushPbgraToLayeredWindow(byte[] pbgraBytes, int widthPx, int heightPx)
    {
        if (Handle == IntPtr.Zero) return;

        IntPtr screenDc = NativeMethods.GetDC(IntPtr.Zero);
        IntPtr memDc = NativeMethods.CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            var bmi = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = widthPx,
                biHeight = -heightPx, // top-down DIB matches WPF CopyPixels row order
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0 // BI_RGB
            };
            hBitmap = CreateDIBSection(memDc, ref bmi, 0, out IntPtr bitsPtr, IntPtr.Zero, 0);
            if (hBitmap == IntPtr.Zero || bitsPtr == IntPtr.Zero) return;

            Marshal.Copy(pbgraBytes, 0, bitsPtr, pbgraBytes.Length);
            oldBitmap = NativeMethods.SelectObject(memDc, hBitmap);

            var size = new NativeMethods.SIZE { cx = widthPx, cy = heightPx };
            var ptSrc = new NativeMethods.POINT { X = 0, Y = 0 };
            var blend = new NativeMethods.BLENDFUNCTION
            {
                BlendOp = NativeMethods.AC_SRC_OVER,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = NativeMethods.AC_SRC_ALPHA
            };

            UpdateLayeredWindow(Handle, screenDc, IntPtr.Zero, ref size, memDc, ref ptSrc, 0, ref blend, NativeMethods.ULW_ALPHA);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(hBitmap);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static bool IsFullscreenCoveringTaskbar()
    {
        if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
        {
            if (state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN ||
                state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
                return true;
        }
        return false;
    }

    private static bool IsLightTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false);
            object? val = key?.GetValue("SystemUsesLightTheme");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (_taskbarCreatedMsg != 0 && m.Msg == _taskbarCreatedMsg)
        {
            RepositionAndRender(forceRender: true);
        }

        switch (m.Msg)
        {
            case NativeMethods.WM_NCHITTEST:
                m.Result = (IntPtr)NativeMethods.HTCLIENT;
                return;

            case WM_SETCURSOR:
                if (_dragUnlocked)
                {
                    Cursor.Current = Cursors.SizeWE;
                    m.Result = (IntPtr)1;
                    return;
                }
                break;

            case WM_LBUTTONDOWN:
                if (_dragUnlocked)
                {
                    _isDragging = true;
                    _dragStartScreenX = Cursor.Position.X;
                    _dragStartWidgetX = _currentX;
                    SetCapture(Handle);
                    return;
                }
                break;

            case NativeMethods.WM_MOUSEMOVE:
                if (_isDragging)
                {
                    int delta = Cursor.Position.X - _dragStartScreenX;
                    int nextX = Math.Clamp(_dragStartWidgetX + delta, 0, Math.Max(1, _maxTravelX));
                    _settings.UseCustomPosition = true;
                    _settings.CustomXRatio = (double)nextX / Math.Max(1, _maxTravelX);
                    RepositionAndRender(forceRender: false);
                    PositionMoved?.Invoke();
                    return;
                }
                if (!_mouseTracking)
                {
                    var tme = new NativeMethods.TRACKMOUSEEVENT
                    {
                        cbSize = Marshal.SizeOf<NativeMethods.TRACKMOUSEEVENT>(),
                        dwFlags = NativeMethods.TME_LEAVE,
                        hwndTrack = Handle
                    };
                    NativeMethods.TrackMouseEvent(ref tme);
                    _mouseTracking = true;
                }
                if (!_isHovered)
                {
                    _isHovered = true;
                    RepositionAndRender(forceRender: true);
                }
                break;

            case NativeMethods.WM_MOUSELEAVE:
                _mouseTracking = false;
                if (_isHovered)
                {
                    _isHovered = false;
                    RepositionAndRender(forceRender: true);
                }
                break;

            case NativeMethods.WM_LBUTTONUP:
                if (_isDragging)
                {
                    _isDragging = false;
                    ReleaseCapture();
                    _settings.Save();
                    PositionMoved?.Invoke();
                    return;
                }
                LeftClicked?.Invoke();
                return;

            case NativeMethods.WM_RBUTTONUP:
                RightClicked?.Invoke(Cursor.Position);
                return;

            case WM_DEVICECHANGE:
                DeviceTopologyChanged?.Invoke();
                break;

            case NativeMethods.WM_DISPLAYCHANGE:
            case NativeMethods.WM_DPICHANGED:
            case NativeMethods.WM_SETTINGCHANGE:
                RepositionAndRender(forceRender: true);
                break;
        }

        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }
}
