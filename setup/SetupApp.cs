using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("ThermalBar Setup")]
[assembly: AssemblyProduct("ThermalBar")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace ThermalBarSetup
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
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

        private readonly CheckBox _chkAutoStart;
        private readonly CheckBox _chkStartMenu;
        private readonly CheckBox _chkDesktop;
        private readonly CheckBox _chkLaunch;
        private readonly Button _btnInstall;
        private readonly Button _btnCancel;
        private readonly Label _lblStatus;
        private readonly ProgressBar _progress;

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
            ClientSize = new Size(460, 390);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(13, 19, 31);
            ForeColor = Color.FromArgb(241, 245, 249);
            Font = new Font("Segoe UI", 9.5f);
            DoubleBuffered = true;

            var card = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(22)
            };
            card.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(Color.FromArgb(52, 65, 88), 1f))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
                }
            };
            Controls.Add(card);

            var lblTitle = new Label
            {
                Text = "ThermalBar Setup",
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = Color.FromArgb(248, 250, 252),
                Location = new Point(24, 22),
                AutoSize = true
            };
            var lblBadge = new Label
            {
                Text = "v1.1.0",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(110, 231, 183),
                BackColor = Color.FromArgb(20, 62, 52),
                Location = new Point(222, 28),
                Padding = new Padding(6, 2, 6, 2),
                AutoSize = true
            };
            var lblSub = new Label
            {
                Text = "Windows 11 Taskbar CPU/GPU & Wireless Battery Monitor",
                Font = new Font("Segoe UI", 9.2f),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(26, 56),
                Size = new Size(412, 22)
            };

            var grpBox = new Panel
            {
                Location = new Point(24, 92),
                Size = new Size(412, 176),
                BackColor = Color.FromArgb(22, 30, 46)
            };
            grpBox.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var p = new Pen(Color.FromArgb(44, 56, 78), 1f))
                {
                    e.Graphics.DrawRectangle(p, 0, 0, grpBox.Width - 1, grpBox.Height - 1);
                }
            };

            var lblPathTitle = new Label
            {
                Text = "INSTALL LOCATION",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(14, 12),
                AutoSize = true
            };
            var lblPath = new Label
            {
                Text = _installDir,
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(203, 213, 225),
                Location = new Point(14, 30),
                Size = new Size(384, 20)
            };

            _chkAutoStart = MakeCheck("Start automatically with Windows", true, 64);
            _chkStartMenu = MakeCheck("Create Start Menu shortcut", true, 90);
            _chkDesktop = MakeCheck("Create Desktop shortcut", false, 116);
            _chkLaunch = MakeCheck("Launch ThermalBar after setup finishes", true, 142);

            grpBox.Controls.AddRange(new Control[]
            {
                lblPathTitle, lblPath, _chkAutoStart, _chkStartMenu, _chkDesktop, _chkLaunch
            });

            _lblStatus = new Label
            {
                Text = "Ready to install. No system restart required.",
                Font = new Font("Segoe UI", 9f),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(24, 280),
                Size = new Size(412, 20)
            };

            _progress = new ProgressBar
            {
                Location = new Point(24, 306),
                Size = new Size(412, 8),
                Style = ProgressBarStyle.Continuous
            };

            _btnInstall = new Button
            {
                Text = "Install ThermalBar",
                Location = new Point(282, 332),
                Size = new Size(154, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(16, 185, 129),
                ForeColor = Color.FromArgb(10, 18, 28),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += async delegate(object s, EventArgs e) { await RunInstallAsync(); };

            _btnCancel = new Button
            {
                Text = "Cancel",
                Location = new Point(194, 332),
                Size = new Size(80, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Segoe UI", 9.5f),
                Cursor = Cursors.Hand
            };
            _btnCancel.FlatAppearance.BorderSize = 1;
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(51, 65, 85);
            _btnCancel.Click += delegate(object s, EventArgs e) { Close(); };

            card.Controls.AddRange(new Control[]
            {
                lblTitle, lblBadge, lblSub, grpBox, _lblStatus, _progress, _btnCancel, _btnInstall
            });

            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    ReleaseCapture();
                    SendMessage(Handle, 0xA1, 0x2, 0);
                }
            };
            Shown += delegate(object s, EventArgs e)
            {
                Activate();
                BringToFront();
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1, round = 2;
            DwmSetWindowAttribute(Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }

        private CheckBox MakeCheck(string text, bool checkedByDefault, int y)
        {
            return new CheckBox
            {
                Text = text,
                Checked = checkedByDefault,
                Location = new Point(14, y),
                Size = new Size(380, 22),
                ForeColor = Color.FromArgb(226, 232, 240),
                BackColor = Color.Transparent
            };
        }

        private async Task RunInstallAsync()
        {
            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;

            try
            {
                _progress.Value = 15;
                _lblStatus.Text = "Stopping any running ThermalBar or BatteryHub...";
                await Task.Run(delegate { StopExistingProcesses(); });

                _progress.Value = 35;
                _lblStatus.Text = "Checking .NET 10 Desktop Runtime...";
                await Task.Run(delegate { EnsureDotNet10DesktopRuntime(); });

                _progress.Value = 65;
                _lblStatus.Text = "Extracting ThermalBar files...";
                string targetExe = Path.Combine(_installDir, "ThermalBar.exe");
                await Task.Run(delegate
                {
                    Directory.CreateDirectory(_installDir);
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ThermalBar.exe"))
                    {
                        if (s == null) throw new InvalidOperationException("Embedded payload missing.");
                        using (var fs = new FileStream(targetExe, FileMode.Create, FileAccess.Write))
                        {
                            s.CopyTo(fs);
                        }
                    }
                    WriteUninstaller(_installDir);
                });

                _progress.Value = 85;
                _lblStatus.Text = "Creating shortcuts and Windows Apps registration...";
                await Task.Run(delegate { ConfigureIntegration(targetExe); });

                _progress.Value = 100;
                _lblStatus.ForeColor = Color.FromArgb(110, 231, 183);
                _lblStatus.Text = "ThermalBar installed cleanly!";

                if (_chkLaunch.Checked)
                {
                    Process.Start(new ProcessStartInfo(targetExe) { UseShellExecute = true });
                }

                await Task.Delay(750);
                Close();
            }
            catch (Exception ex)
            {
                _lblStatus.ForeColor = Color.FromArgb(252, 165, 165);
                _lblStatus.Text = "Install failed: " + ex.Message;
                _btnInstall.Enabled = true;
                _btnCancel.Enabled = true;
            }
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

        private static void EnsureDotNet10DesktopRuntime()
        {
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
                        return;
                }
            }
            catch { }

            try
            {
                var winget = new ProcessStartInfo(
                    "winget",
                    "install Microsoft.DotNet.DesktopRuntime.10 --silent --accept-package-agreements --accept-source-agreements")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using (var wp = Process.Start(winget))
                {
                    if (wp != null) wp.WaitForExit(120000);
                }
            }
            catch { }
        }

        private void ConfigureIntegration(string exePath)
        {
            using (var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
            {
                if (runKey != null)
                {
                    if (_chkAutoStart.Checked)
                        runKey.SetValue("ThermalBar", "\"" + exePath + "\"");
                    else
                        runKey.DeleteValue("ThermalBar", false);
                }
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
                uninstKey.SetValue("DisplayVersion", "1.1.0");
                uninstKey.SetValue("Publisher", "Daksh06011");
                uninstKey.SetValue("InstallLocation", _installDir);
                uninstKey.SetValue("DisplayIcon", exePath);
                uninstKey.SetValue("UninstallString", "\"" + uninstallCmd + "\"");
                uninstKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
                uninstKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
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
