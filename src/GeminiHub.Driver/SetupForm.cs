using System.Drawing;
using System.IO.Ports;
using System.Windows.Forms;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>The native Setup window opened from the ASCOM Chooser's Properties button (and by NINA's gear icon).</summary>
    internal sealed class SetupForm : Form
    {
        private static readonly object OpenLock = new object();
        private static SetupForm? _open;

        /// <summary>Show modally on the calling (STA) thread; a second call while open just brings the first forward.</summary>
        public static void ShowSetup()
        {
            lock (OpenLock) { if (_open != null) { try { _open.Invoke(new Action(() => _open.Activate())); } catch { } return; } }
            Application.EnableVisualStyles();
            using (var f = new SetupForm())
            {
                lock (OpenLock) _open = f;
                try { f.ShowDialog(); }
                finally { lock (OpenLock) _open = null; }
            }
        }

        private readonly HubSettings _s = DriverHost.Settings;
        private readonly ComboBox _port = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 120 };
        private readonly Button _refresh = new Button { Text = L.T("Refresh", "刷新"), AutoSize = true };
        private readonly Button _find = new Button { Text = L.T("Find hub", "查找集线器"), AutoSize = true };
        private readonly Label _findMsg = new Label { AutoSize = true, Text = "" };
        private readonly CheckBox _auto = new CheckBox { AutoSize = true, Text = L.T("Search all COM ports each time the driver connects (opens other serial devices, which can reset them)", "每次连接时搜索所有 COM 端口（会打开其他串口设备，可能使其复位）") };
        private readonly CheckBox _trace = new CheckBox { AutoSize = true, Text = L.T("Trace: log every command and reply (log folder button below)", "跟踪：记录每条命令和应答（见下方的日志文件夹按钮）") };
        private readonly CheckBox _csv = new CheckBox { AutoSize = true, Text = L.T("Data log (CSV): one line every", "数据记录（CSV）：每") };
        private readonly NumericUpDown _csvSec = new NumericUpDown { Minimum = 1, Maximum = 3600, Value = 10, Width = 60 };
        private readonly CheckBox _hideClose = new CheckBox { AutoSize = true, Text = DriverHost.Standalone ? L.T("Closing the window keeps the app running in the tray (otherwise it exits and frees the COM port)", "关闭窗口后应用继续在托盘运行（否则退出并释放 COM 端口）") : L.T("Closing the live window hides it to the tray icon (otherwise it closes)", "关闭实时窗口时隐藏到托盘图标（否则直接关闭）") };
        private readonly CheckBox _showWin = new CheckBox { AutoSize = true, Text = L.T("Show the live status window while connected", "连接时显示实时状态窗口") };
        private readonly RadioButton _c = new RadioButton { AutoSize = true, Text = "°C" };
        private readonly RadioButton _f = new RadioButton { AutoSize = true, Text = "°F" };
        private readonly RadioButton[] _auto2 = new RadioButton[2];
        private readonly RadioButton[] _man2 = new RadioButton[2];
        private readonly TrackBar[] _pct = new TrackBar[2];
        private readonly Label[] _pctLbl = new Label[2];
        private readonly Label[] _modeHelp = new Label[2];
        private readonly bool[] _dewTouched = new bool[2];
        private readonly CheckBox _fallback = new CheckBox { AutoSize = true, Text = L.T("In Auto mode, fall back to Manual if the temperature sensors are missing for", "自动模式下，若温度传感器缺失超过以下时间则回退到手动：") };
        private readonly NumericUpDown _delay = new NumericUpDown { Minimum = 1, Maximum = 600, Width = 60 };
        private readonly CheckBox _useFbPct = new CheckBox { AutoSize = true, Text = L.T("and then drive the heater at", "然后以此功率驱动加热带：") };
        private readonly NumericUpDown _fbPct = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 60 };
        private readonly CheckBox _restore = new CheckBox { AutoSize = true, Text = L.T("After the hub resets and reconnects, switch outputs back to what the program last set", "集线器复位并重新连接后，将各输出恢复为程序最后设置的状态") };
        private readonly System.Collections.Generic.SortedDictionary<int, TextBox> _names = new System.Collections.Generic.SortedDictionary<int, TextBox>();
        private CancellationTokenSource? _cts;

        private SetupForm()
        {
            Text = DriverHost.Standalone ? L.T("Gemini Hub Control - settings", "Gemini Hub Control - 设置")
                                         : L.T("Gemini Power & Data Hubs Advanced 3 - ASCOM settings", "Gemini Power & Data Hubs Advanced 3 - ASCOM 设置");
            if (L.Zh) Font = new Font("Microsoft YaHei UI", 9f);   // a face with Chinese glyphs
            AutoScaleMode = AutoScaleMode.Font;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;   // the Chooser/NINA window that launched us must not cover it
            ClientSize = new Size(560, 440);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildConnectionTab());
            tabs.TabPages.Add(BuildDewTab());
            tabs.TabPages.Add(BuildNamesTab());

            var ok = new Button { Text = L.T("OK", "确定"), DialogResult = DialogResult.OK, Width = 80 };
            var cancel = new Button { Text = L.T("Cancel", "取消"), DialogResult = DialogResult.Cancel, Width = 80 };
            var logs = new Button { Text = L.T("Open log folder", "打开日志文件夹"), AutoSize = true };
            logs.Click += (s, e) =>
            {
                try { var d = Path.Combine(DriverHost.Store.Dir, "logs"); Directory.CreateDirectory(d); System.Diagnostics.Process.Start("explorer.exe", d); } catch { }
            };
            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 40, Padding = new Padding(8, 6, 8, 6) };
            bottom.Controls.Add(cancel); bottom.Controls.Add(ok); bottom.Controls.Add(logs);
            Controls.Add(tabs); Controls.Add(bottom);
            AcceptButton = ok; CancelButton = cancel;

            ok.Click += (s, e) => Commit();
            FormClosed += (s, e) => { try { _cts?.Cancel(); } catch { } };
            _refresh.Click += (s, e) => FillPorts();
            _find.Click += (s, e) => FindHub();

            LoadValues();
        }

        // ---------------------------------------------------------------- tabs

        private static TableLayoutPanel Grid(int cols = 1) =>
            new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = cols, AutoScroll = true, Padding = new Padding(10) };

        private TabPage BuildConnectionTab()
        {
            var page = new TabPage(L.T("Connection", "连接"));
            var g = Grid();
            var row1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row1.Controls.Add(new Label { Text = L.T("COM port:", "COM 端口："), AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
            row1.Controls.Add(_port); row1.Controls.Add(_refresh); row1.Controls.Add(_find);
            g.Controls.Add(row1);
            g.Controls.Add(_findMsg);
            g.Controls.Add(_auto);
            g.Controls.Add(_trace);
            var csvRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            csvRow.Controls.Add(_csv); csvRow.Controls.Add(_csvSec);
            csvRow.Controls.Add(new Label { Text = L.T("seconds", "秒记录一行"), AutoSize = true, Margin = new Padding(4, 4, 0, 0) });
            g.Controls.Add(csvRow);
            g.Controls.Add(new Label { Text = L.T("Records ambient, humidity, dew point, lens temperature and both heaters in the log folder (one new file per connection).", "记录环境温度、湿度、露点、镜头温度和两路加热带，保存在日志文件夹中（每次连接新建一个文件）。"), AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = SystemColors.GrayText, Margin = new Padding(18, 0, 0, 4) });
            if (!DriverHost.Standalone) g.Controls.Add(_showWin);
            g.Controls.Add(_hideClose);
            var units = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            units.Controls.Add(new Label { Text = DriverHost.Standalone ? L.T("Temperature units:", "温度单位：") : L.T("Temperatures (status window and the Lens Temp / Dew Margin switches):", "温度单位（状态窗口以及“镜头温度 / 露点余量”开关）："), AutoSize = true, Margin = new Padding(0, 4, 8, 0) });
            units.Controls.Add(_c); units.Controls.Add(_f);
            g.Controls.Add(units);
            if (!DriverHost.Standalone) g.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = SystemColors.GrayText,
                Text = L.T("The Weather (ObservingConditions) device always reports \u00B0C, as the ASCOM standard requires. NINA reads switch names when it connects, so reconnect after changing this.", "天气（ObservingConditions）设备按 ASCOM 标准始终以 \u00B0C 报告。NINA 在连接时读取开关名称，因此更改后请重新连接。")
            });
            page.Controls.Add(g);
            return page;
        }

        private TabPage BuildDewTab()
        {
            var page = new TabPage(L.T("Dew heaters", "防露加热带"));
            var g = Grid();
            for (int i = 0; i < 2; i++)
            {
                int h = i;
                var box = new GroupBox { Text = L.T("DEW" + (i + 6) + " heater", "DEW" + (i + 6) + " 加热带"), AutoSize = true, Width = 500, Padding = new Padding(8) };
                var inner = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
                var seg = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _auto2[i] = new RadioButton { Text = L.T("Auto", "自动"), Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter, Width = 90, Height = 28 };
                _man2[i] = new RadioButton { Text = L.T("Manual", "手动"), Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter, Width = 90, Height = 28 };
                seg.Controls.Add(_auto2[i]); seg.Controls.Add(_man2[i]);
                _modeHelp[i] = new Label { AutoSize = true, MaximumSize = new Size(470, 0), ForeColor = SystemColors.GrayText };
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _pct[i] = new TrackBar { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = 1, LargeChange = 10, Width = 300 };
                _pctLbl[i] = new Label { AutoSize = true, Margin = new Padding(6, 10, 0, 0), Width = 60 };
                row.Controls.Add(new Label { Text = L.T("Power:", "功率："), AutoSize = true, Margin = new Padding(0, 10, 6, 0) });
                row.Controls.Add(_pct[i]); row.Controls.Add(_pctLbl[i]);
                inner.Controls.Add(seg); inner.Controls.Add(_modeHelp[i]); inner.Controls.Add(row);
                box.Controls.Add(inner);
                g.Controls.Add(box);
                EventHandler upd = (s2, e2) =>
                {
                    bool man = _man2[h].Checked;
                    _pct[h].Enabled = man;
                    _pctLbl[h].Text = man ? _pct[h].Value + " %" : L.T("(hub controls it)", "（由集线器控制）");
                    _modeHelp[h].Text = man
                        ? L.T("Manual: the heater runs at exactly the power set below.", "手动：加热带严格按下方设定的功率运行。")
                        : DriverHost.Standalone ? L.T("Auto: the hub holds the lens above the dew point on its own.", "自动：集线器自行将镜头保持在露点以上。")
                           : L.T("Auto: the hub holds the lens above the dew point on its own. Turn it on or off from NINA (value 1 / 0).", "自动：集线器自行将镜头保持在露点以上。可在 NINA 中开启或关闭（值 1 / 0）。");
                };
                _auto2[i].CheckedChanged += (s2, e2) => { _dewTouched[h] = true; upd(s2, e2); };
                _man2[i].CheckedChanged += (s2, e2) => { _dewTouched[h] = true; upd(s2, e2); };
                _pct[i].ValueChanged += (s2, e2) => { _dewTouched[h] = true; upd(s2, e2); };
            }
            var fb = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 14, 0, 0) };
            fb.Controls.Add(_fallback); fb.Controls.Add(_delay); fb.Controls.Add(new Label { Text = L.T("s", "秒"), AutoSize = true, Margin = new Padding(2, 6, 0, 0) });
            g.Controls.Add(fb);
            var fb2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(24, 0, 0, 0) };
            fb2.Controls.Add(_useFbPct); fb2.Controls.Add(_fbPct); fb2.Controls.Add(new Label { Text = L.T("%  (unchecked: keep the hub's stored Manual value)", "%（不勾选：保持集线器中存储的手动值）"), AutoSize = true, Margin = new Padding(2, 6, 0, 0) });
            g.Controls.Add(fb2);
            g.Controls.Add(_restore);
            _fallback.CheckedChanged += (s, e) => { _delay.Enabled = _useFbPct.Enabled = _fallback.Checked; _fbPct.Enabled = _fallback.Checked && _useFbPct.Checked; };
            _useFbPct.CheckedChanged += (s, e) => _fbPct.Enabled = _fallback.Checked && _useFbPct.Checked;
            page.Controls.Add(g);
            return page;
        }

        private TabPage BuildNamesTab()
        {
            var page = new TabPage(L.T("Switch names", "开关名称"));
            var g = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(10) };
            var note = new Label { Text = L.T("Leave blank to use the default name. Outputs and heaters: up to " + SwitchTable.MaxName + " characters. The same names show in the live window and in ASCOM (NINA reads them when it connects).",
                                              "留空则使用默认名称。输出口和加热带最多 " + SwitchTable.MaxName + " 个字符。实时窗口和 ASCOM 使用相同名称（NINA 在连接时读取）。"), Width = 400, Height = 34, ForeColor = SystemColors.GrayText };
            g.Controls.Add(note, 0, 0);
            g.SetColumnSpan(note, 2);
            var defaults = SwitchTable.DefaultNames;
            int row = 1;
            // USB / DC first, then the two heaters, then the remaining ASCOM-only switches.
            var order = new System.Collections.Generic.List<int>();
            for (int i = 0; i <= 10; i++) order.Add(i);
            order.Add(SwitchTable.HeaterKey(0)); order.Add(SwitchTable.HeaterKey(1));
            for (int i = 11; i < defaults.Count; i++) order.Add(i);
            foreach (int key in order)
            {
                bool heater = key >= SwitchTable.HeaterKey0;
                string def = heater ? "DEW" + (key - SwitchTable.HeaterKey0 + 6) : defaults[key];
                var l = new Label { Text = (heater ? L.T("Heater  ", "加热带  ") : key < 11 ? "" : key + "  ") + def, AutoSize = true, Margin = new Padding(0, 6, 8, 0) };
                var t = new TextBox { Width = 260, MaxLength = key <= 10 || heater ? SwitchTable.MaxName : 40 }; _names[key] = t;
                g.Controls.Add(l, 0, row); g.Controls.Add(t, 1, row); row++;
            }
            page.Controls.Add(g);
            return page;
        }

        // ---------------------------------------------------------------- data

        private void FillPorts()
        {
            var cur = _port.Text;
            _port.Items.Clear();
            try { _port.Items.AddRange(SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).Cast<object>().ToArray()); } catch { }
            _port.Text = cur;
        }

        private void LoadValues()
        {
            FillPorts();
            _port.Text = _s.Port;
            _auto.Checked = _s.AutoSearch; _trace.Checked = _s.Trace; _csv.Checked = _s.LogCsv; _csvSec.Value = Math.Max(1, Math.Min(3600, _s.LogCsvSeconds)); _showWin.Checked = _s.ShowStatusWindow; _hideClose.Checked = DriverHost.Standalone ? _s.AppHideOnClose : _s.HideOnClose;
            _f.Checked = _s.Fahrenheit; _c.Checked = !_s.Fahrenheit;
            for (int i = 0; i < 2; i++)
            {
                // The old "Switch" mode (2) is shown as Manual: the hub treats it as on/off, which Manual 100 % / 0 % covers.
                bool man = _s.DewModes[i] != 0;
                int pc = _s.DewManual[i] >= 0 ? _s.DewManual[i] : 50;
                try { var st = DriverHost.Hub.Status; if (st != null && man) pc = (int)Math.Round(st.DewManualPercent[i]); } catch { }
                _pct[i].Value = Math.Max(0, Math.Min(100, pc));
                _auto2[i].Checked = !man; _man2[i].Checked = man;
                _dewTouched[i] = false;
            }
            _fallback.Checked = _s.DewSensorFallback;
            _delay.Value = Math.Max(_delay.Minimum, Math.Min(_delay.Maximum, _s.DewFallbackDelaySec));
            _useFbPct.Checked = _s.DewFallbackPercent >= 0;
            _fbPct.Value = _s.DewFallbackPercent >= 0 ? Math.Min(100, _s.DewFallbackPercent) : 50;
            _restore.Checked = _s.RestoreOnReconnect;
            _delay.Enabled = _useFbPct.Enabled = _fallback.Checked; _fbPct.Enabled = _fallback.Checked && _useFbPct.Checked;
            foreach (var kv in _names)
                kv.Value.Text = _s.Names.TryGetValue(kv.Key, out var n) ? n : "";
            if (DriverHost.Hub.Running) _findMsg.Text = L.T("Connected: changing the port reconnects the hub.", "已连接：更改端口将重新连接集线器。");
        }

        private void FindHub()
        {
            if (DriverHost.Hub.Running)
            {
                _findMsg.Text = L.T("The hub is connected right now (that is the port in use). Disconnect first to search.", "集线器当前已连接（该端口正在使用）。请先断开再搜索。");
                return;
            }
            _find.Enabled = false; _cts = new CancellationTokenSource(); var ct = _cts.Token;
            bool dtr = _s.Dtr, rts = _s.Rts;
            var ports = SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
            _findMsg.Text = ports.Count == 0 ? L.T("No COM ports found.", "未找到 COM 端口。") : L.T("Searching...", "正在搜索...");
            if (ports.Count == 0) { _find.Enabled = true; return; }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string? found = null;
                try { found = PortFinder.Find(ports, dtr, rts, p => Post(() => _findMsg.Text = L.T("Trying ", "正在尝试 ") + p + "..."), ct); } catch { }
                Post(() =>
                {
                    _find.Enabled = true;
                    if (found != null) { _port.Text = found; _findMsg.Text = L.T("Found the hub on ", "在以下端口找到集线器：") + found + L.T(".", "。"); }
                    else if (!ct.IsCancellationRequested) _findMsg.Text = L.T("No Gemini hub answered on any COM port. Close other programs using it, then retry.", "没有 Gemini 集线器在任何 COM 端口上应答。请关闭占用端口的其他程序后重试。");
                });
            });
        }

        private void Post(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); } catch { }
        }

        private void Commit()
        {
            string oldPort = _s.Port; bool oldDtr = _s.Dtr, oldRts = _s.Rts;
            _s.Port = _port.Text.Trim();
            _s.AutoSearch = _auto.Checked; _s.Trace = _trace.Checked; _s.LogCsv = _csv.Checked; _s.LogCsvSeconds = (int)_csvSec.Value; _s.ShowStatusWindow = _showWin.Checked; if (DriverHost.Standalone) _s.AppHideOnClose = _hideClose.Checked; else _s.HideOnClose = _hideClose.Checked;
            _s.Fahrenheit = _f.Checked;
            _s.DewSensorFallback = _fallback.Checked; _s.DewFallbackDelaySec = (int)_delay.Value;
            _s.DewFallbackPercent = _useFbPct.Checked ? (int)_fbPct.Value : -1;
            _s.RestoreOnReconnect = _restore.Checked;
            for (int i = 0; i < 2; i++)
            {
                if (!_dewTouched[i]) continue;   // untouched heaters keep whatever they are doing
                int m = _man2[i].Checked ? 1 : 0;
                int pc = _pct[i].Value;
                _s.DewModes[i] = m;
                if (m == 1) _s.DewManual[i] = pc;
                try
                {
                    if (DriverHost.Hub.LinkUp)
                    {
                        DriverHost.Hub.SetDewMode(i + 1, (DewMode)m);
                        if (m == 1) DriverHost.Hub.SetDewValue(i + 1, pc);
                    }
                }
                catch { /* saved; applied when the hub next connects */ }
            }
            foreach (var kv in _names)
            {
                var t = kv.Value.Text.Trim();
                if (t.Length == 0) _s.Names.Remove(kv.Key); else _s.Names[kv.Key] = t;
            }
            DriverHost.ApplySettings(oldPort, oldDtr, oldRts);
        }
    }
}
