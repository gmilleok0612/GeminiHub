using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using GeminiHub.Core;
using WinTimer = System.Windows.Forms.Timer;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>The small live status window (like the vendor driver's), on its own STA thread. Never steals focus.</summary>
    internal static class StatusWindow
    {
        private static readonly object Lk = new object();
        private static Thread? _thread;
        private static StatusContext? _ctx;

        // The window is cosmetic: nothing it does may ever break connect/disconnect.
        public static void OnClientConnected()
        {
            try { if (!DriverHost.Standalone && DriverHost.Settings.ShowStatusWindow) Open(); }
            catch (Exception ex) { DriverHost.Log.Warn("Status window: " + ex.Message); }
        }

        public static void OnLastClientDisconnected()
        {
            try { if (!DriverHost.Standalone) Close(); } catch (Exception ex) { DriverHost.Log.Warn("Status window close: " + ex.Message); }
        }

        public static void OnSettingsChanged()
        {
            try { if (!DriverHost.Standalone) ApplyChanged(); } catch (Exception ex) { DriverHost.Log.Warn("Status window: " + ex.Message); }
        }

        private static void ApplyChanged()
        {
            bool want = DriverHost.Settings.ShowStatusWindow && DriverHost.Hub.Running;
            if (want) Open(); else Close();
            lock (Lk) _ctx?.Refresh();
        }

        private static void Open()
        {
            lock (Lk)
            {
                if (_thread != null && _thread.IsAlive) return;
                var ready = new ManualResetEventSlim(false);
                _thread = new Thread(() =>
                {
                    StatusContext? c = null;
                    try
                    {
                        Application.EnableVisualStyles();
                        c = new StatusContext();
                        lock (Lk) _ctx = c;
                        ready.Set();
                        Application.Run(c);
                    }
                    catch (Exception ex) { DriverHost.Log.Warn("Status window failed: " + ex.Message); ready.Set(); }
                    finally { lock (Lk) { if (ReferenceEquals(_ctx, c)) _ctx = null; } }
                });
                _thread.IsBackground = true;
                _thread.Name = "GeminiHub status window";
                _thread.SetApartmentState(ApartmentState.STA);
                _thread.Start();
                ready.Wait(5000);
            }
        }

        private static void Close()
        {
            Thread? t; StatusContext? c;
            lock (Lk) { t = _thread; c = _ctx; _thread = null; }
            c?.Shutdown();
            if (t != null && t != Thread.CurrentThread) t.Join(2000);
        }
    }

    /// <summary>
    /// Owns the notification-area icon and the status form for as long as a client is connected. The form can be hidden
    /// (X button) or closed and shown again from the icon without touching the hub connection.
    /// </summary>
    internal sealed class StatusContext : ApplicationContext
    {
        private readonly Control _sync = new Control();
        private readonly NotifyIcon _tray;
        private StatusForm? _form;
        private bool _told;

        public StatusContext()
        {
            _ = _sync.Handle;   // create the handle on this thread so other threads can marshal to it
            _tray = TrayIcon.Create(TrayIcon.MakeIcon(), ShowForm, OpenSettings, null, Refresh);
            _tray.Visible = true;
            ShowForm();
        }

        private void ShowForm()
        {
            if (_form != null && !_form.IsDisposed)
            {
                if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
                _form.ShowNoActivate(); _form.RefreshNow();
                return;
            }
            var f = new StatusForm();
            f.FormClosed += (s, e) => { if (ReferenceEquals(_form, f)) _form = null; };
            f.HiddenToTray += () =>
            {
                if (_told) return; _told = true;
                try { _tray.ShowBalloonTip(3000, L.T("Gemini Hub Adv 3", "Gemini Hub Adv 3"), L.T("The status window is hidden. Double-click this icon to show it again.", "状态窗口已隐藏。双击此图标可再次显示。"), ToolTipIcon.Info); } catch { }
            };
            _form = f;
            f.ShowNoActivate();
        }

        private static void OpenSettings()
        {
            // Own thread: the dialog is modal and applying the settings may close or reopen this very window.
            var t = new Thread(() => { try { SetupForm.ShowSetup(); } catch (Exception ex) { DriverHost.Log.Warn("Settings: " + ex.Message); } });
            t.SetApartmentState(ApartmentState.STA); t.IsBackground = true; t.Start();
        }

        public void Refresh() => Post(() => _form?.RefreshNow());

        private void Post(Action a) { try { if (_sync.IsHandleCreated) _sync.BeginInvoke(a); } catch { } }

        public void Shutdown() => Post(() =>
        {
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            try { _form?.ForceClose(); } catch { }
            ExitThread();
        });
    }

    internal sealed class StatusForm : Form
    {
        private readonly DashboardControl _dash = new DashboardControl { Dock = DockStyle.Fill };
        private readonly WinTimer _timer = new WinTimer();

        private readonly bool _standalone;

        public StatusForm(bool standalone = false)
        {
            _standalone = standalone;
            Text = standalone ? "Gemini Hub Control" : L.T("Gemini Hub Adv 3", "Gemini Hub Adv 3");
            FormBorderStyle = standalone ? FormBorderStyle.FixedSingle : FormBorderStyle.FixedToolWindow;
            MaximizeBox = !standalone && MaximizeBox;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = standalone;
            TopMost = false;
            BackColor = Color.FromArgb(0x16, 0x1A, 0x20);

            // Size from the monitor's DPI, but never taller than the screen.
            float dpi; using (var g = CreateGraphics()) dpi = g.DpiX / 96f;
            var wa = Screen.PrimaryScreen.WorkingArea;
            float scale = Math.Min(dpi, (wa.Height - 90f) / DashboardControl.LogicalHeight);
            ClientSize = new Size((int)(DashboardControl.LogicalWidth * scale), (int)(DashboardControl.LogicalHeight * scale));
            Location = new Point(Math.Max(wa.Left, wa.Right - Width - 20), Math.Max(wa.Top, wa.Bottom - Height - 20));
            if (standalone)
            {
                var cfg0 = DriverHost.Settings;
                if (cfg0.WindowX != int.MinValue && Screen.AllScreens.Any(sc => sc.WorkingArea.Contains(new Point(cfg0.WindowX + 60, cfg0.WindowY + 20))))
                    Location = new Point(cfg0.WindowX, cfg0.WindowY);
                else
                {
                    StartPosition = FormStartPosition.CenterScreen;
                    Height = Math.Min(Height, wa.Height);
                }
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                _dash.MenuRequested += pt => ShowMenu(pt);
            }

            Controls.Add(_dash);
            _dash.UnitToggled += () =>
            {
                DriverHost.Settings.Fahrenheit = !DriverHost.Settings.Fahrenheit;
                DriverHost.Store.Save();
                RefreshNow();
            };
            _dash.HeaterModeToggled += h => ToggleHeater(h);
            _dash.HeaterPowerSet += (h, pct) => SetHeaterPower(h, pct);
            _dash.OutputToggled += (ch, name, on) => ToggleOutput(ch, name, on);
            _dash.HeaterMenuRequested += (h, pt) => ShowHeaterMenu(h, pt);
            _dash.RenameRequested += (key, pt) => ShowNameMenu(key, pt);
            _dash.HeaterSwitchToggled += (h, on) => ToggleHeaterSwitch(h, on);
            _dash.PinToggled += () =>
            {
                TopMost = !TopMost;
                DriverHost.Settings.AlwaysOnTop = TopMost;
                DriverHost.Store.Save();
                RefreshNow();
            };
            TopMost = DriverHost.Settings.AlwaysOnTop;
            _timer.Interval = 1000;
            _timer.Tick += (s, e) => RefreshNow();
            Shown += (s, e) => { _timer.Start(); RefreshNow(); if (_standalone) StartLink(); };
            FormClosing += (s, e) =>
            {
                // The X button hides the window to the tray icon (when enabled). Only a real exit closes it.
                if (e.CloseReason == CloseReason.UserClosing && !_forceClose && (_standalone ? DriverHost.Settings.AppHideOnClose : DriverHost.Settings.HideOnClose))
                {
                    e.Cancel = true;
                    HideToTray();
                    return;
                }
                if (!_standalone) return;
                try
                {
                    if (WindowState == FormWindowState.Normal) { DriverHost.Settings.WindowX = Left; DriverHost.Settings.WindowY = Top; DriverHost.Store.Save(); }
                    _timer.Stop();
                    Task.Run(() => DriverHost.Shutdown()).Wait(4000);   // always release the COM port on exit
                }
                catch { }
            };
            FormClosed += (s, e) => { _timer.Stop(); try { _ownTray?.Dispose(); } catch { } };
            if (standalone)
            {
                _ownTray = TrayIcon.Create(TrayIcon.MakeIcon(), RestoreFromTray, OpenSettings, () => { _forceClose = true; Close(); }, RefreshNow);
                _ownTray.Text = "Gemini Hub Control";
            }
        }

        private bool _forceClose;
        private readonly NotifyIcon? _ownTray;   // standalone app only; the driver's icon lives in StatusContext
        /// <summary>Raised when the X button hid the window (the driver shows a one-time balloon).</summary>
        public event Action? HiddenToTray;

        public void ForceClose() { _forceClose = true; Close(); }

        private void HideToTray()
        {
            Hide();
            if (_ownTray != null)
            {
                _ownTray.Visible = true;
                if (!_toldTray) { _toldTray = true; try { _ownTray.ShowBalloonTip(3000, "Gemini Hub Control", L.T("Still running. Double-click this icon to show the window again.", "仍在运行。双击此图标可再次显示窗口。"), ToolTipIcon.Info); } catch { } }
            }
            HiddenToTray?.Invoke();
        }
        private bool _toldTray;

        private void RestoreFromTray()
        {
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show(); Activate();
            if (_ownTray != null) _ownTray.Visible = false;
            RefreshNow();
        }

        /// <summary>Show the window again without stealing focus from NINA.</summary>
        public void ShowNoActivate()
        {
            if (!Visible) Show();
            if (_ownTray != null) _ownTray.Visible = false;
        }

        protected override bool ShowWithoutActivation => !_standalone;

        // ---------------------------------------------------------------- standalone app: link and menu
        private bool _linked;       // this app holds the hub link (Acquire done)
        private bool _linking;

        /// <summary>Open the link in the background. With no COM port yet, say so and open Settings.</summary>
        private void StartLink()
        {
            if (_linked || _linking) return;
            _linking = true;
            Task.Run(() =>
            {
                bool needPort = false;
                try { DriverHost.ConnectNoWait(); _linked = true; }
                catch (Exception ex)
                {
                    DriverHost.Log.Warn("Connect failed: " + ex.Message);
                    needPort = string.IsNullOrWhiteSpace(DriverHost.Settings.Port);
                    Tell(ex.Message);
                }
                finally { _linking = false; }
                try { BeginInvoke(new Action(() => { RefreshNow(); if (needPort) OpenSettings(); })); } catch { }
            });
        }

        private void StopLink()
        {
            if (!_linked) return;
            _linked = false;
            Task.Run(() => { try { DriverHost.Disconnect(); } catch (Exception ex) { DriverHost.Log.Warn("Disconnect: " + ex.Message); } finally { try { BeginInvoke(new Action(RefreshNow)); } catch { } } });
        }

        private void OpenSettings()
        {
            SetupForm.ShowSetup();
            if (!_linked) StartLink();          // first run, or the earlier connect failed: try again with the new port
            RefreshNow();
        }

        private void PickPort(string port)
        {
            var s = DriverHost.Settings;
            s.Port = port; DriverHost.Store.Save();
            if (_linked) Task.Run(() => { try { DriverHost.Hub.Restart(); } catch (Exception ex) { Tell(ex.Message); } });
            else StartLink();
            RefreshNow();
        }

        private void ShowMenu(Point screenPt)
        {
            var m = new ContextMenuStrip();
            var set = new ToolStripMenuItem(L.T("Settings...", "设置..."));
            set.Click += (s, e) => OpenSettings();
            var ports = new ToolStripMenuItem(L.T("COM port", "COM 端口"));
            string[] names = Array.Empty<string>();
            try { names = System.IO.Ports.SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray(); } catch { }
            foreach (var n in names)
            {
                var it = new ToolStripMenuItem(n) { Checked = string.Equals(n, DriverHost.Settings.Port, StringComparison.OrdinalIgnoreCase) };
                string port = n;
                it.Click += (s, e) => PickPort(port);
                ports.DropDownItems.Add(it);
            }
            if (names.Length == 0) ports.DropDownItems.Add(new ToolStripMenuItem(L.T("(no COM ports found)", "（未找到 COM 端口）")) { Enabled = false });
            var conn = new ToolStripMenuItem(_linked ? L.T("Disconnect", "断开连接") : L.T("Connect", "连接"));
            conn.Click += (s, e) => { if (_linked) StopLink(); else StartLink(); };
            var logs = new ToolStripMenuItem(L.T("Open log folder", "打开日志文件夹"));
            logs.Click += (s, e) =>
            {
                try { var d = System.IO.Path.Combine(DriverHost.Store.Dir, "logs"); System.IO.Directory.CreateDirectory(d); System.Diagnostics.Process.Start("explorer.exe", d); } catch { }
            };
            var exit = new ToolStripMenuItem(L.T("Exit", "退出"));
            exit.Click += (s, e) => ForceClose();
            m.Items.AddRange(new ToolStripItem[] { set, ports, conn, new ToolStripSeparator(), logs, new ToolStripSeparator(), exit });
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(screenPt);
        }

        private string _notice = ""; private DateTime _noticeUntil;
        private bool _busy;

        /// <summary>Double-click on a heater badge: Auto <-> Manual, off the UI thread (the hub confirms before returning).</summary>
        private void ToggleHeater(int h)
        {
            if (_busy) return;
            var hub = DriverHost.Hub;
            if (!hub.LinkUp) { Tell(L.T("Not connected", "未连接")); return; }
            if (HeaterLocked(h)) return;
            _busy = true;
            bool toAuto = hub.GetDewMode(h) != DewMode.Auto;
            Task.Run(() =>
            {
                try
                {
                    if (toAuto) { hub.SetDewMode(h, DewMode.Auto); hub.SetDewValue(h, 1); }   // Auto does nothing while disabled
                    else hub.SetDewMode(h, DewMode.Manual);                                     // restores the last Manual percent
                    DriverHost.Store.Save();
                }
                catch (Exception ex) { DriverHost.Log.Warn("Heater " + h + " toggle failed: " + ex.Message); Tell(HName(h) + ": " + ex.Message); }
                finally { _busy = false; try { BeginInvoke(new Action(RefreshNow)); } catch { } }
            });
        }

        /// <summary>Drag release on a power bar. pct -1 means the heater is in Auto and the drag was refused.</summary>
        private void SetHeaterPower(int h, int pct)
        {
            var hub = DriverHost.Hub;
            if (HeaterLocked(h)) { _dash.ClearPending(h); return; }
            if (pct < 0) { Tell(L.T(HName(h) + " is in Auto - double-click AUTO to go Manual", HName(h) + " 处于自动模式 - 双击“自动”切换为手动")); return; }
            if (!hub.LinkUp) { _dash.ClearPending(h); Tell(L.T("Not connected", "未连接")); return; }
            Task.Run(() =>
            {
                try { hub.SetDewValue(h, pct); }
                catch (Exception ex) { DriverHost.Log.Warn("Heater " + h + " power failed: " + ex.Message); Tell(HName(h) + ": " + ex.Message); }
                finally { try { BeginInvoke(new Action(() => { _dash.ClearPending(h); RefreshNow(); })); } catch { } }
            });
        }

        /// <summary>True (and tells the user) when the dew port h (1/2) is locked against changes from this window.</summary>
        private bool HeaterLocked(int h)
        {
            if (!DriverHost.Settings.Locked.Contains(SwitchTable.HeaterKey(h - 1))) return false;
            Tell(HName(h) + L.T(" is locked - right-click its name to unlock", " 已锁定 - 右键点击名称解锁"));
            return true;
        }

        /// <summary>Double-click on the ON/OFF pill of a dew port in Switch mode. Asks first, like the DC ports.</summary>
        private void ToggleHeaterSwitch(int h, bool on)
        {
            var hub = DriverHost.Hub;
            if (!hub.LinkUp) { Tell(L.T("Not connected", "未连接")); return; }
            if (HeaterLocked(h)) return;
            string name = HName(h);
            var r = MessageBox.Show(this, L.T("Switch " + name + " " + (on ? "ON" : "OFF") + "?\r\n\r\nWhatever is plugged into it will " + (on ? "get power." : "lose power immediately."), "将 " + name + (on ? " 打开" : " 关闭") + "？\r\n\r\n" + (on ? "接在该端口上的设备将通电。" : "接在该端口上的设备将立即断电。")),
                "Gemini Hub", MessageBoxButtons.YesNo, on ? MessageBoxIcon.Question : MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (r != DialogResult.Yes) return;
            RunHeater(h, () => hub.SetDewSwitch(h, on));
        }

        private static string DefName(int key) => key >= SwitchTable.HeaterKey0 ? "DEW" + (key - SwitchTable.HeaterKey0 + 6) : SwitchTable.Defs[key].Name;
        /// <summary>Display name of heater h (1 or 2).</summary>
        private static string HName(int h) => SwitchTable.Display(DriverHost.Settings.Names, SwitchTable.HeaterKey(h - 1));

        /// <summary>Right-click on an output pill or heater name: Rename... / Reset to default.</summary>
        private void ShowNameMenu(int key, Point screenPt)
        {
            string cur = SwitchTable.Custom(DriverHost.Settings.Names, key), def = DefName(key);
            var m = new ContextMenuStrip();
            var ren = new ToolStripMenuItem(L.T("Rename...", "重命名..."));
            var rst = new ToolStripMenuItem(L.T("Reset to default (" + def + ")", "恢复默认（" + def + "）")) { Enabled = cur != null };
            ren.Click += (s, e) => BeginInvoke(new Action(() => PromptRename(key)));
            rst.Click += (s, e) => SaveName(key, "");
            m.Items.AddRange(new ToolStripItem[] { ren, rst });
            if ((key <= 10 && key != 6) || key >= SwitchTable.HeaterKey0)   // outputs (not DC1, always on) and the dew ports
            {
                bool locked = DriverHost.Settings.Locked.Contains(key);
                var lk = new ToolStripMenuItem(L.T("Locked (no accidental switching)", "锁定（防止误操作）")) { Checked = locked };
                lk.Click += (s, e) => { if (locked) DriverHost.Settings.Locked.Remove(key); else DriverHost.Settings.Locked.Add(key); try { DriverHost.Store.Save(); } catch { } RefreshNow(); };
                m.Items.Add(new ToolStripSeparator()); m.Items.Add(lk);
            }
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(screenPt);
        }

        private void PromptRename(int key)
        {
            string def = DefName(key);
            var r = RenameDialog.Ask(this, def, SwitchTable.Custom(DriverHost.Settings.Names, key) ?? def, def);
            if (r != null) SaveName(key, r);
        }

        private void SaveName(int key, string name)
        {
            var names = DriverHost.Settings.Names;
            if (string.IsNullOrWhiteSpace(name) || name.Trim() == DefName(key)) names.Remove(key);
            else names[key] = name.Trim();
            try { DriverHost.Store.Save(); } catch (Exception ex) { DriverHost.Log.Warn("Saving names failed: " + ex.Message); Tell(ex.Message); }
            RefreshNow();
        }

        /// <summary>Right-click menu on a heater badge: Auto / Manual / Off (Manual at 0 %).</summary>
        private void ShowHeaterMenu(int h, Point screenPt)
        {
            var hub = DriverHost.Hub;
            if (!hub.LinkUp) { Tell(L.T("Not connected", "未连接")); return; }
            var mode = hub.GetDewMode(h);
            var m = new ContextMenuStrip();
            var a = new ToolStripMenuItem(L.T("Auto", "自动")) { Checked = mode == DewMode.Auto };
            var mn = new ToolStripMenuItem(L.T("Manual", "手动")) { Checked = mode == DewMode.Manual };
            var swi = new ToolStripMenuItem(L.T("Switch (plain on/off)", "开关（普通开/关）")) { Checked = mode == DewMode.Switch };
            swi.Click += (s, e) => { if (mode != DewMode.Switch) RunHeater(h, () => { hub.SetDewMode(h, DewMode.Switch); hub.SetDewValue(h, 0); }); };   // enters Switch mode switched OFF
            var off = new ToolStripMenuItem(L.T("Off (Manual, 0 %)", "关闭（手动，0 %）"));
            a.Click += (s, e) => RunHeater(h, () => { hub.SetDewMode(h, DewMode.Auto); hub.SetDewValue(h, 1); });
            mn.Click += (s, e) => RunHeater(h, () => hub.SetDewMode(h, DewMode.Manual));
            off.Click += (s, e) => RunHeater(h, () => { hub.SetDewMode(h, DewMode.Manual); hub.SetDewValue(h, 0); });
            var rn = new ToolStripMenuItem(L.T("Rename...", "重命名..."));
            rn.Click += (s, e) => BeginInvoke(new Action(() => PromptRename(SwitchTable.HeaterKey(h - 1))));
            m.Items.AddRange(new ToolStripItem[] { a, mn, swi, new ToolStripSeparator(), off, new ToolStripSeparator(), rn });
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(screenPt);
        }

        private void RunHeater(int h, Action act)
        {
            if (_busy || HeaterLocked(h)) return;
            _busy = true;
            Task.Run(() =>
            {
                try { act(); DriverHost.Store.Save(); }
                catch (Exception ex) { DriverHost.Log.Warn("Heater " + h + " change failed: " + ex.Message); Tell(HName(h) + ": " + ex.Message); }
                finally { _busy = false; try { BeginInvoke(new Action(RefreshNow)); } catch { } }
            });
        }

        /// <summary>Double-click on an output pill. DC ports ask first (they power cameras, mounts...); USB does not.</summary>
        private void ToggleOutput(int ch, string name, bool on)
        {
            var hub = DriverHost.Hub;
            if (!hub.LinkUp) { Tell(L.T("Not connected", "未连接")); return; }
            if (DriverHost.Settings.Locked.Contains(ch >= 6 ? ch - 6 : ch + 5)) { Tell(name + L.T(" is locked - right-click to unlock", " 已锁定 - 右键解锁")); return; }
            if (ch <= 5)
            {
                var r = MessageBox.Show(this, L.T("Switch " + name + " " + (on ? "ON" : "OFF") + "?\r\n\r\nWhatever is plugged into it will " + (on ? "get power." : "lose power immediately."), "将 " + name + (on ? " 打开" : " 关闭") + "？\r\n\r\n" + (on ? "接在该端口上的设备将通电。" : "接在该端口上的设备将立即断电。")),
                    "Gemini Hub", MessageBoxButtons.YesNo, on ? MessageBoxIcon.Question : MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (r != DialogResult.Yes) return;
            }
            Task.Run(() =>
            {
                try { hub.SetChannel(ch, on); }
                catch (Exception ex) { DriverHost.Log.Warn(name + " switch failed: " + ex.Message); Tell(name + ": " + ex.Message); }
                finally { try { BeginInvoke(new Action(RefreshNow)); } catch { } }
            });
        }

        /// <summary>One-line version of a message for the header: drops a trailing "(details)" part; the dashboard trims it to the space available.</summary>
        internal static string ShortNotice(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return "";
            int i = msg.IndexOf(" (", StringComparison.Ordinal), j = msg.IndexOf('\uff08');
            int cut = i >= 0 && j >= 0 ? Math.Min(i, j) : (i >= 0 ? i : j);
            string s = cut > 0 ? msg.Substring(0, cut) : msg;
            return s.Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private void Tell(string msg)
        {
            _notice = ShortNotice(msg); _noticeUntil = DateTime.UtcNow.AddSeconds(5);
            try { BeginInvoke(new Action(RefreshNow)); } catch { }
        }

        public void RefreshNow()
        {
            var hub = DriverHost.Hub; var st = hub.Status; var cfg = DriverHost.Settings;
            var d = new DashSnapshot { Fahrenheit = cfg.Fahrenheit, Linked = st != null, Pinned = TopMost, Standalone = _standalone };
            for (int i = 0; i < 6; i++) d.UsbNames[i] = SwitchTable.Display(cfg.Names, i);
            for (int i = 0; i < 5; i++) d.DcNames[i] = SwitchTable.Display(cfg.Names, 6 + i);
            for (int i = 0; i < 6; i++) d.UsbLocked[i] = cfg.Locked.Contains(i);
            for (int i = 0; i < 5; i++) d.DcLocked[i] = cfg.Locked.Contains(6 + i);
            for (int h = 0; h < 2; h++) d.DewNames[h] = SwitchTable.Display(cfg.Names, SwitchTable.HeaterKey(h));
            if (DateTime.UtcNow < _noticeUntil) d.Notice = _notice;
            else if (_standalone && st == null && _linked && hub.LastError is string le && le.Length > 0) d.Notice = ShortNotice(le);
            if (st == null)
            {
                d.LinkText = hub.Running ? L.T("Hub link down - reconnecting", "集线器连接中断 - 正在重连") : L.T("Not connected", "未连接");
                _dash.SetSnapshot(d);
                return;
            }
            string fw = hub.Firmware.ToString(CultureInfo.InvariantCulture);
            if (fw.Length == 3) fw = fw[0] + "." + fw[1] + "." + fw[2];
            d.LinkText = L.T("Connected  ", "已连接  ") + cfg.Port + L.T("  fw ", "  固件 ") + fw;
            d.Usb = st.Usb; d.Dc = new[] { true, st.Dc[0], st.Dc[1], st.Dc[2], st.Dc[3] };
            d.Volts = st.Volts; d.Amps = st.Amps; d.Watts = st.Watts;
            d.LensC = st.LensTempC; d.AirC = st.AmbientTempC; d.Humidity = st.HumidityPct; d.DewPointC = st.DewPointC;
            d.AhtOk = st.AhtPresent; d.DsOk = st.DsPresent;
            for (int h = 0; h < 2; h++)
            {
                var dm = hub.GetDewMode(h + 1);
                d.Manual[h] = dm == DewMode.Manual;
                d.SwitchMode[h] = dm == DewMode.Switch;
                d.SwitchOn[h] = hub.DewSwitchOn(h + 1, st);
                d.DewLocked[h] = cfg.Locked.Contains(SwitchTable.HeaterKey(h));
                d.Percent[h] = (int)Math.Round(st.DewManualPercent[h]);
                d.AutoOn[h] = st.DewAutoValue[h] > 0;
                d.Fallback[h] = hub.DewFallbackActive(h + 1);
            }
            _dash.SetSnapshot(d);
        }
    }
}
