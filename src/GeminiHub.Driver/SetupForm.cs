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
        private readonly NumericUpDown _warn = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Width = 60 };
        private readonly Label _warnUnit = new Label { AutoSize = true, Margin = new Padding(2, 6, 0, 0) };
        private bool _warnShownF;
        private readonly CheckBox _useFbPct = new CheckBox { AutoSize = true, Text = L.T("and then drive the heater at", "然后以此功率驱动加热带：") };
        private readonly NumericUpDown _fbPct = new NumericUpDown { Minimum = 0, Maximum = 100, Width = 60 };
        private readonly CheckBox _restore = new CheckBox { AutoSize = true, Text = L.T("After the hub resets and reconnects, switch outputs back to what the program last set", "集线器复位并重新连接后，将各输出恢复为程序最后设置的状态") };
        private readonly System.Collections.Generic.SortedDictionary<int, TextBox> _names = new System.Collections.Generic.SortedDictionary<int, TextBox>();
        private readonly ComboBox[] _smMode = new ComboBox[2];
        private readonly ComboBox[] _pfCombo = new ComboBox[2];
        private readonly string[] _pfActive = { "", "" };
        private readonly bool[] _pfLoad = new bool[2];
        private readonly CheckBox[] _pfFreeze = new CheckBox[2];
        private readonly double[] _pfLoadBase = new double[2];   // learned power of the profile chosen in this window   // a profile was chosen in this window: its learned power is handed to DewSmart on OK
        private bool _pfBusy;
        private readonly NumericUpDown[] _smTarget = new NumericUpDown[2];
        private readonly Label[] _smWarn = new Label[2];
        private readonly NumericUpDown[] _smAbs = new NumericUpDown[2];
        private readonly Label[] _smAbsUnit = new Label[2];
        private readonly CheckBox _riskSound = new CheckBox { AutoSize = true, Text = L.T("Sound an alarm for DEW RISK or a missing temperature sensor (the warnings flash either way)", "出现“结露风险”或温度传感器缺失时发出警报声（无论是否开启，警告都会闪烁）") };
        private readonly NumericUpDown[] _smMax = new NumericUpDown[2];
        private readonly NumericUpDown[] _smCeil = new NumericUpDown[2];
        private readonly ComboBox[] _smRef = new ComboBox[2];
        private readonly List<Label> _smUnitLbls = new List<Label>();
        private bool _smShownF;     // unit the DewSmart temperature fields currently show
        private double SmDisp(double c) => _f.Checked ? c * 1.8 : c;
        // DewSmart target range: 2 to 8 F (1.1 to 4.5 C). Below about 2 F the sensor error alone can leave the lens wet; above 8 F only wastes power.
        private void WarnUnits()
        {
            bool toF = _f.Checked; _warnUnit.Text = toF ? "\u00B0F" : "\u00B0C";
            if (toF == _warnShownF) return;
            decimal v = _warn.Value;
            _warn.Minimum = 0.1M * (toF ? 1.8M : 1M); _warn.Maximum = 5M * (toF ? 1.8M : 1M);
            _warn.Value = Clampd((double)v * (toF ? 1.8 : 1 / 1.8), _warn.Minimum, _warn.Maximum);
            _warnShownF = toF;
        }
        private const decimal TargetMinC = 1.1M, TargetMaxC = 4.5M, TargetWarnC = 1.7M;
        private void TargetWarn(int i) { try { _smWarn[i].Text = SmC(_smTarget[i].Value) < (double)TargetWarnC - 1e-6 ? L.T("Under 3 °F is inside the sensor error: dew is possible. 4.5 °F is the default.", "低于 3 °F 在传感器误差范围内，可能结露。默认 4.5 °F。") : ""; } catch { } }
        private double SmC(decimal shown) => _f.Checked ? (double)shown / 1.8 : (double)shown;
        private static decimal Clampd(double v, decimal lo, decimal hi) => (decimal)Math.Max((double)lo, Math.Min((double)hi, v));
        /// <summary>Temperature fields follow the C/F choice on the Connection tab: convert what is shown and relabel.</summary>
        private void SmartUnits()
        {
            bool toF = _f.Checked; string u = toF ? "\u00B0F" : "\u00B0C";
            foreach (var l in _smUnitLbls) l.Text = u;
            foreach (var l in _smAbsUnit) if (l != null) l.Text = u;
            if (toF == _smShownF) return;
            for (int i = 0; i < 2; i++)
                if (_smAbs[i] != null)   // absolute temperature: offset conversion, 0 stays 0 (= off)
                {
                    decimal v = _smAbs[i].Value; _smAbs[i].Maximum = toF ? 176M : 80M;
                    _smAbs[i].Value = v <= 0 ? 0 : Clampd(toF ? (double)v * 1.8 + 32 : ((double)v - 32) / 1.8, 0M, _smAbs[i].Maximum);
                }
            double k = toF ? 1.8 : 1 / 1.8;
            for (int i = 0; i < 2; i++)
                foreach (var n in new[] { _smTarget[i], _smCeil[i] })
                {
                    decimal v = n.Value; n.Minimum = n == _smTarget[i] ? TargetMinC * (decimal)(toF ? 1.8 : 1.0) : 0M;
                    n.Maximum = (n == _smTarget[i] ? TargetMaxC : 40M) * (decimal)(toF ? 1.8 : 1.0);
                    n.Value = Clampd((double)v * k, n.Minimum, n.Maximum);
                }
            _smShownF = toF;
        }
        // ---- Bench simulation tab
        private readonly CheckBox _bnAht = new CheckBox { AutoSize = true, Text = L.T("Simulated Humidity/Air Temperature sensor Attached", "已连接模拟湿度/气温传感器") };
        private readonly CheckBox _bnLensS = new CheckBox { AutoSize = true, Text = L.T("Simulated Lens Temperature sensor attached", "已连接模拟镜头温度传感器") };
        private readonly NumericUpDown _bnAmb = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5M, Width = 70 };
        private readonly NumericUpDown _bnFall = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Width = 70 };
        private readonly NumericUpDown _bnFloor = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5M, Width = 70 };
        private readonly NumericUpDown _bnRh = new NumericUpDown { DecimalPlaces = 0, Minimum = 5, Maximum = 100, Width = 70 };
        private readonly NumericUpDown _bnRhRise = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5M, Minimum = -20, Maximum = 20, Width = 70 };
        private readonly ComboBox _bnSpeed = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
        private readonly NumericUpDown _bnSky = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Width = 70 };
        private readonly NumericUpDown _bnStrap = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5M, Width = 70 };
        private readonly NumericUpDown _bnGlass = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Width = 70 };
        private readonly NumericUpDown _bnLag = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5M, Minimum = 0.5M, Maximum = 60, Width = 70 };
        private readonly NumericUpDown _bnDead = new NumericUpDown { Minimum = 0, Maximum = 300, Width = 70 };
        private readonly ComboBox _bnHeater = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 70 };
        private readonly Label _bnLive = new Label { AutoSize = true, MaximumSize = new Size(500, 0), Margin = new Padding(0, 6, 0, 0) };
        private readonly List<Label> _bnAbsLbls = new List<Label>(), _bnDeltaLbls = new List<Label>(), _bnRateLbls = new List<Label>();
        private bool _bnShownF;
        private System.Windows.Forms.Timer? _bnTimer;
        private double BnShowAbs(double c) => _f.Checked ? c * 1.8 + 32 : c;
        private double BnAbsC(decimal v) => _f.Checked ? ((double)v - 32) / 1.8 : (double)v;
        private double BnShowDelta(double c) => _f.Checked ? c * 1.8 : c;
        private double BnDeltaC(decimal v) => _f.Checked ? (double)v / 1.8 : (double)v;
        private readonly Label[] _smState = new Label[2];
        private readonly Button[] _smReset = new Button[2];
        private System.Windows.Forms.Timer? _smTimer;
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
            ClientSize = new Size(560, 540);

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildConnectionTab());
            tabs.TabPages.Add(BuildDewTab());
            tabs.TabPages.Add(BuildSmartTab());
            tabs.TabPages.Add(BuildBenchTab());
            tabs.TabPages.Add(BuildNamesTab());

            // a scrolled TableLayoutPanel drops its bottom padding, which cut off the last line: end every tab with a spacer
            foreach (TabPage tp in tabs.TabPages)
                foreach (Control c in tp.Controls)
                    if (c is TableLayoutPanel tl) tl.Controls.Add(new Panel { Height = 16, Width = 1, Margin = new Padding(0) });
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
                        : DriverHost.Standalone ? L.T("Auto: the hub firmware or DewSmart keeps the lens above the dew point, as chosen on the AUTO tab (AUTO uses).", "自动：由集线器固件或 DewSmart 将镜头保持在露点以上（在“自动”页选择“自动模式使用”）。")
                           : L.T("Auto: the hub firmware or DewSmart keeps the lens above the dew point, as chosen on the AUTO tab (AUTO uses). Turn it on or off from NINA (value 1 / 0).", "自动：由集线器固件或 DewSmart 将镜头保持在露点以上（在“自动”页选择“自动模式使用”）。可在 NINA 中开启或关闭（值 1 / 0）。");
                };
                _auto2[i].CheckedChanged += (s2, e2) => { _dewTouched[h] = true; upd(s2, e2); };
                _man2[i].CheckedChanged += (s2, e2) => { _dewTouched[h] = true; upd(s2, e2); };
                _pct[i].ValueChanged += (s2, e2) => { _dewTouched[h] = true; upd(s2, e2); };
            }
            var wf = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 14, 0, 0) };
            wf.Controls.Add(new Label { Text = L.T("Warn (DEW RISK, flashing, full heater power) when the lens is less than", "镜头与露点之差小于以下值时报警（结露风险、闪烁、加热全功率）："), AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
            wf.Controls.Add(_warn); wf.Controls.Add(_warnUnit);
            wf.Controls.Add(new Label { Text = L.T("above the dew point", "高于露点"), AutoSize = true, Margin = new Padding(2, 6, 0, 0) });
            g.Controls.Add(wf);
            g.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(500, 0), Margin = new Padding(0, 2, 0, 0),
                Text = L.T("Default 1 \u00B0F. Above it, up to the DewSmart target, the gauge shows CAUTION only.", "默认 1 \u00B0F。高于此值直至 DewSmart 目标时仪表仅显示注意。") });
            _f.CheckedChanged += (s, e) => WarnUnits();
            _c.CheckedChanged += (s, e) => WarnUnits();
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

        private TabPage BuildSmartTab()
        {
            var page = new TabPage(L.T("AUTO", "自动"));
            var g = Grid();
            g.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(500, 0),
                Text = L.T("DewSmart keeps the lens a chosen number of degrees above the dew point (or the air temperature) with a PID controller that also learns the heater power usually needed. It works only while this program is connected. If the hub data goes stale, the sensors are missing, or the program disconnects, the heater goes back to the hub's own Auto mode.",
                           "DewSmart 使用 PID 控制器将镜头保持在露点（或气温）以上指定的温差，并学习通常所需的加热功率。仅在本程序连接期间有效。若集线器数据过期、传感器缺失或程序断开，加热带将回到集线器自身的自动模式。")
            });
            for (int i = 0; i < 2; i++)
            {
                int h = i;
                var box = new GroupBox { Text = L.T("DEW" + (i + 6) + " heater", "DEW" + (i + 6) + " 加热带"), AutoSize = true, Width = 500, Padding = new Padding(8) };
                var inner = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 1 };
                var r0 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _pfCombo[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
                _pfCombo[i].SelectedIndexChanged += (s3, e3) => ProfileChosen(h);
                var pfSave = new Button { Text = L.T("Save", "保存"), AutoSize = true };
                var pfSaveAs = new Button { Text = L.T("Save as...", "另存为..."), AutoSize = true };
                var pfDel = new Button { Text = L.T("Delete", "删除"), AutoSize = true };
                pfSave.Click += (s3, e3) => ProfileSave(h, false);
                pfSaveAs.Click += (s3, e3) => ProfileSave(h, true);
                pfDel.Click += (s3, e3) => ProfileDelete(h);
                r0.Controls.Add(new Label { Text = L.T("Profile", "配置"), AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                r0.Controls.Add(_pfCombo[i]); r0.Controls.Add(pfSave); r0.Controls.Add(pfSaveAs); r0.Controls.Add(pfDel);
                _pfFreeze[i] = new CheckBox { AutoSize = true, Text = L.T("Freeze learning", "冻结学习"), Margin = new Padding(8, 4, 0, 0), Enabled = false };
                var rf = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 2) };
                var pfImp = new Button { Text = L.T("Import...", "导入..."), AutoSize = true };
                pfImp.Click += (s3, e3) => ProfileImport(h);
                rf.Controls.Add(pfImp);
                _pfFreeze[i].Margin = new Padding(8, 6, 0, 0);
                _pfFreeze[i].Text = L.T("Freeze learning (this profile never learns, prompts or resets)", "冻结学习（此配置不再学习、提示或重置）");
                rf.Controls.Add(_pfFreeze[i]);
                var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _smMode[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 340, DropDownWidth = 420 };
                _smMode[i].Items.AddRange(new object[] { L.T("Hub firmware Auto", "集线器固件自动"), L.T("Hub firmware Auto, DewSmart only monitors", "集线器固件自动，DewSmart 仅监视"), L.T("DewSmart", "DewSmart") });
                r1.Controls.Add(new Label { Text = L.T("AUTO uses:", "自动模式使用："), AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
                r1.Controls.Add(_smMode[i]);
                _smMode[i].SelectedIndexChanged += (s3, e3) => SmartEnable(h);
                var r2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _smTarget[i] = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Minimum = TargetMinC, Maximum = TargetMaxC, Value = 2.5M, Width = 60 };
                _smWarn[i] = new Label { AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = Color.DarkOrange };
                _smTarget[i].ValueChanged += (s3, e3) => TargetWarn(h);
                _smMax[i] = new NumericUpDown { Minimum = 0, Maximum = 100, Value = 60, Width = 60 };
                r2.Controls.Add(new Label { Text = L.T("Keep the lens at least", "保持镜头高于露点至少"), AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                r2.Controls.Add(_smTarget[i]);
                var ul1 = new Label { Text = "\u00B0C", AutoSize = true, Margin = new Padding(4, 6, 0, 0) }; _smUnitLbls.Add(ul1);
                r2.Controls.Add(ul1);
                _smRef[i] = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110 };
                _smRef[i].Items.AddRange(new object[] { L.T("the dew point", "露点"), L.T("the air temp", "气温") });
                r2.Controls.Add(new Label { Text = L.T("above", "高于"), AutoSize = true, Margin = new Padding(4, 6, 4, 0) });
                r2.Controls.Add(_smRef[i]);
                var r2d = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                r2d.Controls.Add(new Label { Text = L.T("Max power", "最大功率"), AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                r2d.Controls.Add(_smMax[i]);
                r2d.Controls.Add(new Label { Text = "%", AutoSize = true, Margin = new Padding(2, 6, 0, 0) });
                var r2c = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _smCeil[i] = new NumericUpDown { DecimalPlaces = 1, Increment = 0.5M, Minimum = 0, Maximum = 40, Value = 5.5M, Width = 60 };
                var ul3 = new Label { Text = "\u00B0C", AutoSize = true, Margin = new Padding(4, 6, 0, 0) }; _smUnitLbls.Add(ul3);
                r2c.Controls.Add(new Label { Text = L.T("Cut the heater to 0 % if the lens is", "镜头高于气温达到"), AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                r2c.Controls.Add(_smCeil[i]); r2c.Controls.Add(ul3);
                r2c.Controls.Add(new Label { Text = L.T("above the air (0 = off)", "时关闭加热带（0 = 关闭）"), AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
                var r2e = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _smAbs[i] = new NumericUpDown { DecimalPlaces = 1, Increment = 1M, Minimum = 0, Maximum = 80, Value = 0, Width = 60 };
                _smAbsUnit[i] = new Label { Text = "\u00B0C", AutoSize = true, Margin = new Padding(4, 6, 0, 0) };
                r2e.Controls.Add(new Label { Text = L.T("Cut the heater to 0 % if the lens reaches", "镜头温度达到"), AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                r2e.Controls.Add(_smAbs[i]); r2e.Controls.Add(_smAbsUnit[i]);
                r2e.Controls.Add(new Label { Text = L.T("(0 = off)", "时关闭加热带（0 = 关闭）"), AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
                var r3 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                _smState[i] = new Label { AutoSize = true, MaximumSize = new Size(300, 0), Margin = new Padding(0, 6, 8, 0) };
                _smReset[i] = new Button { Text = L.T("Reset learning", "重置学习"), AutoSize = true };
                _smReset[i].Click += (s2, e2) =>
                {
                    if (MessageBox.Show(this, L.T("Forget what DewSmart learned for this heater? Do this after changing scope, heater strap or probe position.", "忘记 DewSmart 为该加热带学到的内容？更换望远镜、加热带或探头位置后请执行此操作。"), "DewSmart", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK)
                        try { DriverHost.Hub.ResetDewSmart(h + 1); } catch { }
                };
                r3.Controls.Add(_smState[i]); r3.Controls.Add(_smReset[i]);
                inner.Controls.Add(r0); inner.Controls.Add(rf); inner.Controls.Add(r1); inner.Controls.Add(r2); inner.Controls.Add(_smWarn[i]); inner.Controls.Add(r2d); inner.Controls.Add(r2c); inner.Controls.Add(r2e); inner.Controls.Add(r3);
                box.Controls.Add(inner);
                g.Controls.Add(box);
            }
            g.Controls.Add(_riskSound);
            g.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = SystemColors.GrayText,
                Text = L.T("AUTO uses chooses what the AUTO badge on the gauge window means for this heater. To try DewSmart first, pick \"Hub firmware Auto, DewSmart only monitors\" for a night or two: the CSV data log (Connection tab) records what DewSmart would command (Pid columns) next to what the hub does. Switching the heater to Manual or Switch turns DewSmart off until AUTO is chosen again. The first 20 minutes after a start are cautious (extra margin, lower power cap).",
                           "“自动模式使用”决定仪表窗口上“自动”标签对该加热带的含义。建议先选“集线器固件自动，DewSmart 仅监视”运行一两晚：CSV 数据记录（连接页）会在集线器实际输出旁记录 DewSmart 将会给出的指令（Pid 列）。将加热带切换为手动或开关会关闭 DewSmart，直到再次选择自动。每次启动后的前 20 分钟为谨慎模式（额外余量、较低功率上限）。")
            });
            _smTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _smTimer.Tick += (s2, e2) => RefreshSmart();
            _smTimer.Start();
            FormClosed += (s2, e2) => { try { _smTimer?.Stop(); _smTimer?.Dispose(); } catch { } };
            page.Controls.Add(g);
            return page;
        }

        private void ProfilesRefresh()
        {
            _pfBusy = true;
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    var c = _pfCombo[i]; c.Items.Clear(); c.Items.Add(L.T("(none)", "（无）"));
                    foreach (var pr in _s.DewProfiles) c.Items.Add(pr.Name);
                    int ix = _s.DewProfiles.FindIndex(pr => pr.Name == _pfActive[i]);
                    if (ix < 0) _pfActive[i] = "";
                    c.SelectedIndex = ix + 1;
                    _pfFreeze[i].Enabled = ix >= 0;
                    _pfFreeze[i].Checked = ix >= 0 && _s.DewProfiles[ix].Frozen;
                }
            }
            finally { _pfBusy = false; }
        }

        private void ProfileChosen(int h)
        {
            if (_pfBusy) return;
            int ix = _pfCombo[h].SelectedIndex;
            if (ix <= 0) { _pfActive[h] = ""; _pfLoad[h] = false; _pfFreeze[h].Enabled = false; _pfFreeze[h].Checked = false; return; }
            var pr = _s.DewProfiles[ix - 1];
            _pfFreeze[h].Enabled = true; _pfFreeze[h].Checked = pr.Frozen;
            _pfActive[h] = pr.Name; _pfLoad[h] = true; _pfLoadBase[h] = pr.Baseline;
            _smMax[h].Value = Math.Max(0, Math.Min(100, pr.MaxPct));   // equipment only: target, reference and the air cut-off stay as set on this tab
            _smAbs[h].Value = pr.CeilAbsC <= 0 ? 0 : Clampd(_f.Checked ? pr.CeilAbsC * 1.8 + 32 : pr.CeilAbsC, 0M, _smAbs[h].Maximum);
        }

        private DewProfile ProfileFromForm(int h, string name, double baseline) => new DewProfile
        {
            Name = name, Target = Math.Round(SmC(_smTarget[h].Value), 2), Ref = Math.Max(0, _smRef[h].SelectedIndex),
            MaxPct = (int)_smMax[h].Value, CeilAboveAmbC = Math.Round(SmC(_smCeil[h].Value), 2),
            CeilAbsC = _smAbs[h].Value <= 0 ? 0 : Math.Round(_f.Checked ? ((double)_smAbs[h].Value - 32) / 1.8 : (double)_smAbs[h].Value, 2),
            Baseline = Math.Max(0, Math.Min(100, baseline)), Frozen = _pfFreeze[h].Checked
        };

        private static string FileFilter => L.T("GeminiHub DewSmart profile (*.dewprofile)|*.dewprofile|All files (*.*)|*.*", "GeminiHub DewSmart 配置 (*.dewprofile)|*.dewprofile|所有文件 (*.*)|*.*");

        private void ProfileSave(int h, bool asNew)
        {
            string name = _pfActive[h]; string? file = null;
            if (asNew || name.Length == 0)
            {
                // the standard Windows Save As window: the profile is also written to a file the user chooses
                using (var sfd = new SaveFileDialog { Title = L.T("Save equipment profile as", "配置另存为"), Filter = FileFilter, DefaultExt = "dewprofile", AddExtension = true, OverwritePrompt = true, FileName = name.Length > 0 ? name : "AP155 profile" })
                {
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;
                    file = sfd.FileName;
                }
                name = System.IO.Path.GetFileNameWithoutExtension(file).Replace("|", " ").Trim();
                if (name.Length == 0) return;
            }
            int ix = _s.DewProfiles.FindIndex(pr => pr.Name == name);
            if (ix < 0 && _s.DewProfiles.Count >= 40) { MessageBox.Show(this, L.T("At most 40 profiles.", "最多 40 个配置。")); return; }
            double basePct = _pfLoad[h] ? _pfLoadBase[h] : (_pfActive[h] == name || _pfActive[h].Length == 0 ? DriverHost.Hub.LiveLearned(h + 1) : _s.DewSmartBaseline[h]);   // a just-chosen profile has not been handed to DewSmart yet
            var np = ProfileFromForm(h, name, basePct);
            if (ix >= 0) _s.DewProfiles[ix] = np; else _s.DewProfiles.Add(np);
            _pfActive[h] = name;
            ProfilesRefresh();
            if (file != null)
                try { DewProfileFile.Write(file, np); }
                catch (Exception ex) { MessageBox.Show(this, L.T("The profile was saved in the program but the file could not be written: ", "配置已保存在程序中，但无法写入文件：") + ex.Message, "DewSmart"); }
        }

        private void ProfileImport(int h)
        {
            using (var ofd = new OpenFileDialog { Title = L.T("Import equipment profile", "导入配置"), Filter = FileFilter, DefaultExt = "dewprofile" })
            {
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                var p = DewProfileFile.Read(ofd.FileName);
                if (p == null || p.Name.Length == 0) { MessageBox.Show(this, L.T("That file is not a DewSmart profile.", "该文件不是 DewSmart 配置。"), "DewSmart"); return; }
                int ix = _s.DewProfiles.FindIndex(pr => pr.Name == p.Name);
                if (ix >= 0 && MessageBox.Show(this, L.T("A profile named \"" + p.Name + "\" exists. Replace it?", "已有名为“" + p.Name + "”的配置。是否替换？"), "DewSmart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (ix < 0 && _s.DewProfiles.Count >= 40) { MessageBox.Show(this, L.T("At most 40 profiles.", "最多 40 个配置。")); return; }
                if (ix >= 0) _s.DewProfiles[ix] = p; else _s.DewProfiles.Add(p);
                ProfilesRefresh();
                int sel = _s.DewProfiles.FindIndex(pr => pr.Name == p.Name);
                if (sel >= 0) _pfCombo[h].SelectedIndex = sel + 1;     // choosing it loads its settings and learned power (applied on OK)
            }
        }

        private void ProfileDelete(int h)
        {
            string name = _pfActive[h]; if (name.Length == 0) return;
            if (MessageBox.Show(this, L.T("Delete the profile \"" + name + "\"?", "删除配置“" + name + "”？"), "DewSmart", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _s.DewProfiles.RemoveAll(pr => pr.Name == name);
            for (int i = 0; i < 2; i++) if (_pfActive[i] == name) { _pfActive[i] = ""; _pfLoad[i] = false; }
            ProfilesRefresh();
        }

        internal static string? PromptName(IWin32Window owner, string text, string initial)
        {
            using (var f = new Form { Text = "DewSmart", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(420, 110), MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false })
            {
                var lbl = new Label { Text = text, Left = 12, Top = 10, Width = 396, Height = 32 };
                var tb = new TextBox { Left = 12, Top = 44, Width = 396, MaxLength = 40, Text = initial ?? "" };
                var ok = new Button { Text = "OK", Left = 252, Top = 76, Width = 75, DialogResult = DialogResult.OK };
                var cancel = new Button { Text = L.T("Cancel", "取消"), Left = 333, Top = 76, Width = 75, DialogResult = DialogResult.Cancel };
                f.Controls.AddRange(new Control[] { lbl, tb, ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
                return f.ShowDialog(owner) == DialogResult.OK ? tb.Text.Trim() : null;
            }
        }

        /// <summary>The target, reference, power cap and ceiling only matter while DewSmart runs (Monitor or Active); with Off (hub Auto/Manual) they are greyed out.</summary>
        private void SmartEnable(int i)
        {
            bool on = _smMode[i].SelectedIndex > 0;
            _smTarget[i].Enabled = _smRef[i].Enabled = _smMax[i].Enabled = _smCeil[i].Enabled = _smAbs[i].Enabled = on;
            _smReset[i].Enabled = on;
        }

        private void SmartUnitsChanged(object? sender, EventArgs e) { try { SmartUnits(); } catch { } }

        private void RefreshSmart()
        {
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    var d = DriverHost.Hub.DewSmart(i + 1);
                    string t = d.Mode == DewSmartMode.Off ? "" : d.State;
                    if (d.Mode != DewSmartMode.Off && !double.IsNaN(d.MarginC))
                        { string mu = _f.Checked ? $"{d.MarginC * 1.8:0.0}\u00B0F" : $"{d.MarginC:0.0}\u00B0C"; t += L.T($"  |  margin {mu}, learned power {d.BaselinePct:0}%, now {d.SuggestPct:0}%", $"  |  余量 {mu}，已学习功率 {d.BaselinePct:0}%，当前 {d.SuggestPct:0}%"); }
                    _smState[i].Text = t;
                }
                catch { }
            }
        }

        private TabPage BuildBenchTab()
        {
            var page = new TabPage(L.T("Simulation", "模拟"));
            var g = Grid();
            g.Controls.Add(new Label
            {
                AutoSize = true, MaximumSize = new Size(500, 0), ForeColor = Color.DarkRed,
                Text = L.T("Tests everything without the hub. While the COM port is set to Simulator, the program uses a built-in SIMULATED hub (every program using the driver sees it, including NINA): the outputs and both heaters work, the hub's Auto mode and DewSmart react to the simulated night, and no real COM port is used. Choose Simulator on the first tab to run it, and set the night below.",
                           "无需集线器即可测试全部功能。COM 端口设为 Simulator 期间，程序使用内置的模拟集线器（所有使用本驱动的程序都会看到，包括 NINA）：输出口和两个加热带均可工作，集线器自动模式和 DewSmart 会对模拟夜晚作出反应，真实 COM 端口不受影响。请在第一个选项卡中选择 COM 端口“Simulator”来运行，并在下方设置夜晚条件。")
            });
            g.Controls.Add(_bnAht);
            g.Controls.Add(_bnLensS);
            FlowLayoutPanel Row(string lead, Control c, string unit, List<Label>? unitList, string tail = "")
            {
                var r = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                r.Controls.Add(new Label { Text = lead, AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
                r.Controls.Add(c);
                var ul = new Label { Text = unit, AutoSize = true, Margin = new Padding(4, 6, 0, 0) }; unitList?.Add(ul);
                r.Controls.Add(ul);
                if (tail.Length > 0) r.Controls.Add(new Label { Text = tail, AutoSize = true, Margin = new Padding(6, 6, 0, 0), ForeColor = SystemColors.GrayText });
                return r;
            }
            var night = new GroupBox { Text = L.T("The night", "夜晚"), AutoSize = true, Width = 500, Padding = new Padding(8) };
            var nl = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            nl.Controls.Add(Row(L.T("Air temperature at the start", "起始气温"), _bnAmb, "\u00B0C", _bnAbsLbls));
            nl.Controls.Add(Row(L.T("Air temperature falls by", "气温每小时下降"), _bnFall, "\u00B0C", _bnRateLbls, L.T("per hour", "")));
            nl.Controls.Add(Row(L.T("...and stops falling at", "...并在此温度停止下降"), _bnFloor, "\u00B0C", _bnAbsLbls));
            nl.Controls.Add(Row(L.T("Relative humidity at the start", "起始相对湿度"), _bnRh, "%", null));
            nl.Controls.Add(Row(L.T("Humidity changes by", "湿度每小时变化"), _bnRhRise, L.T("points", "个百分点"), null, L.T("per hour (+ = damper)", "（正数 = 更潮湿）")));
            night.Controls.Add(nl); g.Controls.Add(night);
            var lens = new GroupBox { Text = L.T("Lens and heater strap", "镜头与加热带"), AutoSize = true, Width = 500, Padding = new Padding(8) };
            var ll = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
            ll.Controls.Add(Row(L.T("Clear sky cools the lens below the air by", "晴空使镜头低于气温"), _bnSky, "\u00B0C", _bnDeltaLbls));
            ll.Controls.Add(Row(L.T("The strap warms the lens by", "加热带使镜头升温"), _bnStrap, "\u00B0C", _bnDeltaLbls, L.T("at 100 % power", "（100% 功率时）")));
            ll.Controls.Add(Row(L.T("The front glass is colder than the lens probe by", "镜头前玻璃比镜头探头更冷"), _bnGlass, "\u00B0C", _bnDeltaLbls, L.T("0 = same as the probe; only used to judge protection", "0 = 与探头相同；仅用于评估防露效果")));
            ll.Controls.Add(Row(L.T("Lens response time", "镜头响应时间"), _bnLag, L.T("minutes", "分钟"), null, L.T("typical 4-10", "")));
            ll.Controls.Add(Row(L.T("Delay before the strap has any effect", "加热带开始生效前的延迟"), _bnDead, L.T("seconds", "秒"), null));
            ll.Controls.Add(Row(L.T("The heater that warms the lens sensor", "为镜头传感器加热的加热带"), _bnHeater, "", null));
            lens.Controls.Add(ll); g.Controls.Add(lens);
            g.Controls.Add(Row(L.T("Speed: simulated time runs", "速度：模拟时间运行速度为"), _bnSpeed, L.T("times faster than real time", "倍实时"), null));
            var btns = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            var apply = new Button { Text = L.T("Apply and restart the night", "应用并重新开始"), AutoSize = true };
            var defs = new Button { Text = L.T("Typical clear night", "典型晴夜"), AutoSize = true };
            btns.Controls.Add(apply); btns.Controls.Add(defs); g.Controls.Add(btns);
            g.Controls.Add(_bnLive);
            _bnSpeed.Items.AddRange(new object[] { "1", "10", "60" });
            _bnHeater.Items.AddRange(new object[] { "DEW6", "DEW7" });
            apply.Click += (s2, e2) => { try { CommitBench(true); } catch { } };
            defs.Click += (s2, e2) => { try { LoadBench(new HubSettings()); } catch { } };
            _bnTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _bnTimer.Tick += (s2, e2) => RefreshBench();
            _bnTimer.Start();
            FormClosed += (s2, e2) => { try { _bnTimer?.Stop(); _bnTimer?.Dispose(); } catch { } };
            _f.CheckedChanged += (s2, e2) => { try { BenchUnits(); } catch { } };
            page.Controls.Add(g);
            return page;
        }

        /// <summary>Show a settings object's bench values in the current unit.</summary>
        private void LoadBench(HubSettings b)
        {
            bool f = _f.Checked; _bnShownF = f;
            string uA = f ? "\u00B0F" : "\u00B0C";
            foreach (var l in _bnAbsLbls) l.Text = uA;
            foreach (var l in _bnDeltaLbls) l.Text = uA;
            foreach (var l in _bnRateLbls) l.Text = uA;
            _bnAmb.Minimum = (decimal)BnShowAbs(-40); _bnAmb.Maximum = (decimal)BnShowAbs(50);
            _bnFloor.Minimum = (decimal)BnShowAbs(-60); _bnFloor.Maximum = (decimal)BnShowAbs(50);
            _bnFall.Minimum = (decimal)BnShowDelta(-5); _bnFall.Maximum = (decimal)BnShowDelta(15);
            _bnSky.Minimum = 0; _bnSky.Maximum = (decimal)BnShowDelta(15);
            _bnStrap.Minimum = 0; _bnStrap.Maximum = (decimal)BnShowDelta(30);
            _bnGlass.Minimum = 0; _bnGlass.Maximum = (decimal)BnShowDelta(10);
            _bnAmb.Value = Clampd(BnShowAbs(b.BenchAmbientC), _bnAmb.Minimum, _bnAmb.Maximum);
            _bnFloor.Value = Clampd(BnShowAbs(b.BenchFloorC), _bnFloor.Minimum, _bnFloor.Maximum);
            _bnFall.Value = Clampd(BnShowDelta(b.BenchFallCPerHour), _bnFall.Minimum, _bnFall.Maximum);
            _bnSky.Value = Clampd(BnShowDelta(b.BenchLensBelowAirC), _bnSky.Minimum, _bnSky.Maximum);
            _bnStrap.Value = Clampd(BnShowDelta(b.BenchStrapRiseC), _bnStrap.Minimum, _bnStrap.Maximum);
            _bnGlass.Value = Clampd(BnShowDelta(b.BenchGlassBelowProbeC), _bnGlass.Minimum, _bnGlass.Maximum);
            _bnRh.Value = Clampd(b.BenchHumidity, _bnRh.Minimum, _bnRh.Maximum);
            _bnRhRise.Value = Clampd(b.BenchHumidityRisePerHour, _bnRhRise.Minimum, _bnRhRise.Maximum);
            _bnLag.Value = Clampd(b.BenchLagMinutes, _bnLag.Minimum, _bnLag.Maximum);
            _bnDead.Value = Clampd(b.BenchDeadTimeSec, _bnDead.Minimum, _bnDead.Maximum);
            string sp = ((int)Math.Round(b.BenchSpeed)).ToString(System.Globalization.CultureInfo.InvariantCulture);
            {   // a saved speed that is not in the list (older versions) snaps to the nearest choice
                int best = 0; double bd = double.MaxValue;
                for (int k = 0; k < _bnSpeed.Items.Count; k++)
                {
                    double v = double.Parse(_bnSpeed.Items[k]!.ToString()!, System.Globalization.CultureInfo.InvariantCulture);
                    if (Math.Abs(v - b.BenchSpeed) < bd) { bd = Math.Abs(v - b.BenchSpeed); best = k; }
                }
                _bnSpeed.SelectedIndex = best;
            }
            _bnHeater.SelectedIndex = b.BenchHeater == 2 ? 1 : 0;
        }

        /// <summary>The C/F choice changed: re-express what is shown without changing the underlying temperatures.</summary>
        private void BenchUnits()
        {
            bool toF = _f.Checked; if (toF == _bnShownF) return;
            // read in the old unit, then show in the new one
            var t = new HubSettings();
            Func<decimal, double> absOld = v => _bnShownF ? ((double)v - 32) / 1.8 : (double)v;
            Func<decimal, double> dOld = v => _bnShownF ? (double)v / 1.8 : (double)v;
            t.BenchAmbientC = absOld(_bnAmb.Value); t.BenchFloorC = absOld(_bnFloor.Value);
            t.BenchFallCPerHour = dOld(_bnFall.Value); t.BenchLensBelowAirC = dOld(_bnSky.Value); t.BenchStrapRiseC = dOld(_bnStrap.Value); t.BenchGlassBelowProbeC = dOld(_bnGlass.Value);
            t.BenchHumidity = (double)_bnRh.Value; t.BenchHumidityRisePerHour = (double)_bnRhRise.Value;
            t.BenchLagMinutes = (double)_bnLag.Value; t.BenchDeadTimeSec = (double)_bnDead.Value;
            t.BenchSpeed = double.Parse(_bnSpeed.SelectedItem?.ToString() ?? "10", System.Globalization.CultureInfo.InvariantCulture);
            t.BenchHeater = _bnHeater.SelectedIndex == 1 ? 2 : 1;
            LoadBench(t);
        }

        private void CommitBench(bool restart)
        {
            bool wasOn = _s.BenchSimEnabled;
            _s.BenchAmbientC = Math.Round(BnAbsC(_bnAmb.Value), 2);
            _s.BenchFloorC = Math.Round(BnAbsC(_bnFloor.Value), 2);
            _s.BenchFallCPerHour = Math.Round(BnDeltaC(_bnFall.Value), 3);
            _s.BenchLensBelowAirC = Math.Round(BnDeltaC(_bnSky.Value), 2);
            _s.BenchStrapRiseC = Math.Round(BnDeltaC(_bnStrap.Value), 2);
            _s.BenchGlassBelowProbeC = Math.Round(BnDeltaC(_bnGlass.Value), 2);
            _s.BenchHumidity = (double)_bnRh.Value; _s.BenchHumidityRisePerHour = (double)_bnRhRise.Value;
            _s.BenchLagMinutes = (double)_bnLag.Value; _s.BenchDeadTimeSec = (double)_bnDead.Value;
            _s.BenchSpeed = double.Parse(_bnSpeed.SelectedItem?.ToString() ?? "10", System.Globalization.CultureInfo.InvariantCulture);
            _s.BenchHeater = _bnHeater.SelectedIndex == 1 ? 2 : 1;
            _s.BenchHumiditySensor = _bnAht.Checked; _s.BenchLensSensor = _bnLensS.Checked;
            if (restart) _s.BenchResetCount++;
            if (restart && _s.BenchSimEnabled && !wasOn) { }   // the model restarts by itself on enabling
        }

        private void RefreshBench()
        {
            try
            {
                var b = DriverHost.Hub.Bench;
                if (!_s.BenchSimEnabled) { _bnLive.Text = L.T("Simulation is off (choose the COM port Simulator to run it).", "模拟已关闭（将 COM 端口选为 Simulator 即可运行）。"); return; }
                var ts = TimeSpan.FromSeconds(b.SimSec);
                string T(double c) => _f.Checked ? $"{c * 1.8 + 32:0.0}\u00B0F" : $"{c:0.0}\u00B0C";
                _bnLive.Text = L.T("Simulated night: ", "模拟夜晚：") + $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
                    + $"   air {T(b.AmbientC)}   RH {b.Humidity:0}%   dew point {T(b.DewPointC)}   lens {T(b.LensC)}   margin {(_f.Checked ? (b.LensC - b.DewPointC) * 1.8 : b.LensC - b.DewPointC):0.0}\u00B0   heater {b.UsedHeaterPct:0}%";
            }
            catch { }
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
            _port.Items.Add(TransportFactory.SimulatorPort);   // the built-in simulated hub: no board needed
            _port.Text = cur;
        }

        private void LoadValues()
        {
            FillPorts();
            _port.Text = _s.Port;
            _auto.Checked = _s.AutoSearch; _trace.Checked = _s.Trace; _csv.Checked = _s.LogCsv; _csvSec.Value = Math.Max(1, Math.Min(3600, _s.LogCsvSeconds)); _showWin.Checked = _s.ShowStatusWindow; _hideClose.Checked = DriverHost.Standalone ? _s.AppHideOnClose : _s.HideOnClose; _riskSound.Checked = _s.DewRiskSound;
            _f.Checked = _s.Fahrenheit; _c.Checked = !_s.Fahrenheit;
            _f.CheckedChanged -= SmartUnitsChanged; _f.CheckedChanged += SmartUnitsChanged;
            for (int i = 0; i < 2; i++)
            {
                // The old "Switch" mode (2) is shown as Manual: the hub treats it as on/off, which Manual 100 % / 0 % covers.
                bool man = _s.DewModes[i] != 0;
                int pc = _s.DewManual[i] >= 0 ? _s.DewManual[i] : 50;
                try { var st = DriverHost.Hub.Status; if (st != null && man) pc = (int)Math.Round(st.DewOutputPct[i]); } catch { }
                _pct[i].Value = Math.Max(0, Math.Min(100, pc));
                _auto2[i].Checked = !man; _man2[i].Checked = man;
                _dewTouched[i] = false;
            }
            _warnShownF = _f.Checked;
            _warn.Minimum = 0.1M * (_f.Checked ? 1.8M : 1M); _warn.Maximum = 5M * (_f.Checked ? 1.8M : 1M);
            _warn.Value = Clampd(_s.DewWarnMarginC * (_f.Checked ? 1.8 : 1.0), _warn.Minimum, _warn.Maximum);
            _warnUnit.Text = _f.Checked ? "\u00B0F" : "\u00B0C";
            _fallback.Checked = _s.DewSensorFallback;
            _delay.Value = Math.Max(_delay.Minimum, Math.Min(_delay.Maximum, _s.DewFallbackDelaySec));
            _useFbPct.Checked = _s.DewFallbackPercent >= 0;
            _fbPct.Value = _s.DewFallbackPercent >= 0 ? Math.Min(100, _s.DewFallbackPercent) : 50;
            _restore.Checked = _s.RestoreOnReconnect;
            for (int i = 0; i < 2; i++)
            {
                _smMode[i].SelectedIndex = Math.Max(0, Math.Min(2, _s.DewAutoEngine[i]));
                SmartEnable(i);
                _smShownF = _f.Checked;
                foreach (var l in _smUnitLbls) l.Text = _f.Checked ? "\u00B0F" : "\u00B0C";
                decimal kf = _f.Checked ? 1.8M : 1M;
                _smTarget[i].Minimum = TargetMinC * kf; _smTarget[i].Maximum = TargetMaxC * kf; _smCeil[i].Maximum = 40M * kf;
                _smTarget[i].Value = Clampd(SmDisp(_s.DewSmartTarget[i]), _smTarget[i].Minimum, _smTarget[i].Maximum);
                TargetWarn(i);
                _smRef[i].SelectedIndex = Math.Max(0, Math.Min(1, _s.DewSmartRef[i]));
                _smCeil[i].Value = Clampd(SmDisp(_s.DewSmartCeilAboveAmbC[i]), _smCeil[i].Minimum, _smCeil[i].Maximum);
                _smMax[i].Value = Math.Max(0, Math.Min(100, _s.DewSmartMaxPct[i]));
                _smAbs[i].Maximum = _f.Checked ? 176M : 80M; _smAbsUnit[i].Text = _f.Checked ? "\u00B0F" : "\u00B0C";
                _smAbs[i].Value = _s.DewSmartCeilAbsC[i] <= 0 ? 0 : Clampd(_f.Checked ? _s.DewSmartCeilAbsC[i] * 1.8 + 32 : _s.DewSmartCeilAbsC[i], 0M, _smAbs[i].Maximum);
            }
            for (int i = 0; i < 2; i++) { _pfActive[i] = _s.DewProfileActive[i] ?? ""; _pfLoad[i] = false; }
            ProfilesRefresh();
            RefreshSmart();
            LoadBench(_s); _bnAht.Checked = _s.BenchHumiditySensor; _bnLensS.Checked = _s.BenchLensSensor;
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
            string oldPort = _s.EffectivePort; bool oldDtr = _s.Dtr, oldRts = _s.Rts;
            _s.Port = _port.Text.Trim();
            _s.AutoSearch = _auto.Checked; _s.Trace = _trace.Checked; _s.LogCsv = _csv.Checked; _s.LogCsvSeconds = (int)_csvSec.Value; _s.ShowStatusWindow = _showWin.Checked; _s.DewRiskSound = _riskSound.Checked; if (DriverHost.Standalone) _s.AppHideOnClose = _hideClose.Checked; else _s.HideOnClose = _hideClose.Checked;
            _s.Fahrenheit = _f.Checked;
            _s.DewWarnMarginC = Math.Round(Math.Max(0.1, Math.Min(5.0, (double)_warn.Value / (_f.Checked ? 1.8 : 1.0))), 3);
            _s.DewSensorFallback = _fallback.Checked; _s.DewFallbackDelaySec = (int)_delay.Value;
            _s.DewFallbackPercent = _useFbPct.Checked ? (int)_fbPct.Value : -1;
            _s.RestoreOnReconnect = _restore.Checked;
            var oldEng = (int[])_s.DewAutoEngine.Clone();
            var hubOps = new List<Action>();   // hub commands wait for the hub to confirm (seconds): run them after the window has closed its work, never on the window thread
            for (int i = 0; i < 2; i++) _s.DewAutoEngine[i] = Math.Max(0, Math.Min(2, _smMode[i].SelectedIndex));   // what the AUTO badge means (before the heater loop below uses it)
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
                        int h = i + 1;
                        if (m == 0) hubOps.Add(() => DriverHost.Hub.EngageAuto(h));   // AUTO as chosen on the DewSmart tab
                        else hubOps.Add(() => { DriverHost.Hub.SetDewMode(h, DewMode.Manual); DriverHost.Hub.SetDewValue(h, pc); });
                    }
                    else _s.DewSmartMode[i] = m == 0 ? _s.DewAutoEngine[i] : 0;   // not connected: the choice applies when the hub next connects
                }
                catch { /* saved; applied when the hub next connects */ }
            }
            for (int i = 0; i < 2; i++)   // after the heater loop above: the DewSmart tab's choice wins
            {
                if (!_dewTouched[i] && _s.DewAutoEngine[i] != oldEng[i])   // the AUTO choice changed: apply it now if the heater is in AUTO
                {
                    int h = i + 1;
                    if (DriverHost.Hub.LinkUp) hubOps.Add(() => DriverHost.Hub.ApplyAutoEngine(h)); else if (_s.DewModes[i] == 0) _s.DewSmartMode[i] = _s.DewAutoEngine[i];
                }
                _s.DewSmartTarget[i] = Math.Round(SmC(_smTarget[i].Value), 2);
                _s.DewSmartRef[i] = Math.Max(0, _smRef[i].SelectedIndex);
                _s.DewSmartCeilAboveAmbC[i] = Math.Round(SmC(_smCeil[i].Value), 2);
                _s.DewSmartMaxPct[i] = (int)_smMax[i].Value;
                _s.DewSmartCeilAbsC[i] = _smAbs[i].Value <= 0 ? 0 : Math.Round(_f.Checked ? ((double)_smAbs[i].Value - 32) / 1.8 : (double)_smAbs[i].Value, 2);
                _s.DewProfileActive[i] = _pfActive[i];
                if (_pfActive[i].Length > 0) { var fp = _s.DewProfiles.Find(x => x.Name == _pfActive[i]); if (fp != null) fp.Frozen = _pfFreeze[i].Checked; }
            }
            for (int i = 0; i < 2; i++)   // a profile picked in this window: DewSmart starts from the power it had learned
                if (_pfLoad[i] && _pfActive[i].Length > 0)
                {
                    var pr = _s.DewProfiles.Find(x => x.Name == _pfActive[i]);
                    if (pr != null) { int h = i + 1; double bl = pr.Baseline; hubOps.Add(() => DriverHost.Hub.LoadDewBaseline(h, bl)); }
                    _pfLoad[i] = false;
                }
            CommitBench(false);
            foreach (var kv in _names)
            {
                var t = kv.Value.Text.Trim();
                if (t.Length == 0) _s.Names.Remove(kv.Key); else _s.Names[kv.Key] = t;
            }
            DriverHost.ApplySettings(oldPort, oldDtr, oldRts);
            if (hubOps.Count > 0)
                System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var op in hubOps)
                        try { op(); } catch (Exception ex) { try { DriverHost.Log.Warn("Settings: hub command failed (saved; applied when the hub next connects): " + ex.Message); } catch { } }
                });
        }
    }
}
