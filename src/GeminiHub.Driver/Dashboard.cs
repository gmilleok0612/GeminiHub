using GeminiHub.Core;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Everything the dashboard draws, captured once per refresh. Temperatures are always degC here.</summary>
    internal sealed class DashSnapshot
    {
        public bool Linked;
        public string Title = "GEMINI HUB ADV 3";
        public string LinkText = "";
        public string Notice = "";   // short amber message shown in place of the link text (e.g. a failed command)
        public bool Fahrenheit;
        public bool AlarmSound = true;   // beep while DEW RISK
        public bool Pinned;           // window is kept on top
        public bool Standalone;       // the standalone app: shows the menu button
        public string[] UsbNames = { "USB A", "USB B", "USB C", "USB D", "USB E", "USB F" };
        public string[] DcNames = { "DC1", "DC2", "DC3", "DC4", "DC5" };
        public string[] DewNames = { "DEW6", "DEW7" };
        public bool[] UsbLocked = new bool[6];
        public bool[] DcLocked = new bool[5];
        public bool[] Usb = new bool[6];
        public bool[] Dc = { true, false, false, false, false };   // DC1 is always on
        public double Volts = double.NaN, Amps = double.NaN, Watts = double.NaN;
        public double SafeMarginC = 2.5;   // green above this margin (the DewSmart target); orange from 1 F up to it; red below 1 F
        public double LensC = double.NaN, AirC = double.NaN, Humidity = double.NaN, DewPointC = double.NaN;
        public bool AhtOk, DsOk;
        public bool[] Manual = new bool[2];
        public bool[] SmartActive = new bool[2];   // DewSmart owns the heater: mode badge and power bar are read-only
        public bool[] SwitchMode = new bool[2];   // port used as a plain on/off switch
        public bool[] SwitchOn = new bool[2];
        public bool[] DewLocked = new bool[2];
        public int[] Percent = new int[2];
        public bool[] AutoOn = new bool[2];
        public bool[] Fallback = new bool[2];
        public bool[] NoSensor = new bool[2];   // heater is in AUTO and the probes it needs are missing
        public bool FallbackOn = true;   // the "fall back to Manual when the sensors are missing" setting
        public bool ShowGraph;                         // the optional graph inside the ENVIRONMENT box
        public int SpanMin = 60;                       // minutes of history the graph shows
        public bool Night;                             // red display mode (night vision)
        public int GraphHidden;                        // bit mask of lines switched off (see HubSettings.EnvGraphHidden)
        public EnvPoint[] History = new EnvPoint[0];   // one point per 30 simulated/real seconds (replaced, never edited, so it is cheap to hand over)
    }

    /// <summary>One graph sample. Temperatures in degC, humidity in %, NaN = no reading. T = elapsed seconds (simulated seconds when the bench runs).</summary>
    internal struct EnvPoint
    {
        public double T, Air, Dew, Lens, Hum, Pct1, Pct2;
        public EnvPoint(double t, double air, double dew, double lens, double hum, double pct1, double pct2) { T = t; Air = air; Dew = dew; Lens = lens; Hum = hum; Pct1 = pct1; Pct2 = pct2; }
    }

    /// <summary>Owner-drawn dashboard. All drawing is in <see cref="Render"/> so it can be exercised without a window.</summary>
    internal sealed class DashboardControl : Control
    {
        public const int LogicalWidth = 460, LogicalHeight = 580;
        /// <summary>Window height in logical pixels: the graph makes the ENVIRONMENT box taller.</summary>
        public static int LogicalHeightFor(bool graph) => LogicalHeight + (graph ? DashRender.GraphExtra : 0);
        private DashSnapshot _snap = new DashSnapshot();
        public event Action? UnitToggled;
        public event Action<int>? HeaterModeToggled;   // heater 1 or 2: double-click on its AUTO/MANUAL badge
        public event Action<int, int>? HeaterPowerSet; // heater 1/2, percent (-1 = refused because the heater is in Auto)
        public event Action<int, string, bool>? OutputToggled; // hub channel, label, desired state
        public event Action<int, bool>? HeaterSwitchToggled;    // heater 1/2, desired state (double-click on the ON/OFF pill)
        public event Action<int, Point>? RenameRequested;       // name key (0-10 outputs, 20/21 heaters), screen position (right-click)
        public event Action<int, Point>? HeaterMenuRequested;  // heater 1/2, screen position (right-click on the badge)
        public event Action? PinToggled;
        public event Action<int>? GraphSeriesToggled;   // legend label clicked: 0 air, 1 dew point, 2 lens, 3 humidity, 4/5 heater power
        public event Action? GraphToggled;
        public event Action<int>? GraphSpanStep;   // -1 = show a shorter time, +1 = longer (the - and + buttons)
        public event Action? GraphCleared;     // the Clear button in the graph
        public event Action? HelpRequested;     // the ? button in the header
        public event Action? NightToggled;     // the Red checkbox in the header   // the Graph checkbox in the ENVIRONMENT heading
        public event Action<Point>? MenuRequested;   // standalone app: menu button (screen position)

        private readonly int?[] _pending = new int?[2];   // percent shown while dragging / until the hub confirms
        private int _dragHeater = -1;
        private readonly ToolTip _tip = new ToolTip { InitialDelay = 450, ReshowDelay = 150, AutoPopDelay = 7000 };
        private string _tipText = "";

        public void ClearPending(int heater) { _pending[heater - 1] = null; }

        public DashboardControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        // DEW RISK: the margin gauge flashes red and (if enabled) an alarm sounds every few seconds until the lens is back above the limit.
        internal static bool FlashOn;
        private readonly System.Windows.Forms.Timer _flashTimer = new System.Windows.Forms.Timer { Interval = 450 };
        private int _flashTicks;
        internal static bool IsRisk(DashSnapshot s)
        {
            double m = s.LensC - s.DewPointC;
            return s.Linked && s.DsOk && s.AhtOk && !double.IsNaN(m) && m < DashRender.RiskC;
        }
        /// <summary>The hub is connected but the air or lens temperature probe is missing: a warning like DEW RISK (flashes, optional sound).</summary>
        internal static bool IsNoSensor(DashSnapshot s) => s.Linked && (s.NoSensor[0] || s.NoSensor[1]);
        private void FlashTick()
        {
            FlashOn = !FlashOn; _flashTicks++;
            if (_snap.AlarmSound && _flashTicks % 7 == 1)   // about every 3 s
                AlarmBeep();
            Invalidate();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { _flashTimer.Stop(); _flashTimer.Dispose(); _redBuf?.Dispose(); }
            base.Dispose(disposing);
        }

        public void SetSnapshot(DashSnapshot s)
        {
            for (int h = 0; h < 2; h++) if (_pending[h].HasValue) s.Percent[h] = _pending[h]!.Value;
            _snap = s; DashRender.HasMenu = s.Standalone;
            bool risk = IsRisk(s) || IsNoSensor(s);
            if (risk && !_flashTimer.Enabled) { _flashTicks = 0; FlashOn = true; _flashTimer.Tick -= OnFlash; _flashTimer.Tick += OnFlash; _flashTimer.Start(); FlashTick0(); }
            else if (!risk && _flashTimer.Enabled) { _flashTimer.Stop(); FlashOn = false; }
            Invalidate();
        }
        private void OnFlash(object? sender, EventArgs e) { FlashTick(); }
        private void FlashTick0() { if (_snap.AlarmSound) AlarmBeep(); _flashTicks = 1; }

        // The beep is played off the window thread: a slow or sleeping audio device must never stall the window (and its flashing).
        private static int _beeping;
        private static void AlarmBeep()
        {
            if (System.Threading.Interlocked.Exchange(ref _beeping, 1) == 1) return;   // the previous beep has not returned yet
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    System.Media.SystemSounds.Exclamation.Play();
                    if (sw.ElapsedMilliseconds > 500) try { DriverHost.Log.Warn("Alarm sound was slow: " + sw.ElapsedMilliseconds + " ms (played off the window thread)"); } catch { }
                }
                catch { }
                finally { System.Threading.Interlocked.Exchange(ref _beeping, 0); }
            });
        }

        private float DrawScale => Math.Max(0.5f, Width / (float)LogicalWidth);

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!_snap.Night) { Render(e.Graphics, _snap, DrawScale); return; }
            // Red display mode: draw the normal picture off-screen, then copy it through a colour matrix that keeps only the brightness
            // and shows it as dim red (no green or blue light reaches the screen, so night vision is protected).
            int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
            if (_redBuf == null || _redBuf.Width != w || _redBuf.Height != h) { _redBuf?.Dispose(); _redBuf = new Bitmap(w, h); }
            using (var bg = Graphics.FromImage(_redBuf)) Render(bg, _snap, DrawScale);
            const float k = 1.1f;   // overall brightness of the red (dim, but readable against the dark cards)
            var m = new System.Drawing.Imaging.ColorMatrix(new[]
            {
                new[] { 0.30f * k, 0f, 0f, 0f, 0f },
                new[] { 0.59f * k, 0f, 0f, 0f, 0f },
                new[] { 0.11f * k, 0f, 0f, 0f, 0f },
                new[] { 0f, 0f, 0f, 1f, 0f },
                new[] { 0f, 0f, 0f, 0f, 1f },
            });
            using (var ia = new System.Drawing.Imaging.ImageAttributes())
            {
                ia.SetColorMatrix(m);
                e.Graphics.DrawImage(_redBuf, new Rectangle(0, 0, w, h), 0, 0, w, h, GraphicsUnit.Pixel, ia);
            }
        }
        private Bitmap? _redBuf;

        private Point Logical(MouseEventArgs e) => new Point((int)(e.X / DrawScale), (int)(e.Y / DrawScale));

        private static int PercentAt(int lx)
        {
            var bar = DashRender.HeaterBar(0);
            return Math.Max(0, Math.Min(100, (int)Math.Round((lx - bar.X) * 100.0 / bar.Width)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            var p = Logical(e);
            if (e.Button == MouseButtons.Left)
                for (int h = 0; h < 2; h++)
                    if (DashRender.HeaterBarHit(h).Contains(p))
                    {
                        if (!_snap.Linked) return;
                        if (_snap.SmartActive[h]) { HeaterPowerSet?.Invoke(h + 1, -2); return; }
                        if (!_snap.Manual[h]) { HeaterPowerSet?.Invoke(h + 1, -1); return; }
                        _dragHeater = h; Capture = true;
                        _pending[h] = PercentAt(p.X); _snap.Percent[h] = _pending[h]!.Value; Invalidate();
                        return;
                    }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var p = Logical(e);
            if (_dragHeater >= 0)
            {
                _pending[_dragHeater] = PercentAt(p.X); _snap.Percent[_dragHeater] = _pending[_dragHeater]!.Value; Invalidate();
                return;
            }
            Cursor = DashRender.IsClickable(_snap, p) ? Cursors.Hand : Cursors.Default;
            string tip = DashRender.Hint(_snap, p);
            if (tip != _tipText) { _tipText = tip; _tip.SetToolTip(this, tip); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragHeater >= 0 && e.Button == MouseButtons.Left)
            {
                int h = _dragHeater; _dragHeater = -1; Capture = false;
                HeaterPowerSet?.Invoke(h + 1, _pending[h] ?? 0);   // the form clears the pending value once the hub has confirmed
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                var p = Logical(e);
                for (int h = 0; h < 2; h++)
                {
                    if (DashRender.HeaterBadge(h).Contains(p)) { HeaterMenuRequested?.Invoke(h + 1, PointToScreen(e.Location)); return; }
                    if (DashRender.HeaterName(h).Contains(p)) { RenameRequested?.Invoke(SwitchTable.HeaterKey(h), PointToScreen(e.Location)); return; }
                }
                for (int i = 0; i < 6; i++)
                    if (DashRender.PillRect(0, i).Contains(p)) { RenameRequested?.Invoke(i, PointToScreen(e.Location)); return; }
                for (int i = 0; i < 5; i++)
                    if (DashRender.PillRect(1, i).Contains(p)) { RenameRequested?.Invoke(6 + i, PointToScreen(e.Location)); return; }
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            var p = Logical(e);
            if (e.Button == MouseButtons.Left)
            {
                if (DashRender.UnitPill.Contains(p)) UnitToggled?.Invoke();
                else if (DashRender.PinRect.Contains(p)) PinToggled?.Invoke();
                else if (DashRender.NightBtn(_snap).Contains(p)) NightToggled?.Invoke();
                else if (DashRender.HelpBtn(_snap).Contains(p)) HelpRequested?.Invoke();
                else if (DashRender.GraphCheckRect.Contains(p)) GraphToggled?.Invoke();
                else if (_snap.ShowGraph && DashRender.ClearRect.Contains(p)) GraphCleared?.Invoke();
                else if (_snap.ShowGraph && DashRender.MinusRect.Contains(p)) GraphSpanStep?.Invoke(-1);
                else if (_snap.ShowGraph && DashRender.PlusRect.Contains(p)) GraphSpanStep?.Invoke(1);
                else if (_snap.Standalone && DashRender.MenuRect.Contains(p)) MenuRequested?.Invoke(PointToScreen(new Point(e.X, e.Y)));
                else { int k = DashRender.LegendHit(_snap, p); if (k >= 0) GraphSeriesToggled?.Invoke(k); }
            }
            base.OnMouseClick(e);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            int lx = (int)(e.X / DrawScale), ly = (int)(e.Y / DrawScale);
            var pt = new Point(lx, ly);
            for (int h = 0; h < 2; h++)
                if (DashRender.HeaterBadge(h).Contains(pt)) HeaterModeToggled?.Invoke(h + 1);
            if (_snap.Linked)
            {
                for (int h = 0; h < 2; h++)
                    if (_snap.SwitchMode[h] && DashRender.HeaterSwitchPill(h).Contains(pt)) HeaterSwitchToggled?.Invoke(h + 1, !_snap.SwitchOn[h]);
                for (int i = 0; i < 6; i++)
                    if (DashRender.PillRect(0, i).Contains(pt)) OutputToggled?.Invoke(6 + i, _snap.UsbNames[i], !_snap.Usb[i]);
                for (int i = 1; i < 5; i++)   // DC1 (index 0) is always on
                    if (DashRender.PillRect(1, i).Contains(pt)) OutputToggled?.Invoke(i + 1, _snap.DcNames[i], !_snap.Dc[i]);
            }
            base.OnMouseDoubleClick(e);
        }

        public static void Render(Graphics g, DashSnapshot s, float scale) => DashRender.Draw(g, s, scale);
    }

    internal static class DashRender
    {
        // ---- palette
        private static readonly Color Bg = Color.FromArgb(0x16, 0x1A, 0x20);
        private static readonly Color Card = Color.FromArgb(0x22, 0x27, 0x30);
        private static readonly Color Line = Color.FromArgb(0x3A, 0x42, 0x50);
        private static readonly Color Text = Color.FromArgb(0xE8, 0xEB, 0xF0);
        private static readonly Color Muted = Color.FromArgb(0x8B, 0x94, 0xA5);
        private static readonly Color Track = Color.FromArgb(0x2E, 0x35, 0x41);
        private static readonly Color Green = Color.FromArgb(0x3F, 0xB9, 0x50);
        private static readonly Color Orange = Color.FromArgb(0xF0, 0x88, 0x3E);
        private static readonly Color Red = Color.FromArgb(0xF0, 0x4F, 0x48);
        private static readonly Color Teal = Color.FromArgb(0x2D, 0xC8, 0xB8);
        private static readonly Color Amber = Color.FromArgb(0xE0, 0xA1, 0x2B);

        /// <summary>The standalone app has a menu button, placed at the far right; the driver's own window has none and its buttons move right to fill the row.</summary>
        public static bool HasMenu;
        public static Rectangle UnitPill => HasMenu ? new Rectangle(326, 14, 84, 26) : new Rectangle(362, 14, 84, 26);
        private const int HeaterCardY = 340;
        private const int EnvY = 466, EnvBaseH = 98;
        /// <summary>Extra window height when the graph is shown.</summary>
        public const int GraphExtra = 164;
        /// <summary>The Graph checkbox on the ENVIRONMENT heading line, at the right of the box.</summary>
        /// <summary>The moon button (red display mode / night vision): in the row of header icons, left of the menu button (in the slot of the menu button when there is none).</summary>
        public static Rectangle HelpBtn(DashSnapshot s) => new Rectangle(NightBtn(s).X - 36, 14, 28, 26);
        public static Rectangle NightBtn(DashSnapshot s) => s.Standalone ? new Rectangle(254, 14, 28, 26) : new Rectangle(290, 14, 28, 26);   // left of the pin button in both layouts
        /// <summary>The Clear button at the right end of the graph's first legend row.</summary>
        /// <summary>Time spans (minutes) the graph can show; - and + step through them.</summary>
        public static readonly int[] SpanSteps = { 10, 15, 30, 60, 120, 240, 480, 720 };
        public static string SpanLabel(int min) => min < 60 ? min + " min" : (min / 60) + " h";
        // - [span] + centred under the graph (between the "-1 h" and "now" axis labels)
        public static readonly Rectangle MinusRect = new Rectangle(10 + 14 + 40 + 336 / 2 - 41, EnvY + EnvBaseH - 2 + GraphExtra - 6 - 19, 20, 16);
        public static readonly Rectangle PlusRect = new Rectangle(MinusRect.X + 62, MinusRect.Y, 20, 16);
        public static readonly Rectangle ClearRect = new Rectangle(10 + 14 + 412 - 52, EnvY + EnvBaseH - 2 + 4, 46, 18);
        public static readonly Rectangle GraphCheckRect = new Rectangle(10 + 440 - 14 - 80, EnvY + 5, 80, 22);
        public static Rectangle PinRect => HasMenu ? new Rectangle(290, 14, 28, 26) : new Rectangle(326, 14, 28, 26);
        public static Rectangle MenuRect => new Rectangle(418, 14, 28, 26);
        /// <summary>The power bar of a heater, in logical coordinates (same numbers the drawing code uses).</summary>
        public static Rectangle HeaterBar(int h) => new Rectangle(10 + 164, HeaterCardY + 38 + h * 38 + 8, 190, 14);
        /// <summary>The heater's name label (left of the badge); right-click renames.</summary>
        public static Rectangle HeaterName(int h) => new Rectangle(10 + 10, HeaterCardY + 38 + h * 38, 62, 30);
        /// <summary>ON/OFF pill that replaces the power bar while a port is in Switch mode.</summary>
        public static Rectangle HeaterSwitchPill(int h) => new Rectangle(10 + 164, HeaterCardY + 38 + h * 38 + 3, 120, 24);
        public static Rectangle HeaterBarHit(int h) { var r = HeaterBar(h); r.Inflate(4, 8); return r; }
        /// <summary>group 0 = USB A-F, group 1 = DC1-DC5.</summary>
        public static Rectangle PillRect(int group, int i)
        {
            int n = group == 0 ? 6 : 5, gap = 6, w = 412, y = group == 0 ? 214 + 36 : 214 + 78;
            float pw = (w - gap * (n - 1)) / (float)n;
            return Rectangle.Round(new RectangleF(10 + 14 + i * (pw + gap), y, pw, 28));
        }

        public static bool IsClickable(DashSnapshot s, Point p)
        {
            if (NightBtn(s).Contains(p) || HelpBtn(s).Contains(p) || (s.ShowGraph && (ClearRect.Contains(p) || MinusRect.Contains(p) || PlusRect.Contains(p))) || LegendHit(s, p) >= 0) return true;
            if (UnitPill.Contains(p) || PinRect.Contains(p) || GraphCheckRect.Contains(p) || (s.Standalone && MenuRect.Contains(p)) || HeaterBadge(0).Contains(p) || HeaterBadge(1).Contains(p)) return true;
            if (!s.Linked) return false;
            for (int h = 0; h < 2; h++) if ((HeaterBarHit(h).Contains(p) && s.Manual[h] && !s.SmartActive[h]) || (s.SwitchMode[h] && HeaterSwitchPill(h).Contains(p))) return true;
            for (int i = 0; i < 6; i++) if (PillRect(0, i).Contains(p)) return true;
            for (int i = 1; i < 5; i++) if (PillRect(1, i).Contains(p)) return true;
            return false;
        }

        /// <summary>Tooltip text for the point under the mouse ("" = none).</summary>
        public static string Hint(DashSnapshot s, Point p)
        {
            if (p.Y >= 28 && p.Y < 48 && p.X < HelpBtn(s).X && (s.Notice.Length > 0 || s.LinkText.Length > 0)) return s.Notice.Length > 0 ? s.Notice : s.LinkText;
            if (UnitPill.Contains(p)) return L.T("Click to switch between \u00B0C and \u00B0F", "点击切换 \u00B0C / \u00B0F");
            if (s.Standalone && MenuRect.Contains(p)) return L.T("Menu: settings, COM port, connect / disconnect", "菜单：设置、COM 端口、连接 / 断开");
            if (HelpBtn(s).Contains(p)) return L.T("Help: opens the help file that explains every feature.", "帮助：打开说明所有功能的帮助文件。");
            if (NightBtn(s).Contains(p)) return s.Night ? L.T("Red display mode is ON. Click to return to normal colors.", "红色显示模式已开启。点击恢复正常颜色。") : L.T("Red display mode is OFF. Click to show everything in dim red and protect your night vision.", "红色显示模式已关闭。点击以暗红色显示全部内容，保护夜视能力。");
            if (s.ShowGraph && MinusRect.Contains(p)) return L.T("Show a shorter time on the graph.", "曲线图显示更短的时间。");
            if (s.ShowGraph && PlusRect.Contains(p)) return L.T("Show a longer time on the graph (up to 12 hours).", "曲线图显示更长的时间（最长 12 小时）。");
            if (s.ShowGraph && ClearRect.Contains(p)) return L.T("Clear the graph and start collecting again.", "清除曲线图并重新开始采集。");
            { int k = LegendHit(s, p); if (k >= 0) return L.T("Click to show or hide this line on the graph.", "点击显示或隐藏图中的此曲线。"); }
            if (GraphCheckRect.Contains(p)) return L.T("Show or hide a graph of air temperature, dew point, lens temperature and humidity (a point every 30 seconds).", "显示或隐藏气温、露点、镜头温度和湿度的曲线图（每 30 秒一个点）。");
            if (PinRect.Contains(p)) return s.Pinned ? L.T("This window stays on top. Click to turn that off.", "此窗口保持在最前。点击取消。") : L.T("Click to keep this window on top of other windows.", "点击使此窗口保持在其他窗口之上。");
            for (int h = 0; h < 2; h++)
            {
                if (HeaterBadge(h).Contains(p)) return s.SmartActive[h] ? L.T(s.DewNames[h] + ": AUTO, DewSmart is in control. Double-click for Manual, then Switch, then Auto again. Right-click for more.", s.DewNames[h] + "：自动，DewSmart 正在控制。双击切换为手动，再双击为开关，再双击回到自动。右键查看更多。") : L.T(s.DewNames[h] + ": double-click to cycle Auto / Manual / Switch. Right-click for more.", s.DewNames[h] + "：双击切换 自动 / 手动 / 开关。右键查看更多。");
                if (HeaterName(h).Contains(p)) return L.T(s.DewNames[h] + ". Right-click to rename or lock.", s.DewNames[h] + "。右键重命名或锁定。");
                if (s.SwitchMode[h] && HeaterSwitchPill(h).Contains(p))
                    return s.DewLocked[h] ? L.T(s.DewNames[h] + " is locked. Right-click the name to unlock.", s.DewNames[h] + " 已锁定。右键点击名称解锁。")
                                          : L.T(s.DewNames[h] + " is a plain on/off switch. Double-click to switch it (asks first).", s.DewNames[h] + " 为普通开关。双击切换（会先确认）。");
                if (HeaterBarHit(h).Contains(p))
                    return !s.Linked ? "" : s.SmartActive[h] ? L.T("DewSmart sets this power. Switch the badge to Manual to set it by hand.", "此功率由 DewSmart 设定。将标签切换为手动后可手动设置。") : s.Manual[h] ? L.T("Drag to set the heater power (applies when you let go).", "拖动设置加热带功率（松开后生效）。")
                                                       : L.T("Dimmed: in Auto the hub controls the power. Switch to Manual to set it.", "已变暗：自动模式下由集线器控制功率。切换到手动后才能设置。");
            }
            for (int i = 0; i < 6; i++) if (PillRect(0, i).Contains(p)) return s.UsbLocked[i] ? L.T(s.UsbNames[i] + " is locked. Right-click to unlock.", s.UsbNames[i] + " 已锁定。右键解锁。") : L.T(s.UsbNames[i] + ": double-click to switch on / off. Right-click to rename or lock.", s.UsbNames[i] + "：双击开/关。右键重命名或锁定。");
            if (PillRect(1, 0).Contains(p)) return L.T(s.DcNames[0] + " is always on. Right-click to rename.", s.DcNames[0] + " 常开。右键重命名。");
            for (int i = 1; i < 5; i++) if (PillRect(1, i).Contains(p)) return s.DcLocked[i] ? L.T(s.DcNames[i] + " is locked. Right-click to unlock.", s.DcNames[i] + " 已锁定。右键解锁。") : L.T(s.DcNames[i] + ": double-click to switch on / off (asks first). Right-click to rename or lock.", s.DcNames[i] + "：双击开/关（会先确认）。右键重命名或锁定。");
            if (new Rectangle(10, 54, 440, 150).Contains(p))
            {
                switch ((p.X - 10) / 110)
                {
                    case 0: return L.T("Input voltage. Normal is about 11.8 to 14.5 V.", "输入电压。正常范围约 11.8 至 14.5 V。");
                    case 1: return L.T("Total current on the 12V outputs, dew heaters included. The hub's limit is 10 A.", "12V 输出的总电流，包含防露加热带。集线器上限为 10 A。");
                    case 2:
                        double m = s.LensC - s.DewPointC;
                        return s.DsOk && s.AhtOk && !double.IsNaN(m)
                            ? L.T("The lens is " + Temp(m, s.Fahrenheit, true) + " above the dew point. Red means dew is likely.", "镜头比露点高 " + Temp(m, s.Fahrenheit, true) + "。红色表示很可能结露。")
                            : L.T("Needs both the lens probe and the AHT20 sensor.", "需要同时连接镜头探头和 AHT20 传感器。");
                    default: return L.T("Lens / tube temperature from the DS18B20 probe.", "来自 DS18B20 探头的镜头/镜筒温度。");
                }
            }
            return "";
        }
        /// <summary>Hit area of a heater's AUTO/MANUAL badge, in logical (unscaled) coordinates.</summary>
        public static Rectangle HeaterBadge(int h) => new Rectangle(10 + 76, HeaterCardY + 38 + h * 38 + 3, 74, 24);

        private static readonly FontFamily Family = PickFamily();
        private static FontFamily PickFamily()
        {
            foreach (var n in L.Zh
                ? new[] { "Microsoft YaHei UI", "Microsoft YaHei", "Noto Sans CJK SC", "WenQuanYi Micro Hei", "SimHei", "Segoe UI", "Arial" }
                : new[] { "Segoe UI", "Segoe UI Variable Text", "Arial", "DejaVu Sans" })
                try { return new FontFamily(n); } catch { }
            return FontFamily.GenericSansSerif;
        }
        private static Font F(float size, FontStyle st = FontStyle.Regular) => new Font(Family, size, st, GraphicsUnit.Pixel);

        private struct Band { public double From, To; public Color Color; public Band(double f, double t, Color c) { From = f; To = t; Color = c; } }

        public static void Draw(Graphics g, DashSnapshot s, float scale)
        {
            HasMenu = s.Standalone;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.ResetTransform();
            g.ScaleTransform(scale, scale);
            g.Clear(Bg);

            Header(g, s);
            Gauges(g, s, 54);
            Outputs(g, s, 214);
            Heaters(g, s, HeaterCardY);
            Environment(g, s, EnvY);
        }

        // ------------------------------------------------------------------ header
        private static void Header(Graphics g, DashSnapshot s)
        {
            using (var f = F(15, FontStyle.Bold)) using (var b = new SolidBrush(Text))
                g.DrawString(s.Title, f, b, 14, 8);
            {   // moon button: red display mode (night vision); lit in red while on
                var nb = NightBtn(s);
                using (var p = RoundRect(nb, 13)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
                if (s.Night) using (var p = RoundRect(nb, 13)) using (var pen = new Pen(Red, 1.5f)) g.DrawPath(pen, p);
                float cx = nb.X + nb.Width / 2f, cy = nb.Y + nb.Height / 2f;
                using (var moon = new GraphicsPath())
                using (var cut = new GraphicsPath())
                {
                    moon.AddEllipse(cx - 6f, cy - 6f, 12f, 12f);
                    cut.AddEllipse(cx - 1.5f, cy - 8f, 11f, 11f);
                    using (var rg = new Region(moon)) { rg.Exclude(cut); using (var b = new SolidBrush(s.Night ? Red : Muted)) g.FillRegion(b, rg); }
                }
            }
            {   // ? button: opens the help file
                var hb = HelpBtn(s);
                using (var p = RoundRect(hb, 13)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
                using (var f = F(12, FontStyle.Bold)) using (var b = new SolidBrush(Muted))
                    g.DrawString("?", f, b, new RectangleF(hb.X, hb.Y + 1, hb.Width, hb.Height), new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            }
            var dot = s.Linked ? Green : Red;
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, 16, 36, 9, 9);
            using (var b = new SolidBrush(s.Notice.Length > 0 ? Amber : Muted))
            {
                // keep the message left of the menu / pin buttons: shrink the font a little first, then cut with an ellipsis
                // (measured and drawn with the same format so the text can never run past the room; the full text is in the tooltip)
                float room = HelpBtn(s).X - 36;
                string msg = s.Notice.Length > 0 ? s.Notice : s.LinkText;
                float size = 12;
                while (size > 9 && Wide(g, msg, size) > room) size -= 0.5f;
                using (var f = F(size))
                    g.DrawString(Fit(g, msg, f, room), f, b, 30, size < 12 ? 32 : 31, StringFormat.GenericTypographic);
            }

            // menu button (standalone app): three bars
            if (s.Standalone)
            {
                using (var p = RoundRect(MenuRect, 13)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
                using (var pen = new Pen(Text, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    for (int i = -1; i <= 1; i++)
                    {
                        float cy = MenuRect.Y + MenuRect.Height / 2f + i * 5f, cx = MenuRect.X + MenuRect.Width / 2f;
                        g.DrawLine(pen, cx - 6, cy, cx + 6, cy);
                    }
            }

            // pin (keep on top)
            using (var p = RoundRect(PinRect, 13)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
            {
                var c = s.Pinned ? Teal : Muted; float cx = PinRect.X + PinRect.Width / 2f, cy = PinRect.Y + PinRect.Height / 2f;
                using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - 4.5f, cy - 8, 9, 9);
                using (var pen = new Pen(c, 2f) { EndCap = LineCap.Round }) g.DrawLine(pen, cx, cy + 1, cx, cy + 8);
            }

            // degC | degF segmented switch
            var r = UnitPill;
            using (var p = RoundRect(r, 13)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
            var half = new Rectangle(s.Fahrenheit ? r.X + r.Width / 2 : r.X, r.Y, r.Width / 2, r.Height);
            half.Inflate(-2, -2);
            using (var p = RoundRect(half, 11)) using (var b = new SolidBrush(Teal)) g.FillPath(b, p);
            Center(g, "°C", F(13, FontStyle.Bold), s.Fahrenheit ? Muted : Color.FromArgb(0x10, 0x20, 0x24), new Rectangle(r.X, r.Y, r.Width / 2, r.Height));
            Center(g, "°F", F(13, FontStyle.Bold), s.Fahrenheit ? Color.FromArgb(0x10, 0x20, 0x24) : Muted, new Rectangle(r.X + r.Width / 2, r.Y, r.Width / 2, r.Height));
        }

        // ------------------------------------------------------------------ gauges
        private static void Gauges(Graphics g, DashSnapshot s, int y)
        {
            var card = new Rectangle(10, y, 440, 150);
            FillCard(g, card);
            double col = 440 / 4.0;
            RectangleF Col(int i) => new RectangleF((float)(card.X + i * col), card.Y, (float)col, card.Height);

            // ---- left pair: electrical
            bool vOk = !double.IsNaN(s.Volts);
            bool vBad = vOk && (s.Volts < 11 || s.Volts > 15), vWarn = vOk && (s.Volts < 11.8 || s.Volts > 14.5);
            Gauge(g, Col(0), L.T("INPUT VOLTAGE", "输入电压"), s.Volts, 9, 16, vOk,
                null, vOk ? s.Volts.ToString("0.0", Inv) + " V" : "--", !vOk ? "" : vBad ? L.T("OUT OF RANGE", "超出范围") : vWarn ? L.T("MARGINAL", "临界") : L.T("NORMAL", "正常"),
                !vOk ? Muted : vBad ? Red : vWarn ? Orange : Green, "9", "16", VoltRamp);

            bool aOk = !double.IsNaN(s.Amps);
            Gauge(g, Col(1), L.T("12V LOAD", "12V 负载"), s.Amps, 0, 10, aOk,
                null, aOk ? s.Amps.ToString("0.00", Inv) + " A" : "--", double.IsNaN(s.Watts) ? "" : s.Watts.ToString("0.0", Inv) + " W", Muted, "0", "10", AmpRamp);

            // divider between the electrical pair and the temperature pair
            using (var pen = new Pen(Line, 1)) g.DrawLine(pen, card.X + 220, card.Y + 14, card.X + 220, card.Bottom - 14);

            // ---- right pair: temperatures (everything below follows the degC/degF choice)
            double margin = s.LensC - s.DewPointC;     // degC difference
            bool mOk = s.DsOk && s.AhtOk && !double.IsNaN(margin);
            double safe = MarginSafe(s.SafeMarginC);
            string mSub = !s.Linked ? "" : !mOk ? L.T("no sensor", "无传感器") : margin < RiskC ? L.T("DEW RISK", "结露风险") : Math.Round(margin * 1.8, 1) < Math.Round(safe * 1.8, 1) ? L.T("CAUTION", "注意") : L.T("SAFE", "安全");
            Color mSubC = !mOk ? Muted : margin < RiskC ? Red : Math.Round(margin * 1.8, 1) < Math.Round(safe * 1.8, 1) ? Orange : Green;
            // Red below 1 F above the dew point, orange from there up to the DewSmart target, green at or above it.
            if (mOk && margin < RiskC && s.Linked && DashboardControl.FlashOn)
                using (var fb = new SolidBrush(Color.FromArgb(120, 230, 40, 40))) g.FillRectangle(fb, Rectangle.Round(Col(2)));
            Gauge(g, Col(2), L.T("DEW MARGIN", "露点余量"), margin, 0, 10, mOk, null, mOk ? Temp(margin, s.Fahrenheit, true) : "--", mSub, mSubC,
                "0", (s.Fahrenheit ? 18 : 10).ToString(Inv), v => MarginColorFor(v, safe));

            bool lOk = s.DsOk && !double.IsNaN(s.LensC);
            double lo = -10, hi = 40;
            Gauge(g, Col(3), L.T("LENS TEMP", "镜头温度"), s.LensC, lo, hi, lOk,
                null, lOk ? Temp(s.LensC, s.Fahrenheit, false) : "--", lOk || !s.Linked ? "" : L.T("no sensor", "无传感器"), Muted,
                Temp(lo, s.Fahrenheit, false, false), Temp(hi, s.Fahrenheit, false, false), LensRamp);
        }

        private static Color R(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        /// <summary>Smooth colour ramp through the given (value, colour) stops.</summary>
        private static Color Ramp(double v, (double At, Color C)[] st)
        {
            if (v <= st[0].At) return st[0].C;
            for (int i = 1; i < st.Length; i++)
                if (v <= st[i].At)
                {
                    double t = (v - st[i - 1].At) / (st[i].At - st[i - 1].At);
                    Color a = st[i - 1].C, b = st[i].C;
                    return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
                }
            return st[st.Length - 1].C;
        }

        // red at the ends, green across the normal 12 V band
        private static readonly (double At, Color C)[] VoltStops =
            { (9.0, R(0xF04F48)), (11.0, R(0xF04F48)), (11.8, R(0xF0883E)), (12.4, R(0x3FB950)), (14.0, R(0x3FB950)), (14.5, R(0xF0883E)), (15.0, R(0xF04F48)), (16.0, R(0xF04F48)) };
        // green at light load, red approaching the hub's 10 A limit
        private static readonly (double At, Color C)[] AmpStops =
            { (0.0, R(0x3FB950)), (5.5, R(0x3FB950)), (7.5, R(0xE9C43C)), (9.0, R(0xF0883E)), (10.0, R(0xF04F48)) };
        // cold blue through teal to green, warming to orange (information only, no alarm meaning)
        private static readonly (double At, Color C)[] LensStops =
            { (-10.0, R(0x4A90E2)), (2.0, R(0x4A90E2)), (14.0, R(0x2DC8B8)), (26.0, R(0x3FB950)), (40.0, R(0xF0883E)) };

        /// <summary>1 F in degC: below this lens-minus-dew-point margin the gauge shows DEW RISK.</summary>
        internal static double RiskC = 1.0 / 1.8;   // DEW RISK warning margin (setting "Warn below"); StatusWindow sets it from the settings
        /// <summary>The margin above which the gauge is green: the DewSmart target less its 0.4 C settled band, kept inside the gauge and above the red band.</summary>
        internal static double MarginSafe(double targetC) => double.IsNaN(targetC) ? 2.1 : Math.Max(RiskC + 0.1, Math.Min(9.5, targetC));   // SAFE at or above the DewSmart target; CAUTION from 1 F up to the target; DEW RISK below 1 F
        private static Color MarginColorFor(double v, double safe) =>
            Ramp(v, new[] { (0.0, R(0xF04F48)), (RiskC, R(0xF04F48)), (RiskC + 0.01, R(0xF0883E)), (safe, R(0xF0883E)), (safe + 0.01, R(0x3FB950)), (10.0, R(0x3FB950)) });
        private static Color VoltRamp(double v) => Ramp(v, VoltStops);
        private static Color AmpRamp(double v) => Ramp(v, AmpStops);
        private static Color LensRamp(double v) => Ramp(v, LensStops);

        private static void Gauge(Graphics g, RectangleF area, string title, double value, double min, double max, bool ok,
            Band[]? bands, string valueText, string sub, Color subColor, string minLbl, string maxLbl, Func<double, Color>? gradient)
        {
            Center(g, title, F(10.5f, FontStyle.Bold), Muted, new RectangleF(area.X, area.Y + 8, area.Width, 16));
            float r = 38, cx = area.X + area.Width / 2, cy = area.Y + 84;
            var rect = new RectangleF(cx - r, cy - r, 2 * r, 2 * r);
            using (var track = new Pen(Track, 11) { StartCap = LineCap.Flat, EndCap = LineCap.Flat }) g.DrawArc(track, rect, 180, 180);
            if (gradient != null)
            {
                const int N = 50;
                for (int k = 0; k < N; k++)
                {
                    double v0 = min + (max - min) * k / N, v1 = min + (max - min) * (k + 1) / N;
                    var c = gradient((v0 + v1) / 2); if (!ok) c = Color.FromArgb(70, c);
                    using (var pen = new Pen(c, 11) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                        g.DrawArc(pen, rect, (float)(180 + 180.0 * k / N), 180f / N + 0.6f);
                }
            }
            foreach (var b in bands ?? new Band[0])
            {
                double t0 = Frac(b.From, min, max), t1 = Frac(b.To, min, max);
                float a0 = (float)(180 + t0 * 180) + 0.8f, sw = (float)((t1 - t0) * 180) - 1.6f;
                if (sw <= 0) continue;
                var c = ok ? b.Color : Color.FromArgb(70, b.Color);
                using (var pen = new Pen(c, 11) { StartCap = LineCap.Flat, EndCap = LineCap.Flat }) g.DrawArc(pen, rect, a0, sw);
            }
            // end labels
            Center(g, minLbl, F(9.5f), Muted, new RectangleF(cx - r - 18, cy + 4, 36, 14));
            Center(g, maxLbl, F(9.5f), Muted, new RectangleF(cx + r - 18, cy + 4, 36, 14));
            // needle
            double th = (180 + Frac(value, min, max) * 180) * Math.PI / 180.0;
            if (!ok) th = Math.PI;
            float L = r - 6; var tip = new PointF(cx + (float)(L * Math.Cos(th)), cy + (float)(L * Math.Sin(th)));
            double nx = -Math.Sin(th), ny = Math.Cos(th);
            var p1 = new PointF(cx + (float)(nx * 2.6), cy + (float)(ny * 2.6));
            var p2 = new PointF(cx - (float)(nx * 2.6), cy - (float)(ny * 2.6));
            var needle = ok ? Text : Muted;
            using (var br = new SolidBrush(needle)) g.FillPolygon(br, new[] { tip, p1, p2 });
            using (var br = new SolidBrush(Card)) g.FillEllipse(br, cx - 6, cy - 6, 12, 12);
            using (var br = new SolidBrush(needle)) g.FillEllipse(br, cx - 4, cy - 4, 8, 8);
            // readout
            Center(g, valueText, F(16, FontStyle.Bold), ok ? Text : Muted, new RectangleF(area.X, cy + 14, area.Width, 24));
            Center(g, sub, F(10.5f, FontStyle.Bold), subColor, new RectangleF(area.X, cy + 38, area.Width, 16));
        }

        private static double Frac(double v, double min, double max) =>
            double.IsNaN(v) ? 0 : Math.Max(0, Math.Min(1, (v - min) / (max - min)));

        // ------------------------------------------------------------------ outputs
        private static void Outputs(Graphics g, DashSnapshot s, int y)
        {
            var card = new Rectangle(10, y, 440, 118);
            FillCard(g, card);
            Section(g, card, L.T("OUTPUTS", "输出"));
            Pills(g, card.X + 14, y + 36, 412, s.UsbNames, s.Linked ? s.Usb : new bool[6], s.UsbLocked);
            Divider(g, card.X + 14, y + 68, 412);
            Pills(g, card.X + 14, y + 78, 412, s.DcNames, s.Linked ? s.Dc : new bool[5], s.DcLocked);
        }

        private static void Padlock(Graphics g, float x, float y, Color c)
        {
            using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y + 6, 9, 7);
            using (var pen = new Pen(c, 1.6f))
            {
                g.DrawArc(pen, x + 1.8f, y, 5.4f, 6, 180, 180);
                g.DrawLine(pen, x + 1.8f, y + 3, x + 1.8f, y + 6.5f);
                g.DrawLine(pen, x + 7.2f, y + 3, x + 7.2f, y + 6.5f);   // both legs: shackle closed
            }
        }

        private static void Pills(Graphics g, int x, int y, int w, string[] names, bool[] on, bool[] lk)
        {
            const int gap = 6; int n = names.Length; float pw = (w - gap * (n - 1)) / (float)n;
            for (int i = 0; i < n; i++)
            {
                var r = new RectangleF(x + i * (pw + gap), y, pw, 28);
                bool isOn = i < on.Length && on[i];
                using (var p = RoundRect(Rectangle.Round(r), 8))
                {
                    using (var b = new SolidBrush(isOn ? Color.FromArgb(0x1E, 0x4B, 0x2C) : Track)) g.FillPath(b, p);
                    using (var pen = new Pen(isOn ? Green : Line, 1.2f)) g.DrawPath(pen, p);
                }
                if (i < lk.Length && lk[i]) Padlock(g, r.X + 7, r.Y + 7, isOn ? Green : Color.FromArgb(0x8B, 0x94, 0xA5));   // in place of the status dot
                else using (var b = new SolidBrush(isOn ? Green : Color.FromArgb(0x5A, 0x63, 0x73))) g.FillEllipse(b, r.X + 8, r.Y + 10, 8, 8);
                Center(g, names[i], F(names[i].Length > 5 ? 9.5f : 11.5f, FontStyle.Bold), isOn ? Text : Muted, new RectangleF(r.X + 14, r.Y, r.Width - 14, r.Height));
            }
        }

        // ------------------------------------------------------------------ dew heaters
        private static void Heaters(Graphics g, DashSnapshot s, int y)
        {
            var card = new Rectangle(10, y, 440, 118);
            FillCard(g, card);
            Section(g, card, L.T("DEW HEATERS", "防露加热带"));
            using (var f = F(10)) using (var b = new SolidBrush(Color.FromArgb(0x5E, 0x67, 0x77)))
                g.DrawString(L.T("double-click badge: Auto / Manual / Switch", "双击标签：自动 / 手动 / 开关"), f, b, card.X + 226, card.Y + 10);
            for (int h = 0; h < 2; h++)
            {
                int ry = y + 38 + h * 38;
                using (var f = F(s.DewNames[h].Length > 5 ? 11.5f : 14, FontStyle.Bold)) using (var b = new SolidBrush(Text))
                {
                    var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap, LineAlignment = StringAlignment.Center };
                    g.DrawString(Fit(g, s.DewNames[h], f, 58), f, b, new RectangleF(card.X + 14, ry + 2, 62, 26), sf);
                }

                bool man = s.Linked && (s.Manual[h] || s.Fallback[h]);   // after a sensor fallback the heater really is in Manual
                bool sw = s.Linked && s.SwitchMode[h];
                var badge = new Rectangle(card.X + 76, ry + 3, 74, 24);
                bool smart = s.Linked && s.SmartActive[h];
                using (var p = RoundRect(badge, 12)) using (var b = new SolidBrush(smart ? Color.FromArgb(0x0C, 0x5A, 0x52) : sw ? Color.FromArgb(0x14, 0x2E, 0x52) : man ? Color.FromArgb(0x4A, 0x37, 0x12) : Color.FromArgb(0x10, 0x4A, 0x45))) g.FillPath(b, p);
                Center(g, !s.Linked ? "--" : sw ? L.T("SWITCH", "开关") : man ? L.T("MANUAL", "手动") : L.T("AUTO", "自动"), F(11, FontStyle.Bold), !s.Linked ? Muted : Color.White, badge);   // white on the mode colour (the tinted text looked disabled)
                if (s.DewLocked[h]) Padlock(g, card.X + 366, ry + 8, Muted);
                if (sw)
                {
                    var pill = new Rectangle(card.X + 164, ry + 3, 120, 24);
                    bool on = s.SwitchOn[h];
                    using (var p = RoundRect(pill, 8))
                    {
                        using (var b = new SolidBrush(on ? Color.FromArgb(0x1E, 0x4B, 0x2C) : Track)) g.FillPath(b, p);
                        using (var pen = new Pen(on ? Green : Line, 1.2f)) g.DrawPath(pen, p);
                    }
                    using (var b = new SolidBrush(on ? Green : Color.FromArgb(0x5A, 0x63, 0x73))) g.FillEllipse(b, pill.X + 10, pill.Y + 8, 8, 8);
                    Center(g, on ? L.T("ON", "开") : L.T("OFF", "关"), F(11.5f, FontStyle.Bold), on ? Text : Muted, new RectangleF(pill.X + 18, pill.Y, pill.Width - 18, pill.Height));
                    continue;
                }

                var bar = new Rectangle(card.X + 164, ry + 8, 190, 14);
                using (var p = RoundRect(bar, 7)) using (var b = new SolidBrush(Track)) g.FillPath(b, p);
                string right;
                int pc = Math.Max(0, Math.Min(100, s.Percent[h]));
                // The percent is only in force in Manual. In Auto the stored value is shown dimmed (the hub decides the power).
                if (s.Linked && pc > 0)
                {
                    var fill = new Rectangle(bar.X, bar.Y, Math.Max(14, bar.Width * pc / 100), bar.Height);
                    int a = man ? 255 : 70;
                    using (var p = RoundRect(fill, 7))
                    using (var b = new LinearGradientBrush(fill, Color.FromArgb(a, 0xF0, 0xB4, 0x4A), Color.FromArgb(a, 0xF0, 0x6A, 0x3E), LinearGradientMode.Horizontal))
                        g.FillPath(b, p);
                }
                right = !s.Linked ? "--" : (!man && !s.AutoOn[h]) ? L.T("OFF", "关") : pc + " %";
                using (var pen = new Pen(Line, 1)) using (var p = RoundRect(bar, 7)) g.DrawPath(pen, p);
                using (var f = F(12, FontStyle.Bold)) using (var b = new SolidBrush(man ? Text : Color.FromArgb(0x5E, 0x67, 0x77)))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                    g.DrawString(right, f, b, new RectangleF(card.X + 358, ry + 2, 68, 26), sf);
                }
                if (s.Linked && s.NoSensor[h])
                {
                    string t = s.Fallback[h] ? L.T("NO SENSOR - HEATER IN MANUAL", "无传感器 - 加热带处于手动")
                             : s.FallbackOn ? L.T("NO SENSOR - SWITCHING TO MANUAL", "无传感器 - 正在切换为手动") : L.T("NO SENSOR", "无传感器");
                    using (var f = F(10, FontStyle.Bold)) using (var b = new SolidBrush(DashboardControl.FlashOn ? Red : Amber))
                        g.DrawString(t, f, b, card.X + 164, ry + 24);
                }
            }
        }

        // ------------------------------------------------------------------ environment
        private static void Environment(Graphics g, DashSnapshot s, int y)
        {
            var card = new Rectangle(10, y, 440, EnvBaseH + (s.ShowGraph ? GraphExtra : 0));
            FillCard(g, card);
            Section(g, card, L.T("ENVIRONMENT", "环境"));
            // Graph checkbox, right-justified on the heading line
            {
                var cr = GraphCheckRect;
                var box = new Rectangle(cr.Right - 16, cr.Y + 4, 14, 14);
                using (var p = RoundRect(box, 3)) { using (var b = new SolidBrush(s.ShowGraph ? Teal : Track)) g.FillPath(b, p); using (var pen = new Pen(s.ShowGraph ? Teal : Muted, 1)) g.DrawPath(pen, p); }
                if (s.ShowGraph)
                    using (var pen = new Pen(Bg, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                        g.DrawLines(pen, new[] { new PointF(box.X + 3, box.Y + 7.5f), new PointF(box.X + 6, box.Y + 10.5f), new PointF(box.X + 11, box.Y + 3.5f) });
                using (var f = F(12, FontStyle.Bold)) using (var b = new SolidBrush(Muted))
                {
                    var sf = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(L.T("Graph", "曲线图"), f, b, new RectangleF(cr.X, cr.Y, cr.Width - 20, cr.Height), sf);
                }
            }
            string air = s.AhtOk ? Temp(s.AirC, s.Fahrenheit, false) : "--";
            string hum = s.AhtOk && !double.IsNaN(s.Humidity) ? s.Humidity.ToString("0.0", Inv) + " %" : "--";
            string dew = s.AhtOk ? Temp(s.DewPointC, s.Fahrenheit, false) : "--";
            Tile(g, card.X + 14, y + 36, 130, L.T("AIR", "气温"), air);
            Tile(g, card.X + 155, y + 36, 130, L.T("HUMIDITY", "湿度"), hum);
            Tile(g, card.X + 296, y + 36, 130, L.T("DEW POINT", "露点"), dew);
            if (s.ShowGraph) EnvGraph(g, s, GraphArea());
        }

        private static readonly Color Heat1Color = Color.FromArgb(0xF0, 0x4F, 0x48), Heat2Color = Color.FromArgb(0xFF, 0x9E, 0x94);
        private static Color[] SeriesColors() => new[] { AirColor, DewColor, LensColor, HumColor, Heat1Color, Heat2Color };
        private static string[] SeriesNames(DashSnapshot s) => new[] { L.T("Air", "气温"), L.T("Dew point", "露点"), L.T("Lens", "镜头"), L.T("Humidity %", "湿度 %"), s.DewNames[0] + " %", s.DewNames[1] + " %" };
        /// <summary>Graph area (logical) used by both drawing and hit-testing.</summary>
        private static Rectangle GraphArea() => new Rectangle(10 + 14, EnvY + EnvBaseH - 2, 440 - 28, GraphExtra - 6);
        private static Rectangle LegendCell(Rectangle area, int i)
        {
            int w = (area.Width - 20) / 3;
            int narrow = i == 2 ? 54 : 0;   // keep clear of the Clear button
            return new Rectangle(area.X + 10 + (i % 3) * w, area.Y + 5 + (i / 3) * 17, w - 4 - narrow, 16);
        }
        /// <summary>Which graph label (0-5) is at the point, or -1.</summary>
        public static int LegendHit(DashSnapshot s, Point p)
        {
            if (!s.ShowGraph) return -1;
            var area = GraphArea();
            if (ClearRect.Contains(p)) return -1;
            for (int i = 0; i < 6; i++) if (LegendCell(area, i).Contains(p)) return i;
            return -1;
        }
        private static readonly Color AirColor = Color.FromArgb(0x2D, 0xC8, 0xB8), DewColor = Color.FromArgb(0x58, 0xA6, 0xFF), LensColor = Color.FromArgb(0xF0, 0x88, 0x3E), HumColor = Color.FromArgb(0xB3, 0x8B, 0xFF);

        /// <summary>Air, dew point and lens temperature on the left axis, humidity on a right-hand % axis. Cheap: at most a few hundred points, repainted with the window.</summary>
        private static void EnvGraph(Graphics g, DashSnapshot s, Rectangle area)
        {
            using (var p = RoundRect(area, 8)) using (var b = new SolidBrush(Color.FromArgb(0x1B, 0x20, 0x28))) g.FillPath(b, p);
            // legend: six labels in two rows of three; clicking a label switches its line on or off (a switched-off label is dimmed)
            {
                var names = SeriesNames(s); var cols = SeriesColors();
                for (int i = 0; i < 6; i++)
                {
                    var cell = LegendCell(area, i); bool off = (s.GraphHidden & (1 << i)) != 0;
                    Color c = off ? Color.FromArgb(0x4A, 0x52, 0x60) : cols[i], tc = off ? Color.FromArgb(0x4A, 0x52, 0x60) : Muted;
                    using (var pen = new Pen(c, 2.5f) { DashStyle = s.Night ? NightDash(i) : DashStyle.Solid })
                        g.DrawLine(pen, cell.X, cell.Y + 8, cell.X + 12, cell.Y + 8);
                    using (var f = F(11)) using (var br = new SolidBrush(tc)) g.DrawString(Fit(g, names[i], f, cell.Width - 18), f, br, cell.X + 16, cell.Y + 1, StringFormat.GenericTypographic);
                }
            }
            {   // Clear button, right end of the first legend row (right of the Lens label)
                var cb = ClearRect;
                using (var p = RoundRect(cb, 6)) { using (var b = new SolidBrush(Track)) g.FillPath(b, p); using (var pen = new Pen(Line, 1)) g.DrawPath(pen, p); }
                Center(g, L.T("Clear", "清除"), F(11, FontStyle.Bold), Text, cb);
            }
            {   // - [span] + : how much time the graph shows
                int idx = Array.IndexOf(SpanSteps, s.SpanMin);
                foreach (var (rc, txt, enabled) in new[] { (MinusRect, "\u2212", idx != 0), (PlusRect, "+", idx != SpanSteps.Length - 1) })
                {
                    using (var p = RoundRect(rc, 5)) { using (var b = new SolidBrush(Track)) g.FillPath(b, p); using (var pen = new Pen(Line, 1)) g.DrawPath(pen, p); }
                    Center(g, txt, F(13, FontStyle.Bold), enabled ? Text : Color.FromArgb(0x4A, 0x52, 0x60), rc);
                }
                Center(g, SpanLabel(s.SpanMin), F(11, FontStyle.Bold), Muted, new Rectangle(MinusRect.Right, MinusRect.Y, PlusRect.X - MinusRect.Right, MinusRect.Height));
            }
            var pts = s.History;
            var plot = new Rectangle(area.X + 40, area.Y + 44, area.Width - 40 - 36, area.Height - 44 - 24);
            if (pts.Length < 2)
            {
                Center(g, L.T("Collecting data - a point is added every 30 seconds", "正在采集数据 - 每 30 秒添加一个点"), F(11), Muted, new RectangleF(area.X, plot.Y, area.Width, plot.Height));
                return;
            }
            double Conv(double c) => s.Fahrenheit ? c * 1.8 + 32 : c;
            double lo = double.MaxValue, hi = double.MinValue;
            double t1 = pts[pts.Length - 1].T, t0 = t1 - s.SpanMin * 60.0;   // the graph always shows the last SpanMin minutes
            foreach (var q in pts)
            {
                if (q.T < t0) continue;
                if ((s.GraphHidden & 1) == 0) Upd(q.Air);
                if ((s.GraphHidden & 2) == 0) Upd(q.Dew);
                if ((s.GraphHidden & 4) == 0) Upd(q.Lens);
            }
            void Upd(double v) { if (!double.IsNaN(v)) { double c = Conv(v); if (c < lo) lo = c; if (c > hi) hi = c; } }
            if (lo > hi) { lo = 0; hi = 10; }
            double padv = Math.Max(1.0, (hi - lo) * 0.1); lo -= padv; hi += padv;
            float X(double t) => plot.X + (float)((t - t0) / (t1 - t0) * plot.Width);
            float YT(double c) => plot.Bottom - (float)((Conv(c) - lo) / (hi - lo) * plot.Height);
            float YH(double h) => plot.Bottom - (float)(Math.Max(0, Math.Min(100, h)) / 100.0 * plot.Height);
            using (var grid = new Pen(Line, 1) { DashStyle = DashStyle.Dot })
                for (int i = 0; i <= 2; i++) { float yy = plot.Y + i * plot.Height / 2f; g.DrawLine(grid, plot.X, yy, plot.Right, yy); }
            using (var f = F(10)) using (var b = new SolidBrush(Muted))
            {
                var r = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                var l = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
                for (int i = 0; i <= 2; i++)
                {
                    float yy = plot.Y + i * plot.Height / 2f;
                    g.DrawString((hi - (hi - lo) * i / 2).ToString("0", Inv) + "\u00B0", f, b, new RectangleF(area.X, yy - 8, 38, 16), r);
                    g.DrawString((100 - 50 * i).ToString("0", Inv), f, b, new RectangleF(plot.Right + 4, yy - 8, 30, 16), l);
                }
                string left = "-" + SpanLabel(s.SpanMin);
                g.DrawString(left, f, b, plot.X, plot.Bottom + 4, StringFormat.GenericTypographic);
                g.DrawString(L.T("now", "现在"), f, b, plot.Right - Wide(g, L.T("now", "现在"), 10), plot.Bottom + 4, StringFormat.GenericTypographic);
            }
            var oldClip = g.Clip; g.SetClip(plot);
            var sc = SeriesColors();
            DashStyle ds(int i) => s.Night ? NightDash(i) : DashStyle.Solid;   // in red mode the lines differ by dash pattern, since colour is gone
            if ((s.GraphHidden & 8) == 0) Line_(g, pts, p => p.Hum, YH, X, sc[3], 1.4f, ds(3));
            if ((s.GraphHidden & 16) == 0) Line_(g, pts, p => p.Pct1, YH, X, sc[4], 1.6f, ds(4));
            if ((s.GraphHidden & 32) == 0) Line_(g, pts, p => p.Pct2, YH, X, sc[5], 1.6f, ds(5));
            if ((s.GraphHidden & 1) == 0) Line_(g, pts, p => p.Air, YT, X, sc[0], 1.8f, ds(0));
            if ((s.GraphHidden & 2) == 0) Line_(g, pts, p => p.Dew, YT, X, sc[1], 1.8f, ds(1));
            if ((s.GraphHidden & 4) == 0) Line_(g, pts, p => p.Lens, YT, X, sc[2], 1.8f, ds(2));
            g.Clip = oldClip;
        }

        private static DashStyle NightDash(int i) => i == 0 || i == 4 ? DashStyle.Solid : i == 1 || i == 5 ? DashStyle.Dash : i == 2 ? DashStyle.Dot : DashStyle.DashDot;

        private static void Line_(Graphics g, EnvPoint[] pts, Func<EnvPoint, double> val, Func<double, float> y, Func<double, float> x, Color c, float w, DashStyle dash = DashStyle.Solid)
        {
            using (var pen = new Pen(c, w) { LineJoin = LineJoin.Round, DashStyle = dash })
            {
                var run = new List<PointF>();
                void Flush() { if (run.Count > 1) g.DrawLines(pen, run.ToArray()); run.Clear(); }
                foreach (var q in pts)
                {
                    double v = val(q);
                    if (double.IsNaN(v)) { Flush(); continue; }
                    run.Add(new PointF(x(q.T), y(v)));
                }
                Flush();
            }
        }

        private static void Tile(Graphics g, int x, int y, int w, string label, string value)
        {
            var r = new Rectangle(x, y, w, 52);
            using (var p = RoundRect(r, 8)) using (var b = new SolidBrush(Color.FromArgb(0x1B, 0x20, 0x28))) g.FillPath(b, p);
            Center(g, label, F(10, FontStyle.Bold), Muted, new Rectangle(x, y + 5, w, 14));
            Center(g, value, F(18, FontStyle.Bold), value == "--" ? Muted : Text, new Rectangle(x, y + 20, w, 28));
        }

        // ------------------------------------------------------------------ helpers
        private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        private static string Temp(double c, bool f, bool delta, bool unit = true)
        {
            double v = f ? (delta ? c * 1.8 : c * 1.8 + 32) : c;
            return v.ToString("0.0", Inv) + (unit ? (f ? " °F" : " °C") : "");
        }

        private static void FillCard(Graphics g, Rectangle r)
        {
            using (var p = RoundRect(r, 12)) { using (var b = new SolidBrush(Card)) g.FillPath(b, p); using (var pen = new Pen(Line, 1)) g.DrawPath(pen, p); }
        }

        /// <summary>Section title with a thin rule under it (same idea as the headings in NINA's Switch panel).</summary>
        private static void Section(Graphics g, Rectangle card, string title)
        {
            using (var f = F(12, FontStyle.Bold)) using (var b = new SolidBrush(Muted))
                g.DrawString(title, f, b, card.X + 14, card.Y + 8);
            Divider(g, card.X + 14, card.Y + 30, card.Width - 28);
        }

        private static void Divider(Graphics g, int x, int y, int w)
        {
            using (var pen = new Pen(Line, 1)) g.DrawLine(pen, x, y, x + w, y);
        }

        /// <summary>Shortens text with an ellipsis until it fits maxW (measured, so it behaves the same on every GDI+).</summary>
        private static float Wide(Graphics g, string text, float size)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            using (var f = F(size)) return g.MeasureString(text, f, 10000, StringFormat.GenericTypographic).Width;
        }
        private static string Fit(Graphics g, string text, Font f, float maxW)
        {
            if (string.IsNullOrEmpty(text) || g.MeasureString(text, f, 10000, StringFormat.GenericTypographic).Width <= maxW) return text;
            for (int n = text.Length - 1; n > 0; n--)
            {
                string t = text.Substring(0, n).TrimEnd() + "\u2026";
                if (g.MeasureString(t, f, 10000, StringFormat.GenericTypographic).Width <= maxW) return t;
            }
            return "\u2026";
        }

        private static void Center(Graphics g, string text, Font f, Color c, RectangleF r)
        {
            text = Fit(g, text, f, r.Width - 4);
            using (f) using (var b = new SolidBrush(c))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
                g.DrawString(text, f, b, r, sf);
            }
        }

        private static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var p = new GraphicsPath(); int d = radius * 2;
            if (d > r.Height) d = r.Height; if (d > r.Width) d = r.Width;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
