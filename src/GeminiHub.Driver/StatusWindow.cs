using System.Drawing;
using System.Globalization;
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

        /// <summary>Single-process mode (the app is the COM server): the app's own window reacts instead.</summary>
        public static Action? ClientConnectedHook, LastClientDisconnectedHook;

        // The window is cosmetic: nothing it does may ever break connect/disconnect.
        public static void OnClientConnected()
        {
            if (DriverHost.Standalone) { try { ClientConnectedHook?.Invoke(); } catch { } return; }
            try { if (!DriverHost.Standalone && DriverHost.Settings.ShowStatusWindow) Open(); }
            catch (Exception ex) { DriverHost.Log.Warn("Status window: " + ex.Message); }
        }

        public static void OnLastClientDisconnected()
        {
            if (DriverHost.Standalone) { try { LastClientDisconnectedHook?.Invoke(); } catch { } return; }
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

        // ---- ENVIRONMENT graph: one point per 30 s (simulated seconds when the bench runs), last 4 hours
        private const double SamplePeriodSec = 30, KeepSec = 12 * 3600;
        private readonly List<EnvPoint> _hist = new List<EnvPoint>();
        private EnvPoint[] _histArr = new EnvPoint[0];
        private double _elapsed, _lastSampleAt = double.NegativeInfinity;
        private long _lastTickMs;
        private float _baseScale = 1f;

        /// <summary>Window size for the current graph setting: the DPI scale, reduced only if the taller window would not fit the screen.</summary>
        private void ApplyLayout(bool keepOnScreen)
        {
            int lh = DashboardControl.LogicalHeightFor(DriverHost.Settings.ShowEnvGraph);
            var wa = (IsHandleCreated ? Screen.FromControl(this) : Screen.PrimaryScreen).WorkingArea;
            float scale = Math.Min(_baseScale, (wa.Height - 90f) / lh);
            ClientSize = new Size((int)(DashboardControl.LogicalWidth * scale), (int)(lh * scale));
            if (keepOnScreen)
            {
                if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
                if (Right > wa.Right) Left = Math.Max(wa.Left, wa.Right - Width);
            }
        }

        private void SampleEnvironment(HubService hub, HubStatus st)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1000) + 1;
            double dt = _lastTickMs == 0 ? 0 : Math.Min(5.0, (now - _lastTickMs) / 1000.0);
            _lastTickMs = now;
            double speed = hub.BenchActive ? Math.Max(1.0, hub.Bench.Speed) : 1.0;
            _elapsed += dt * speed;
            if (_elapsed - _lastSampleAt < SamplePeriodSec - 0.001) return;
            _lastSampleAt = _elapsed;
            bool aht = st.AhtPresent, ds = st.DsPresent;
            _hist.Add(new EnvPoint(_elapsed, aht ? st.AmbientTempC : double.NaN, aht ? st.DewPointC : double.NaN, ds ? st.LensTempC : double.NaN, aht ? st.HumidityPct : double.NaN, st.DewOutputPct[0], st.DewOutputPct[1]));
            while (_hist.Count > 1 && _elapsed - _hist[0].T > KeepSec) _hist.RemoveAt(0);
            _histArr = _hist.ToArray();   // replaced only when a point is added (every 30 s), not on every repaint
        }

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
            _baseScale = dpi;
            ApplyLayout(false);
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
            _dash.GraphToggled += () =>
            {
                DriverHost.Settings.ShowEnvGraph = !DriverHost.Settings.ShowEnvGraph;
                DriverHost.Store.Save();
                ApplyLayout(true);
                RefreshNow();
            };
            _dash.HelpRequested += OpenHelp;
            _dash.NightToggled += () =>
            {
                DriverHost.Settings.RedMode = !DriverHost.Settings.RedMode;
                DriverHost.Store.Save();
                RefreshNow();
            };
            _dash.GraphSpanStep += dir =>
            {
                int i = Array.IndexOf(DashRender.SpanSteps, DriverHost.Settings.EnvGraphSpanMin);
                if (i < 0) i = Array.IndexOf(DashRender.SpanSteps, 60);
                i = Math.Max(0, Math.Min(DashRender.SpanSteps.Length - 1, i + dir));
                DriverHost.Settings.EnvGraphSpanMin = DashRender.SpanSteps[i];
                DriverHost.Store.Save();
                RefreshNow();
            };
            _dash.GraphCleared += () =>
            {
                _hist.Clear(); _histArr = new EnvPoint[0]; _lastSampleAt = double.NegativeInfinity;
                RefreshNow();
            };
            _dash.GraphSeriesToggled += k =>
            {
                DriverHost.Settings.EnvGraphHidden ^= 1 << k;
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
            Shown += (s, e) => { _timer.Start(); RefreshNow(); if (_standalone && !DriverHost.Embedded) StartLink(); };
            FormClosing += (s, e) =>
            {
                // The X button hides the window to the tray icon (when enabled). Only a real exit closes it.
                if (e.CloseReason == CloseReason.UserClosing && !_forceClose && (_standalone ? (DriverHost.Settings.AppHideOnClose || ComLifetime.Active) : DriverHost.Settings.HideOnClose))
                {
                    e.Cancel = true;
                    HideToTray();
                    return;
                }
                if (!_standalone) return;
                try
                {
                    if (WindowState == FormWindowState.Normal) { DriverHost.Settings.WindowX = Left; DriverHost.Settings.WindowY = Top; DriverHost.Store.Save(); }
                    if (e.CloseReason != System.Windows.Forms.CloseReason.WindowsShutDown && e.CloseReason != System.Windows.Forms.CloseReason.TaskManagerClosing && !AskLearnedOnExit()) { e.Cancel = true; _forceClose = false; return; }   // Cancel: the program keeps running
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
            if (DriverHost.Embedded) { DriverHost.Embedded = false; StartLink(); }   // the user took over: behave like the normal app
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

        protected override bool ShowWithoutActivation => !_standalone || DriverHost.Embedded;

        // ---------------------------------------------------------------- single process: COM server hooks
        /// <summary>Started by COM for an ASCOM client: no window, just the tray icon.</summary>
        public void StartHidden()
        {
            _ = Handle;
            _toldTray = true;
            if (_ownTray != null) _ownTray.Visible = true;
        }

        /// <summary>An ASCOM client connected while nobody is looking: show the dashboard without taking focus.</summary>
        public void ShowForClient() { if (DriverHost.Embedded && DriverHost.Settings.ShowStatusWindow) ShowNoActivate(); }

        /// <summary>The last ASCOM client left and the user never took over: tuck the window away again.</summary>
        public void HideAfterClients() { if (DriverHost.Embedded && Visible) HideToTray(); }

        /// <summary>The user started the program again (or clicked the shortcut) while it was already running.</summary>
        public void ShowFromUser() { RestoreFromTray(); TopMost = true; TopMost = DriverHost.Settings.AlwaysOnTop; }

        public void CloseForIdle() { _forceClose = true; Close(); }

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
                    needPort = string.IsNullOrWhiteSpace(DriverHost.Settings.EffectivePort);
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
            names = names.Concat(new[] { TransportFactory.SimulatorPort }).ToArray();   // the built-in simulated hub
            foreach (var n in names)
            {
                var it = new ToolStripMenuItem(n) { Checked = string.Equals(n, DriverHost.Settings.Port, StringComparison.OrdinalIgnoreCase) };
                string port = n;
                it.Click += (s, e) => PickPort(port);
                ports.DropDownItems.Add(it);
            }
            var conn = new ToolStripMenuItem(_linked ? L.T("Disconnect", "断开连接") : L.T("Connect", "连接"));
            conn.Click += (s, e) => { if (_linked) StopLink(); else StartLink(); };
            var hlp = new ToolStripMenuItem(L.T("Help", "帮助")); hlp.Click += (s, e) => OpenHelp();
            var logs = new ToolStripMenuItem(L.T("Open log folder", "打开日志文件夹"));
            logs.Click += (s, e) =>
            {
                try { var d = System.IO.Path.Combine(DriverHost.Store.Dir, "logs"); System.IO.Directory.CreateDirectory(d); System.Diagnostics.Process.Start("explorer.exe", d); } catch { }
            };
            var exit = new ToolStripMenuItem(L.T("Exit", "退出"));
            exit.Click += (s, e) => ForceClose();
            m.Items.AddRange(new ToolStripItem[] { set, ports, conn });
            m.Items.AddRange(new ToolStripItem[] { new ToolStripSeparator(), hlp, logs, new ToolStripSeparator(), exit });
            m.Closed += (s, e) => BeginInvoke(new Action(m.Dispose));
            m.Show(screenPt);
        }

        private string _notice = ""; private DateTime _noticeUntil;
        private bool _busy;

        /// <summary>Double-click on a heater badge: Auto -> Manual -> Switch -> Auto, off the UI thread (the hub confirms before returning).</summary>
        private void ToggleHeater(int h)
        {
            if (_busy) return;
            var hub = DriverHost.Hub;
            if (!hub.LinkUp) { Tell(L.T("Not connected", "未连接")); return; }
            if (HeaterLocked(h)) return;
            _busy = true;
            var cur = hub.GetDewMode(h);   // double-click cycles AUTO -> Manual -> Switch -> AUTO
            Task.Run(() =>
            {
                try
                {
                    // cycle: AUTO -> Manual -> Switch -> AUTO (AUTO is the hub firmware's Auto or DewSmart, as chosen in settings)
                    if (cur == DewMode.Auto) hub.SetDewMode(h, DewMode.Manual);                  // choosing Manual hands the heater back from DewSmart (SetDewMode turns it off)
                    else if (cur == DewMode.Manual) { hub.SetDewMode(h, DewMode.Switch); hub.SetDewValue(h, 0); }   // enters Switch mode switched OFF
                    else hub.EngageAuto(h);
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
            if (pct == -2) { Tell(L.T(HName(h) + ": DewSmart sets the power. Switch the badge to Manual to set it by hand.", HName(h) + "：功率由 DewSmart 设定。请将标签切换为手动后再手动设置。")); return; }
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
            string? cur = SwitchTable.Custom(DriverHost.Settings.Names, key); string def = DefName(key);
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

        /// <summary>Right-click menu on a heater badge: Auto / Manual / Switch / Off (Manual at 0 %).</summary>
        private void ShowHeaterMenu(int h, Point screenPt)
        {
            var hub = DriverHost.Hub;
            if (!hub.LinkUp) { Tell(L.T("Not connected", "未连接")); return; }
            var mode = hub.GetDewMode(h);
            var m = new ContextMenuStrip();
            bool smart = hub.DewSmartEngaged(h);
            int eng = DriverHost.Settings.DewAutoEngine[h - 1];
            string autoWho = eng == 2 ? L.T("DewSmart", "DewSmart") : L.T("hub firmware", "集线器固件");
            var a = new ToolStripMenuItem(L.T("Auto (" + autoWho + ")", "自动（" + autoWho + "）")) { Checked = mode == DewMode.Auto };
            var mn = new ToolStripMenuItem(L.T("Manual", "手动")) { Checked = mode == DewMode.Manual };
            var swi = new ToolStripMenuItem(L.T("Switch (plain on/off)", "开关（普通开/关）")) { Checked = mode == DewMode.Switch };
            swi.Click += (s, e) => { if (mode != DewMode.Switch) RunHeater(h, () => { hub.SetDewMode(h, DewMode.Switch); hub.SetDewValue(h, 0); }); };   // enters Switch mode switched OFF
            var off = new ToolStripMenuItem(L.T("Off (Manual, 0 %)", "关闭（手动，0 %）"));
            a.Click += (s, e) => RunHeater(h, () => hub.EngageAuto(h));
            mn.Click += (s, e) => RunHeater(h, () => hub.SetDewMode(h, DewMode.Manual));
            off.Click += (s, e) => RunHeater(h, () => { hub.SetDewMode(h, DewMode.Manual); hub.SetDewValue(h, 0); });
            var rn = new ToolStripMenuItem(L.T("Rename...", "重命名..."));
            rn.Click += (s, e) => BeginInvoke(new Action(() => PromptRename(SwitchTable.HeaterKey(h - 1))));
            m.Items.AddRange(new ToolStripItem[] { a, mn, swi, new ToolStripSeparator(), off, new ToolStripSeparator() });
            m.Items.Add(rn);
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

        private bool _exitAsked;
        /// <summary>At exit: ONE dialog for all heaters with a newly learned power: Save / Save As / Exit / Cancel. Returns false when the user cancelled (the exit is cancelled).</summary>
        private bool AskLearnedOnExit()
        {
            if (!_standalone || !Visible || _exitAsked) return true;          // asked once per exit, however many times the window is told to close
            _exitAsked = true;
            try
            {
                var hub = DriverHost.Hub;
                var heaters = new System.Collections.Generic.List<int>(); var shown = new double[3];
                for (int h = 1; h <= 2; h++)
                {
                    double pend = hub.PendingLearned(h), saved = hub.SavedLearned(h);
                    if (pend < 0 || hub.IsProfileFrozen(h - 1)) continue;
                    if (pend < 0.5 && saved >= 0.5) continue;                  // still relearning: nothing complete to save yet
                    heaters.Add(h); shown[h] = pend;                            // what the dialog shows is what gets saved
                }
                if (heaters.Count == 0) return true;
                var sb = new System.Text.StringBuilder(L.T("DewSmart learned a new usual heater power:\n", "DewSmart 学到了新的常用加热功率：\n"));
                foreach (int h in heaters)
                {
                    string prof = hub.ActiveProfileName(h);
                    sb.Append("\nDEW" + (h + 5) + ":  " + L.T("saved ", "已保存 ") + hub.SavedLearned(h).ToString("0.0") + " %   ->   " + L.T("learned ", "当前学到 ") + shown[h].ToString("0.0") + " %" + (prof.Length > 0 ? "   (" + prof + ")" : ""));
                }
                sb.Append(L.T("\n\nSave it before exiting?", "\n\n退出前是否保存？"));
                while (true)
                {
                    int r = ExitSaveDialog(sb.ToString());                        // 1 Save, 2 Save As, 3 Exit without saving, 0 Cancel
                    if (r == 0) { _exitAsked = false; return false; }
                    if (r == 3) return true;                                      // Exit: leave without saving (the saved values stay)
                    if (r == 1) { foreach (int h in heaters) hub.SaveLearnedAndProfile(h, shown[h]); return true; }
                    bool all = true;                                              // Save As: the standard Windows Save As window, one per heater
                    foreach (int h in heaters)
                    {
                        string prof = hub.ActiveProfileName(h);
                        using (var sfd = new SaveFileDialog { Title = L.T("Save DEW" + (h + 5) + " equipment profile as", "DEW" + (h + 5) + " 配置另存为"), Filter = L.T("GeminiHub DewSmart profile (*.dewprofile)|*.dewprofile|All files (*.*)|*.*", "GeminiHub DewSmart 配置 (*.dewprofile)|*.dewprofile|所有文件 (*.*)|*.*"), DefaultExt = "dewprofile", AddExtension = true, OverwritePrompt = true, FileName = prof.Length > 0 ? prof : "DEW" + (h + 5) + " profile" })
                        {
                            if (sfd.ShowDialog(this) != DialogResult.OK) { all = false; break; }
                            string nm = System.IO.Path.GetFileNameWithoutExtension(sfd.FileName).Replace("|", " ").Trim();
                            if (nm.Length == 0 || !hub.SaveLearnedAsNewProfile(h, nm, shown[h])) { all = false; break; }
                            try { var pf = hub.GetProfile(nm); if (pf != null) DewProfileFile.Write(sfd.FileName, pf); }
                            catch (Exception ex) { MessageBox.Show(this, L.T("The profile was saved in the program but the file could not be written: ", "配置已保存在程序中，但无法写入文件：") + ex.Message, "DewSmart"); }
                        }
                    }
                    if (all) return true;
                    heaters.RemoveAll(hh => hub.PendingLearned(hh) < 0);          // heaters already saved are not asked again
                    if (heaters.Count == 0) return true;
                }
            }
            catch { }
            return true;
        }

        private int ExitSaveDialog(string msg)
        {
            using (var f = new Form { Text = "DewSmart", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(484, 190), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, TopMost = true })
            {
                int res = 0;
                var lbl = new Label { Text = msg, Left = 12, Top = 10, Width = 460, Height = 120 };
                // left to right: Cancel, Save As..., Save, Exit without saving
                var cancel = new Button { Text = L.T("Cancel", "取消"), Left = 12, Top = 145, Width = 84 };
                var saveAs = new Button { Text = L.T("Save As...", "另存为..."), Left = 104, Top = 145, Width = 96 };
                var save = new Button { Text = L.T("Save", "保存"), Left = 208, Top = 145, Width = 84 };
                var exit = new Button { Text = L.T("Exit without saving", "不保存退出"), Left = 300, Top = 145, Width = 172 };
                save.Click += (s, e) => { res = 1; f.Close(); };
                saveAs.Click += (s, e) => { res = 2; f.Close(); };
                exit.Click += (s, e) => { res = 3; f.Close(); };
                cancel.Click += (s, e) => { res = 0; f.Close(); };
                f.Controls.AddRange(new Control[] { lbl, cancel, saveAs, save, exit });
                f.AcceptButton = save; f.CancelButton = cancel;
                f.ShowDialog(this);
                return res;
            }
        }

        /// <summary>Opens the help file (installed next to the program) in the default browser.</summary>
        private void OpenHelp()
        {
            try
            {
                string f = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, (Edition.Chinese ? "GeminiHub-Help-CN.html" : "GeminiHub-Help.html"));
                if (!System.IO.File.Exists(f)) { MessageBox.Show(this, L.T("The help file was not found:\n" + f + "\n\nRe-run the installer to restore it.", "找不到帮助文件：\n" + f + "\n\n请重新运行安装程序。"), "Gemini Hub", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true });
            }
            catch { }
        }

        public void RefreshNow()
        {
            var hub = DriverHost.Hub; var st = hub.Status; var cfg = DriverHost.Settings;
            var d = new DashSnapshot { Fahrenheit = cfg.Fahrenheit, Linked = st != null, Pinned = TopMost, Standalone = _standalone, ShowGraph = cfg.ShowEnvGraph, GraphHidden = cfg.EnvGraphHidden, SpanMin = cfg.EnvGraphSpanMin, Night = cfg.RedMode };
            if (st != null) SampleEnvironment(hub, st);
            d.History = _histArr;
            for (int i = 0; i < 6; i++) d.UsbNames[i] = SwitchTable.Display(cfg.Names, i);
            for (int i = 0; i < 5; i++) d.DcNames[i] = SwitchTable.Display(cfg.Names, 6 + i);
            for (int i = 0; i < 6; i++) d.UsbLocked[i] = cfg.Locked.Contains(i);
            for (int i = 0; i < 5; i++) d.DcLocked[i] = cfg.Locked.Contains(6 + i);
            for (int h = 0; h < 2; h++) d.DewNames[h] = SwitchTable.Display(cfg.Names, SwitchTable.HeaterKey(h));
            if (DateTime.UtcNow < _noticeUntil) d.Notice = _notice;
            else if (_standalone && st == null && _linked && hub.LastError is string le && le.Length > 0) d.Notice = ShortNotice(le);
            else { string sm = ShortNotice(DriverHost.Hub.DewSmartNotice); if (sm.Length > 0) d.Notice = sm; }
            DashRender.RiskC = Num.Clamp(DriverHost.Settings.DewWarnMarginC, 0.1, 5.0);
            if (st == null)
            {
                d.LinkText = hub.Running ? L.T("Hub link down - reconnecting", "集线器连接中断 - 正在重连") : L.T("Not connected", "未连接");
                _dash.SetSnapshot(d);
                return;
            }
            string fw = hub.Firmware.ToString(CultureInfo.InvariantCulture);
            if (fw.Length == 3) fw = fw[0] + "." + fw[1] + "." + fw[2];
            d.LinkText = hub.BenchActive
                ? L.T("SIMULATION x", "模拟 x") + hub.Bench.Speed.ToString("0.#", CultureInfo.InvariantCulture) + L.T(" - no hub connected", " - 未连接真实集线器")
                : L.T("Connected  ", "已连接  ") + cfg.Port + L.T("  fw ", "  固件 ") + fw;
            d.Usb = st.Usb; d.Dc = new[] { true, st.Dc[0], st.Dc[1], st.Dc[2], st.Dc[3] };
            d.Volts = st.Volts; d.Amps = st.Amps; d.Watts = st.Watts;
            {   // green above the DewSmart target (the lowest target measured above the dew point); default 2.5 C
                double safe = double.NaN;
                for (int h = 0; h < 2; h++) if (cfg.DewSmartRef[h] == 0) safe = double.IsNaN(safe) ? cfg.DewSmartTarget[h] : Math.Min(safe, cfg.DewSmartTarget[h]);
                d.SafeMarginC = safe;
            }
            d.AlarmSound = cfg.DewRiskSound;
            d.LensC = st.LensTempC; d.AirC = st.AmbientTempC; d.Humidity = st.HumidityPct; d.DewPointC = st.DewPointC;
            d.AhtOk = st.AhtPresent; d.DsOk = st.DsPresent;
            for (int h = 0; h < 2; h++)
            {
                var dm = hub.GetDewMode(h + 1);
                d.Manual[h] = dm == DewMode.Manual;
                d.SmartActive[h] = hub.DewSmartEngaged(h + 1);
                d.SwitchMode[h] = dm == DewMode.Switch;
                d.SwitchOn[h] = hub.DewSwitchOn(h + 1, st);
                d.DewLocked[h] = cfg.Locked.Contains(SwitchTable.HeaterKey(h));
                d.Percent[h] = (int)Math.Round(st.DewOutputPct[h]);
                d.AutoOn[h] = st.DewEnabled[h] > 0;
                d.Fallback[h] = hub.DewFallbackActive(h + 1); d.FallbackOn = cfg.DewSensorFallback; d.NoSensor[h] = hub.HeaterSensorsMissing(h + 1);
            }
            _dash.SetSnapshot(d);
        }
    }
}
