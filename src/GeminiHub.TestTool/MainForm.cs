using System.Drawing;
using System.IO.Ports;
using System.Windows.Forms;
using GeminiHub.Core;

namespace GeminiHub.TestTool;

public sealed class MainForm : Form
{
    private readonly string _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GeminiHubTest");
    private readonly TestSession _s;
    private readonly ComboBox _port = new() { Width = 150 };
    private readonly Button _connect = new() { Text = "Connect", Width = 90 };
    private readonly Button _find = new() { Text = "Find hub", Width = 80 };
    private readonly NumericUpDown _poll = new() { Minimum = 0, Maximum = 10, Value = 0, Width = 45 };
    private readonly Label _link = new() { AutoSize = true, Text = "Not connected" };
    private readonly Label _lens = Big(), _amb = Big(), _hum = Big(), _dew = Big(), _margin = Big();
    private readonly Label _h1 = Mid(), _h2 = Mid(), _pwr = Mid(), _sens = Mid();
    private readonly Button _auto1 = new() { Text = "Set DEW6 to Auto", Width = 120 }, _auto2 = new() { Text = "Set DEW7 to Auto", Width = 120 };
    private readonly TrendPanel _trend = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _heater = new() { Width = 70, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _steps = new() { Text = "15,30,50", Width = 90 };
    private readonly NumericUpDown _base = Num(10), _minHold = Num(15), _maxHold = Num(40), _window = Num(10), _delta = Num(0.2m, 2),
        _maxCool = Num(30), _above = Num(27), _abs = Num(113), _maxPct = Num(60, 0), _minMargin = Num(3.6m);
    private readonly Button _start = new() { Text = "Start step test", Width = 120, Height = 30 };
    private readonly Button _abort = new() { Text = "ABORT (heater to 0 %, hub Auto)", Width = 220, Height = 30, BackColor = Color.FromArgb(255, 200, 200), Enabled = false };
    private readonly Label _phase = new() { AutoSize = true, Font = new Font("Segoe UI", 10f, FontStyle.Bold), Text = "No test running (observe-only logging)" };
    private readonly TextBox _note = new() { Width = 360 };
    private readonly Button _mark = new() { Text = "Add marker", Width = 90 };
    private readonly LinkLabel _file = new() { AutoSize = true, Text = "" };
    private readonly System.Windows.Forms.Timer _ui = new() { Interval = 500 };

    private static Label Big() => new() { AutoSize = true, Font = new Font("Segoe UI", 15f, FontStyle.Bold), Text = "--", MinimumSize = new Size(110, 0) };
    private static Label Mid() => new() { AutoSize = true, Font = new Font("Segoe UI", 10f), Text = "--" };
    private static NumericUpDown Num(decimal v, int dp = 1) => new() { DecimalPlaces = dp, Minimum = 0, Maximum = 1000, Increment = dp == 0 ? 1 : 0.5m, Value = v, Width = 60 };

    public MainForm()
    {
        Text = "Gemini Hub Test Logger  (testing tool, not for routine use)";
        Font = new Font("Segoe UI", 9f);
        ClientSize = new Size(880, 790);
        MinimumSize = new Size(780, 720);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        _s = new TestSession(_dir, new FileHubLog(_dir, "testlogger"));
        _s.Status += st => BeginInvoke((Action)(() => OnStatus(st)));
        _heater.Items.AddRange(new object[] { "1 (DEW6)", "2 (DEW7)" }); _heater.SelectedIndex = 0;

        // plain docked panels (no TableLayoutPanel): the plot fills whatever is left
        var pad = new Padding(10, 4, 10, 4);

        var r1 = Flow(); r1.Padding = pad;
        r1.Controls.AddRange(new Control[] { Lbl("Port"), _port, _find, _connect, Lbl("  poll every"), _poll, Lbl("s (0 = hub's own 3 s broadcast)"), _link });

        var live = new GroupBox { Text = "Live", Dock = DockStyle.Top, Height = 190, Padding = new Padding(8, 4, 8, 4) };
        var lv = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, FlowDirection = FlowDirection.TopDown };
        var heads = Flow(); var vals = Flow();
        string[] hn = { "Lens", "Ambient", "Humidity", "Dew point", "Lens - dew" };
        Label[] bigs = { _lens, _amb, _hum, _dew, _margin };
        for (int i = 0; i < 5; i++)
        {
            var col = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 18, 0) };
            col.Controls.Add(Lbl(hn[i])); col.Controls.Add(bigs[i]); vals.Controls.Add(col);
        }
        var hrow = Flow(); hrow.Controls.AddRange(new Control[] { _h1, _auto1 });
        var h2row = Flow(); h2row.Controls.AddRange(new Control[] { _h2, _auto2 });
        var prow = Flow(); prow.Controls.AddRange(new Control[] { _pwr, _sens });
        lv.Controls.AddRange(new Control[] { vals, hrow, h2row, prow });
        live.Controls.Add(lv);

        var test = new GroupBox { Text = "Staircase heater test (heater goes to Manual; steps up, holds until the lens settles, cools down)", Dock = DockStyle.Top, Height = 240, Padding = new Padding(8, 4, 8, 4) };
        var tf = Flow(); tf.Dock = DockStyle.None; tf.Width = 840;
        tf.Controls.AddRange(new Control[]
        {
            Lbl("Heater"), _heater, Lbl("  Steps %"), _steps, Lbl("  Baseline min"), _base, Lbl("  Hold min / max"), _minHold, _maxHold,
            Lbl("  Settled: lens moves <"), _delta, Lbl("F over"), _window, Lbl("min"),
            Lbl("  Cooldown max min"), _maxCool, Lbl("  Abort if lens > ambient +"), _above, Lbl("F or >"), _abs, Lbl("F   Max step %"), _maxPct, Lbl("  Abort if lens within"), _minMargin, Lbl("F of dew point"),
        });
        var btns = Flow(); btns.Dock = DockStyle.None; btns.Width = 840; btns.Controls.AddRange(new Control[] { _start, _abort });
        var warn = new Label
        {
            AutoSize = false, Width = 840, Height = 48, ForeColor = Color.Firebrick,
            Text = "The hub firmware has NO over-temperature protection. Also keep checking the lens with your IR thermometer. These limits only work while this program and the PC keep running; if the PC hangs, the " +
                   "heater stays at the last step. Stay with the equipment while a step test runs.",
        };
        var inner = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, WrapContents = false };
        inner.Controls.AddRange(new Control[] { tf, btns, _phase, warn });
        test.Controls.Add(inner);

        var mrow = Flow(); mrow.Dock = DockStyle.Bottom; mrow.Padding = pad;
        mrow.Controls.AddRange(new Control[] { Lbl("Note"), _note, _mark, Lbl("(optional: written into the log with the time)") });
        var frow = Flow(); frow.Dock = DockStyle.Bottom; frow.Padding = pad;
        frow.Controls.AddRange(new Control[] { Lbl("Log file:"), _file });

        _trend.Dock = DockStyle.Fill;
        // dock order: the fill control is added first, later-added Top/Bottom controls dock before it
        Controls.Add(_trend);
        Controls.Add(frow);
        Controls.Add(mrow);
        Controls.Add(test);
        Controls.Add(live);
        Controls.Add(r1);

        _find.Click += (s, e) => FindHub();
        _connect.Click += (s, e) => ToggleConnect();
        _start.Click += (s, e) => StartTest();
        _abort.Click += (s, e) => _s.AbortTest("user abort");
        _auto1.Click += (s, e) => SetAuto(1);
        _auto2.Click += (s, e) => SetAuto(2);
        _mark.Click += (s, e) => { _s.AddMarker(_note.Text); _note.Clear(); };
        _note.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; _mark.PerformClick(); } };
        _poll.ValueChanged += (s, e) => _s.PollSec = (int)_poll.Value;
        _file.LinkClicked += (s, e) => { try { System.Diagnostics.Process.Start("explorer.exe", _dir); } catch { } };
        _ui.Tick += (s, e) => RefreshUi();
        _ui.Start();
        FormClosing += OnClosing;
        LoadPorts();
    }

    private static FlowLayoutPanel Flow() => new() { AutoSize = true, Dock = DockStyle.Top, WrapContents = true };
    private static Label Lbl(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 0) };

    private string PortFile => Path.Combine(_dir, "lastport.txt");

    private void LoadPorts()
    {
        _port.Items.Clear();
        try { foreach (var p in SerialPort.GetPortNames().OrderBy(x => x)) _port.Items.Add(p); } catch { }
        string last = "";
        try { if (File.Exists(PortFile)) last = File.ReadAllText(PortFile).Trim(); } catch { }
        _port.Text = last.Length > 0 ? last : (_port.Items.Count > 0 ? _port.Items[0]!.ToString()! : "COM3");
    }

    private void FindHub()
    {
        _find.Enabled = false; _link.Text = "Searching for the hub...";
        var ports = _port.Items.Cast<object>().Select(o => o.ToString()!).ToList();
        Task.Run(() => PortFinder.Find(ports, true, true)).ContinueWith(t => BeginInvoke((Action)(() =>
        {
            _find.Enabled = true;
            var p = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
            if (p != null) { _port.Text = p; _link.Text = "Found hub on " + p; } else _link.Text = "No hub found (is another program using the port?)";
        })));
    }

    private void ToggleConnect()
    {
        if (_s.Connected)
        {
            if (_s.Engine?.Running == true && MessageBox.Show("A test is running. Abort it and disconnect?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            _s.Disconnect(); _connect.Text = "Connect"; _link.Text = "Disconnected"; _port.Enabled = true; return;
        }
        var port = _port.Text.Trim();
        if (port.Length == 0) return;
        try { Directory.CreateDirectory(_dir); File.WriteAllText(PortFile, port); } catch { }
        _s.PollSec = (int)_poll.Value;
        _s.Connect(port);
        _connect.Text = "Disconnect"; _port.Enabled = false; _link.Text = "Connecting...";
        _file.Text = _s.CsvPath ?? "";
    }

    private void SetAuto(int heater)
    {
        _auto1.Enabled = _auto2.Enabled = false;
        Task.Run(() => _s.SetAuto(heater)).ContinueWith(t => BeginInvoke((Action)(() =>
        {
            var err = t.Status == TaskStatus.RanToCompletion ? t.Result : (t.Exception?.GetBaseException().Message ?? "failed");
            if (err != null) MessageBox.Show(err, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        })));
    }

    private void StartTest()
    {
        if (!StepTestConfig.TryParseSteps(_steps.Text, out var steps)) { MessageBox.Show("Steps must be whole numbers separated by commas, for example 15,30,50.", Text); return; }
        var cfg = new StepTestConfig
        {
            Heater = _heater.SelectedIndex + 1, Steps = steps, BaselineMin = (double)_base.Value, MinHoldMin = (double)_minHold.Value,
            MaxHoldMin = (double)_maxHold.Value, SettleWindowMin = (double)_window.Value, SettleDeltaC = (double)_delta.Value / 1.8,
            MaxCooldownMin = (double)_maxCool.Value, CeilingAboveAmbientC = (double)_above.Value / 1.8, CeilingAbsoluteC = ((double)_abs.Value - 32) / 1.8,
            MaxPct = (int)_maxPct.Value, MinMarginC = (double)_minMargin.Value / 1.8,
        };
        var err = cfg.Validate();
        if (err == null)
        {
            double total = cfg.BaselineMin + cfg.Steps.Length * (cfg.MaxHoldMin + cfg.MaxCooldownMin);
            if (MessageBox.Show(
                    $"Heater {cfg.Heater} will be set to Manual and driven through {string.Join(", ", cfg.Steps)} %.\n\n" +
                    $"Longest possible run: about {total / 60:0.0} hours.\n" +
                    "The hub has no over-temperature protection of its own. Stay with the equipment.\n\nStart?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            err = _s.StartTest(cfg);
        }
        if (err != null) MessageBox.Show(err, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void OnStatus(HubStatus st)
    {
        double pct = Math.Max(0, Math.Max(double.IsNaN(st.DewOutputPct[0]) ? 0 : st.DewOutputPct[0], double.IsNaN(st.DewOutputPct[1]) ? 0 : st.DewOutputPct[1]));
        double ToF(double c) => c * 1.8 + 32;
        _trend.Add(ToF(st.LensTempC), ToF(st.AmbientTempC), ToF(st.DewPointC), pct);
        string F(double v, string f = "0.0") => double.IsNaN(v) ? "--" : v.ToString(f);
        _lens.Text = F(ToF(st.LensTempC)) + " F"; _amb.Text = F(ToF(st.AmbientTempC)) + " F"; _hum.Text = F(st.HumidityPct) + " %";
        _dew.Text = F(ToF(st.DewPointC)) + " F";
        _margin.Text = double.IsNaN(st.LensTempC) || double.IsNaN(st.DewPointC) ? "--" : ((st.LensTempC - st.DewPointC) * 1.8).ToString("0.0") + " F";
        string[] modes = { "Auto", "Manual", "ON/OFF" };
        string Mode(int m) => m >= 0 && m < 3 ? modes[m] : "?";
        string En(double v) => v > 0 ? "enabled" : "DISABLED";
        _h1.Text = $"DEW6: {Mode(st.DewModeFlag[0])}, {En(st.DewEnabled[0])}, output {F(st.DewOutputPct[0], "0")} %";
        _h2.Text = $"DEW7: {Mode(st.DewModeFlag[1])}, {En(st.DewEnabled[1])}, output {F(st.DewOutputPct[1], "0")} %";
        _sens.Text = $"   Sensors: air {(st.AhtPresent ? "ok" : "MISSING")}, lens probe {(st.DsPresent ? "ok" : "MISSING")}";
        _pwr.Text = $"Input {st.Volts:0.0} V   {st.Amps:0.00} A   {st.Watts:0.0} W   (whole hub, all ports)";
    }

    private void RefreshUi()
    {
        bool conn = _s.Connected, run = _s.Engine?.Running == true;
        if (conn)
        {
            _link.Text = _s.LinkUp ? $"Connected, firmware {_s.Firmware}, last data {_s.StatusAgeSec:0.0} s ago" : "Link down, reconnecting..." + (_s.LastError != null ? " (" + _s.LastError + ")" : "");
            _file.Text = _s.CsvPath ?? "";
        }
        _start.Enabled = conn && _s.LinkUp && !run;
        _abort.Enabled = run;
        _mark.Enabled = conn;
        _auto1.Enabled = _auto2.Enabled = conn && _s.LinkUp && !run;
        var e = _s.Engine;
        if (e == null) _phase.Text = conn ? "No test running (observe-only logging)" : "Not connected";
        else if (run) _phase.Text = $"{e.Phase}   [{e.PhaseElapsedSec(_s.NowSec) / 60:0.0} min in this phase]";
        else _phase.Text = e.Aborted ? "ABORTED: " + e.AbortReason : e.Phase;
        _phase.ForeColor = e != null && e.Aborted ? Color.Firebrick : Color.Black;
    }

    private void OnClosing(object? s, FormClosingEventArgs e)
    {
        if (_s.Engine?.Running == true)
        {
            if (MessageBox.Show("A test is running. Abort it (heater to 0 %, then hub Auto) and exit?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) { e.Cancel = true; return; }
        }
        _ui.Stop();
        try { _s.Dispose(); } catch { }
    }
}
