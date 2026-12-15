using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ThermalBar Universal Setup")]
[assembly: AssemblyProduct("ThermalBar")]
[assembly: AssemblyVersion("1.3.1.0")]
[assembly: AssemblyFileVersion("1.3.1.0")]

namespace ThermalBarSetup
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            // Enable TLS 1.2 on Windows 10/11 .NET 4.8 for Microsoft/GitHub HTTPS downloads
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }

    internal sealed class SetupForm : Form
    {
        private readonly string _installDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "ThermalBar");

        private readonly Label _lblDotNetState;
        private readonly Label _lblVcState;
        private readonly Label _lblPawnState;
        private readonly Label _lblHcState;

        private readonly CheckBox _chkPawnIo;
        private readonly CheckBox _chkHeadsetCtrl;
        private readonly CheckBox _chkAutoStart;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkLaunch;

        private readonly Button _btnInstall;
        private readonly Button _btnCancel;
        private readonly Label _lblStatus;
        private readonly ProgressBar _progress;

        private bool _hasDotNet10;
        private bool _hasVcRedist;
        private bool _hasPawnIo;
        private bool _hasHeadsetCtrl;

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern int SendMessage(IntPtr hWnd, int Msg, int wParam, int lParam);

        public SetupForm()
        {
            Text = "ThermalBar Setup";
            ClientSize = new Size(476, 488);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(13, 19, 31);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5f);
            DoubleBuffered = true;

            var card = new Panel { Dock = DockStyle.Fill };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(Color.FromArgb(52, 65, 88), 1f))
                    e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            };
            Controls.Add(card);

            var lblTitle = new Label
            {
                Text = "ThermalBar Setup",
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = Color.FromArgb(248, 250, 252),
                Location = new Point(24, 20),
                AutoSize = true
            };
            var lblBadge = new Label
            {
                Text = "v1.3.1 Universal",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(110, 231, 183),
                BackColor = Color.FromArgb(20, 62, 52),
                Location = new Point(222, 26),
                Padding = new Padding(7, 2, 7, 2),
                AutoSize = true
            };
            var lblSub = new Label
            {
                Text = "Universal Taskbar CPU/GPU Temp & Wireless Battery Installer",
                Font = new Font("Segoe UI", 9.2f),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(26, 54),
                Size = new Size(424, 20),
                UseMnemonic = false
            };

            // System Resources Card
            var resBox = CreateCardPanel(24, 86, 428, 134);
            var lblResHdr = MakeSectionLabel("SYSTEM RESOURCES (AUTO-INSTALLED IF MISSING)", 14, 10);
            _lblDotNetState = MakeResourceRow(resBox, ".NET 10 Desktop Runtime (x64)", 34);
            _lblVcState = MakeResourceRow(resBox, "Visual C++ 2015-2022 Runtime (x64)", 58);
            _lblPawnState = MakeResourceRow(resBox, "PawnIO Kernel Sensor Driver (Intel/AMD)", 82);
            _lblHcState = MakeResourceRow(resBox, "HeadsetControl Wireless Audio Driver", 106);
            resBox.Controls.Add(lblResHdr);

            // Install Options Card
            var optBox = CreateCardPanel(24, 232, 428, 160);
            var lblOptHdr = MakeSectionLabel("INSTALL LOCATION & OPTIONS", 14, 10);
            var lblPath = new Label
            {
                Text = _installDir,
                Font = new Font("Segoe UI", 8.6f),
                ForeColor = Color.FromArgb(165, 180, 203),
                Location = new Point(14, 27),
                Size = new Size(400, 18)
            };

            _chkPawnIo = MakeCheck("Install PawnIO driver if missing (Intel & AMD CPU temps)", true, 50);
            _chkHeadsetCtrl = MakeCheck("Install HeadsetControl (2.4 GHz wireless headsets)", true, 72);
            _chkAutoStart = MakeCheck("Start automatically with Windows", true, 94);
            _chkStartMenu = MakeCheck("Create Start Menu shortcut", true, 114);
            _chkDesktop = MakeCheck("Create Desktop shortcut", false, 134);

            _chkLaunch = new CheckBox
            {
                Text = "Launch after install",
                Checked = true,
                Location = new Point(24, 400),
                Size = new Size(165, 22),
                ForeColor = Color.FromArgb(203, 213, 225),
                BackColor = Color.Transparent
            };

            optBox.Controls.AddRange(new Control[]
            {
                lblOptHdr, lblPath, _chkPawnIo, _chkHeadsetCtrl, _chkAutoStart, _chkStartMenu, _chkDesktop
            });

            _lblStatus = new Label
            {
                Text = "Scanning system resources...",
                Font = new Font("Segoe UI", 8.9f),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(24, 424),
                Size = new Size(428, 18)
            };

            _progress = new ProgressBar
            {
                Location = new Point(24, 448),
                Size = new Size(202, 8),
                Style = ProgressBarStyle.Continuous
            };

            _btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(236, 434),
                Size = new Size(78, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5f),
                Cursor = Cursors.Hand
            };
            _btnCancel.FlatAppearance.BorderSize = 1;
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 85);
            _btnCancel.Click += delegate(object s, EventArgs e) { Close(); };

            _btnInstall = new Button
            {
                Text = "Install Now",
                Location = new Point(322, 434),
                Size = new Size(130, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(16, 185, 129),
                ForeColor = Color.FromArgb(10, 18, 28),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += async delegate(object s, EventArgs e) { await RunInstallAsync(); };

            card.Controls.AddRange(new Control[]
            {
                lblTitle, lblBadge, lblSub, resBox, optBox, _chkLaunch, _lblStatus, _progress, _btnCancel, _btnInstall
            });

            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    ReleaseCapture();
                    SendMessage(Handle, 0xA1, 0x2, 0);
                }
            };
            Shown += async delegate(object s, EventArgs e)
            {
                Activate();
                BringToFront();
                await RefreshSystemProbeAsync();
            };
        }

        private static Panel CreateCardPanel(int x, int y, int w, int h)
        {
            var p = new Panel
            {
                Location = new Point(x, y),
                Size = new Size(w, h),
                BackColor = Color.FromArgb(22, 30, 46)
            };
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(44, 56, 78), 1f))
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            return p;
        }

        private static Label MakeSectionLabel(string text, int x, int y)
        {
            return new Label
            {
                Text = text,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(x, y),
                AutoSize = true,
                UseMnemonic = false
            };
        }

        private static Label MakeResourceRow(Panel parent, string label, int y)
        {
            var left = new Label
            {
                Text = label,
                Font = new Font("Segoe UI", 8.9f),
                ForeColor = Color.FromArgb(226, 232, 240),
                Location = new Point(14, y),
                Size = new Size(275, 19)
            };
            var right = new Label
            {
                Text = "Checking...",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(292, y),
                Size = new Size(122, 19),
                TextAlign = ContentAlignment.MiddleRight
            };
            parent.Controls.Add(left);
            parent.Controls.Add(right);
            return right;
        }

        private CheckBox MakeCheck(string text, bool checkedByDefault, int y)
        {
            return new CheckBox
            {
                Text = text,
                Checked = checkedByDefault,
                Location = new Point(14, y),
                Size = new Size(402, 20),
                Font = new Font("Segoe UI", 8.9f),
                ForeColor = Color.FromArgb(226, 232, 240),
                BackColor = Color.Transparent,
                UseMnemonic = false
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1, round = 2;
            DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }

        private async Task RefreshSystemProbeAsync()
        {
            await Task.Run(delegate
            {
                _hasDotNet10 = CheckDotNet10Installed();
                _hasVcRedist = CheckVcRedistInstalled();
                _hasPawnIo = CheckPawnIoInstalled();
                _hasHeadsetCtrl = FindExistingHeadsetControl() != null;
            });

            SetResBadge(_lblDotNetState, _hasDotNet10, "Auto-Install");
            SetResBadge(_lblVcState, _hasVcRedist, "Auto-Install");
            SetResBadge(_lblPawnState, _hasPawnIo, "Auto-Install");
            SetResBadge(_lblHcState, _hasHeadsetCtrl, "Auto-Download");

            bool anyMissing = !_hasDotNet10 || !_hasVcRedist || !_hasPawnIo || !_hasHeadsetCtrl;
            _lblStatus.Text = anyMissing
                ? "Missing resources marked in amber will be installed automatically."
                : "All prerequisites detected! Ready for instant installation.";
        }

        private static void SetResBadge(Label lbl, bool ok, string missingText)
        {
            lbl.Text = ok ? "Installed" : missingText;
            lbl.ForeColor = ok ? Color.FromArgb(110, 231, 183) : Color.FromArgb(253, 224, 71);
        }

        private async Task RunInstallAsync()
        {
            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;

            try
            {
                UpdateStep(10, "Stopping running instances...");
                await Task.Run(delegate { StopExistingProcesses(); });

                if (!_hasVcRedist)
                {
                    UpdateStep(25, "Installing Visual C++ x64 Runtime...");
                    await Task.Run(delegate { EnsureVcRedistInstalled(); });
                    _hasVcRedist = CheckVcRedistInstalled();
                    SetResBadge(_lblVcState, _hasVcRedist, "Failed");
                }

                if (!_hasDotNet10)
                {
                    UpdateStep(45, "Installing .NET 10 Desktop Runtime (x64)...");
                    await Task.Run(delegate { EnsureDotNet10Installed(); });
                    _hasDotNet10 = CheckDotNet10Installed();
                    SetResBadge(_lblDotNetState, _hasDotNet10, "Required");
                    if (!_hasDotNet10)
                        throw new InvalidOperationException(".NET 10 Desktop Runtime install did not finish. Check internet.");
                }

                if (_chkPawnIo.Checked && !_hasPawnIo)
                {
                    UpdateStep(65, "Installing PawnIO CPU sensor driver...");
                    await Task.Run(delegate { EnsurePawnIoInstalled(); });
                    _hasPawnIo = CheckPawnIoInstalled();
                    SetResBadge(_lblPawnState, _hasPawnIo, "Skipped");
                }

                UpdateStep(80, "Installing ThermalBar application files...");
                string targetExe = Path.Combine(_installDir, "ThermalBar.exe");
                await Task.Run(delegate
                {
                    Directory.CreateDirectory(_installDir);
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ThermalBar.exe"))
                    {
                        if (s == null) throw new InvalidOperationException("Embedded payload missing.");
                        using (var fs = new FileStream(targetExe, FileMode.Create, FileAccess.Write))
                            s.CopyTo(fs);
                    }
                    WriteUninstaller(_installDir);
                });

                if (_chkHeadsetCtrl.Checked)
                {
                    UpdateStep(90, "Ensuring Wireless Headset driver (HeadsetControl)...");
                    await Task.Run(delegate { EnsureHeadsetControlInstalled(_installDir); });
                    _hasHeadsetCtrl = FindExistingHeadsetControl() != null;
                    SetResBadge(_lblHcState, _hasHeadsetCtrl, "Offline skip");
                }

                UpdateStep(96, "Configuring shortcuts and Windows Apps registration...");
                await Task.Run(delegate { ConfigureIntegration(targetExe); });

                UpdateStep(100, "ThermalBar installed cleanly!");
                _lblStatus.ForeColor = Color.FromArgb(110, 231, 183);

                if (_chkLaunch.Checked)
                    Process.Start(new ProcessStartInfo(targetExe) { UseShellExecute = true });

                await Task.Delay(800);
                Close();
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Color.FromArgb(252, 165, 165);
                _lblStatus.Text = "Error: " + ex.Message;
                _btnInstall.Enabled = true;
                _btnCancel.Enabled = true;
            }
        }

        private void UpdateStep(int pct, string msg)
        {
            _progress.Value = Math.Max(0, Math.Min(100, pct));
            _lblStatus.ForeColor = Color.FromArgb(203, 213, 225);
            _lblStatus.Text = msg;
        }

        private static bool CheckDotNet10Installed()
        {
            try
            {
                string sharedDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    "dotnet", "shared", "Microsoft.WindowsDesktop.App");
                if (Directory.Exists(sharedDir))
                {
                    foreach (var d in Directory.GetDirectories(sharedDir, "10.*"))
                    {
                        if (File.Exists(Path.Combine(d, "PresentationFramework.dll")))
                            return true;
                    }
                }
            }
            catch { }

            try
            {
                var psi = new ProcessStartInfo("dotnet", "--list-runtimes")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true
                };
                using (var p = Process.Start(psi))
                {
                    string outTxt = p != null ? p.StandardOutput.ReadToEnd() : "";
                    if (p != null) p.WaitForExit(3000);
                    if (outTxt.Contains("Microsoft.WindowsDesktop.App 10."))
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static bool CheckVcRedistInstalled()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64", false))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("Installed");
                        if (v is int && (int)v == 1) return true;
                    }
                }
            }
            catch { }
            return false;
        }

        private static bool CheckPawnIoInstalled()
        {
            try
            {
                if (Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PawnIO")))
                    return true;
                using (var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO", false))
                {
                    if (k != null) return true;
                }
            }
            catch { }
            return false;
        }

        private string FindExistingHeadsetControl()
        {
            string local = Path.Combine(_installDir, "headsetcontrol.exe");
            if (File.Exists(local)) return local;
            string bh = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "BatteryHub", "headsetcontrol.exe");
            return File.Exists(bh) ? bh : null;
        }

        private static void EnsureVcRedistInstalled()
        {
            if (TryWingetInstall("Microsoft.VCRedist.2015+.x64") && CheckVcRedistInstalled())
                return;

            string tmp = Path.Combine(Path.GetTempPath(), "vc_redist_tb.x64.exe");
            if (DownloadFile("https://aka.ms/vs/17/release/vc_redist.x64.exe", tmp))
                RunElevatedOrWait(tmp, "/install /quiet /norestart", false);
        }

        private static void EnsureDotNet10Installed()
        {
            if (TryWingetInstall("Microsoft.DotNet.DesktopRuntime.10") && CheckDotNet10Installed())
                return;

            string url = ResolveDotNet10DesktopUrl();
            string tmp = Path.Combine(Path.GetTempPath(), "windowsdesktop-runtime-10-win-x64.exe");
            if (DownloadFile(url, tmp))
                RunElevatedOrWait(tmp, "/install /quiet /norestart", true);
        }

        private static string ResolveDotNet10DesktopUrl()
        {
            const string fallback = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.16/windowsdesktop-runtime-10.0.16-win-x64.exe";
            try
            {
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "ThermalBar-Setup");
                    string json = wc.DownloadString("https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json");
                    var m = Regex.Match(json, @"https://[^""']+windowsdesktop-runtime-10\.[0-9.]+-win-x64\.exe");
                    if (m.Success) return m.Value;
                }
            }
            catch { }
            return fallback;
        }

        private static void EnsurePawnIoInstalled()
        {
            if (TryWingetInstall("namazso.PawnIO") && CheckPawnIoInstalled())
                return;

            string tmp = Path.Combine(Path.GetTempPath(), "PawnIO_setup.exe");
            if (DownloadFile("https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe", tmp))
                RunElevatedOrWait(tmp, "-install -silent", true);
        }

        private void EnsureHeadsetControlInstalled(string installDir)
        {
            string dst = Path.Combine(installDir, "headsetcontrol.exe");
            if (File.Exists(dst)) return;

            string bh = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "BatteryHub", "headsetcontrol.exe");
            if (File.Exists(bh))
            {
                File.Copy(bh, dst, true);
                return;
            }

            DownloadFile("https://github.com/Sapd/HeadsetControl/releases/latest/download/headsetcontrol-windows-x86_64.exe", dst);
        }

        private static bool TryWingetInstall(string id)
        {
            try
            {
                var psi = new ProcessStartInfo(
                    "winget",
                    "install --id " + id + " --exact --silent --accept-package-agreements --accept-source-agreements")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(180000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        private static bool DownloadFile(string url, string dest)
        {
            try
            {
                using (var wc = new WebClient())
                {
                    wc.Headers.Add("User-Agent", "ThermalBar-Setup");
                    wc.DownloadFile(url, dest);
                }
                return File.Exists(dest) && new FileInfo(dest).Length > 10000;
            }
            catch { return false; }
        }

        private static void RunElevatedOrWait(string exe, string args, bool requireAdmin)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args)
                {
                    UseShellExecute = requireAdmin,
                    CreateNoWindow = !requireAdmin
                };
                if (requireAdmin) psi.Verb = "runas";
                using (var p = Process.Start(psi))
                {
                    if (p != null) p.WaitForExit(240000);
                }
            }
            catch { }
        }

        private static void StopExistingProcesses()
        {
            foreach (var name in new[] { "ThermalBar", "BatteryHub" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        if (!p.HasExited)
                        {
                            p.CloseMainWindow();
                            if (!p.WaitForExit(400)) p.Kill();
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
        }

        private void ConfigureIntegration(string exePath)
        {
            bool hasScheduledTask = ScheduledTaskExists();
            using (var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (runKey != null)
                {
                    if (_chkAutoStart.Checked && !hasScheduledTask)
                        runKey.SetValue("ThermalBar", "\"" + exePath + "\" --startup");
                    else
                        runKey.DeleteValue("ThermalBar", false);
                }
            }

            if (_chkAutoStart.Checked && hasScheduledTask)
            {
                RunElevatedOrWait("schtasks", "/create /tn ThermalBar /tr \"\\\"" + exePath + "\\\" --startup\" /sc ONLOGON /rl HIGHEST /f", false);
            }
            else if (!_chkAutoStart.Checked && hasScheduledTask)
            {
                RunElevatedOrWait("schtasks", "/delete /tn ThermalBar /f", false);
            }

            string startMenuDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "ThermalBar");
            if (_chkStartMenu.Checked)
            {
                Directory.CreateDirectory(startMenuDir);
                CreateShortcut(Path.Combine(startMenuDir, "ThermalBar.lnk"), exePath);
            }

            if (_chkDesktop.Checked)
            {
                string desktopLnk = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ThermalBar.lnk");
                CreateShortcut(desktopLnk, exePath);
            }

            string uninstallCmd = Path.Combine(_installDir, "Uninstall-ThermalBar.cmd");
            using (var uninstKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\ThermalBar"))
            {
                uninstKey.SetValue("DisplayName", "ThermalBar - Taskbar Temp & Battery Monitor");
                uninstKey.SetValue("DisplayVersion", "1.3.1");
                uninstKey.SetValue("Publisher", "Daksh06011");
                uninstKey.SetValue("InstallLocation", _installDir);
                uninstKey.SetValue("DisplayIcon", exePath);
                uninstKey.SetValue("UninstallString", "\"" + uninstallCmd + "\"");
                uninstKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                uninstKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        private static bool ScheduledTaskExists()
        {
            try
            {
                var psi = new ProcessStartInfo("schtasks", "/query /tn ThermalBar")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit(3000);
                        return p.ExitCode == 0;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void WriteUninstaller(string dir)
        {
            string cmd = "@echo off\r\n" +
                         "taskkill /IM ThermalBar.exe /F >nul 2>&1\r\n" +
                         "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run\" /v ThermalBar /f >nul 2>&1\r\n" +
                         "reg delete \"HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\ThermalBar\" /f >nul 2>&1\r\n" +
                         "schtasks /delete /tn ThermalBar /f >nul 2>&1\r\n" +
                         "rmdir /S /Q \"%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\ThermalBar\" >nul 2>&1\r\n" +
                         "del /Q \"%USERPROFILE%\\Desktop\\ThermalBar.lnk\" >nul 2>&1\r\n" +
                         "powershell -NoProfile -WindowStyle Hidden -Command \"Start-Sleep 2; Remove-Item -LiteralPath '" + dir.Replace("'", "''") + "' -Recurse -Force -ErrorAction SilentlyContinue\"\r\n";
            File.WriteAllText(Path.Combine(dir, "Uninstall-ThermalBar.cmd"), cmd);
        }

        private static void CreateShortcut(string lnkPath, string targetExe)
        {
            string workDir = Path.GetDirectoryName(targetExe) ?? "";
            string ps = "$s=(New-Object -ComObject WScript.Shell).CreateShortcut('" + lnkPath.Replace("'", "''") + "');" +
                        "$s.TargetPath='" + targetExe.Replace("'", "''") + "';" +
                        "$s.WorkingDirectory='" + workDir.Replace("'", "''") + "';" +
                        "$s.Save()";
            var psi = new ProcessStartInfo("powershell", "-NoProfile -Command \"" + ps + "\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using (var p = Process.Start(psi))
            {
                if (p != null) p.WaitForExit(4000);
            }
        }
    }
}
