using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace GeminiHub.Core;

/// <summary>
/// TCP stand-in for the hub, speaking the protocol recovered from the stock driver. For tests and demos;
/// NOT a captured trace of real firmware.
/// </summary>
public sealed class SimulatedHub : IDisposable
{
    private readonly TcpListener _l;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<TcpClient> _clients = new();
    private readonly object _lock = new();
    private static readonly char[] FrameDelims = { 'D', 'U', 'A', 'T', 'M', 'B', 'C', 'S', 'H', 'V', 'P', 'D', 'U', 'A', 'T', 'M' };

    public int Port { get; }
    public string Url => $"tcp://127.0.0.1:{Port}";

    // --- hub state (public so tests can poke and assert) ---
    public bool[] Dc = { true, true, true, true, true };         // DC1..DC5
    public bool[] Usb = { true, true, true, true, true, true };  // A..F
    public int[] DewMode = { 0, 0 };
    public bool[] DewAutoOn = { true, true };
    public int[] DewManual = { 0, 0 };
    public bool Aht = true, Ds = true;
    public double AmbientC = 12.0, Humidity = 60.0, LensC = 11.0;
    public double Volts = 12.4, Amps = 2.1;

    // --- behaviour knobs ---
    public int PushIntervalMs = 1000;     // 0 = never push; only answer >G#
    public int DropNextCommands;          // ignore this many set commands (tests resend logic)
    public int Firmware = 308;          // version reported to >V#
    public volatile bool Silent;          // stop talking entirely (tests link timeout)
    public int BootMs;                    // ignore the first bytes for this long after connect
    public bool ResetOnConnect;           // emulate the Arduino-style reset a new serial open causes
    public List<string> Log { get; } = new();

    /// <summary>When set, the lens/dew-point values and the sensor-present flags come from here (the app's bench model),
    /// so the hub's own Auto mode reacts to the same simulated night the dashboard shows.</summary>
    public Func<(bool Aht, bool Ds, double LensC, double DewPointC)?>? SensorSource;

    /// <summary>Report the Auto controller's real output in the power fields (the app's simulated hub); tests keep the plain manual value.</summary>
    public bool ReportAutoOutput;

    /// <summary>Simulated seconds between the firmware's Auto evaluations.</summary>
    public const double AutoEvalSec = 30.0;
    /// <summary>Bench speed (simulated seconds per real second) so the 30 s evaluation runs on simulated time.</summary>
    public Func<double>? SpeedSource;
    private readonly double[] _autoPct = new double[2];
    private readonly long[] _autoLastMs = { long.MinValue, long.MinValue };

    /// <summary>The stock V309 Auto ladder: power by lens-minus-dew-point margin in degC.</summary>
    public static double V309Ladder(double marginC) =>
        marginC >= 3.0 ? 0 : marginC >= 2.0 ? 10 : marginC >= 1.5 ? 20 : marginC >= 1.0 ? 35 : marginC >= 0.5 ? 60 : marginC >= 0.0 ? 90 : 100;

    /// <summary>Heater power that is actually driven now (Auto: the stock V309 power ladder; Switch: full or off).</summary>
    public double HeaterPct(int h)
    {
        lock (_lock)
        {
            if (DewMode[h] == 1) return DewManual[h];
            if (DewMode[h] == 2) return DewManual[h] > 0 ? 100 : 0;
            var src = SensorSource?.Invoke();
            bool aht = src?.Aht ?? Aht, ds = src?.Ds ?? Ds;
            double lens = src?.LensC ?? LensC, dp = src?.DewPointC ?? DewPointC;
            if (!DewAutoOn[h]) { _autoPct[h] = 0; _autoLastMs[h] = long.MinValue; return 0; }
            // The real V309 firmware: no PID, a fixed power step chosen by the margin, re-evaluated every 30 s (simulated seconds, so
            // faster when the bench speed is raised), no power cap, and the last power is simply held while a sensor is missing.
            if (!aht || !ds) return _autoPct[h];
            double speed = Math.Max(1.0, SpeedSource?.Invoke() ?? 1.0);
            long now = NowMs();
            if (_autoLastMs[h] == long.MinValue || now - _autoLastMs[h] >= (long)(AutoEvalSec * 1000.0 / speed))
            {
                _autoLastMs[h] = now;
                _autoPct[h] = V309Ladder(lens - dp);
            }
            return _autoPct[h];
        }
    }

    private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    private static long NowMs() => Clock.ElapsedMilliseconds;
    private static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    private static double Clamp(double v, double lo, double hi) => v < lo ? lo : v > hi ? hi : v;

    private static SimulatedHub? _shared;
    private static readonly object SharedLock = new();

    /// <summary>The one simulated hub behind "Run Simulation": starts on first use and runs until the process ends.</summary>
    public static SimulatedHub Shared
    {
        get { lock (SharedLock) return _shared ??= new SimulatedHub { PushIntervalMs = 1000, ReportAutoOutput = true }; }
    }

    public SimulatedHub(int port = 0)
    {
        _l = new TcpListener(IPAddress.Loopback, port);
        _l.Start();
        Port = ((IPEndPoint)_l.LocalEndpoint).Port;
        Task.Run(AcceptLoop);
        Task.Run(PushLoop);
    }

    public double DewPointC =>
        Math.Round(DewPointOf(AmbientC, Humidity), 1);

    private static double DewPointOf(double t, double rh)
    {
        const double a = 17.62, b = 243.12;
        var g = Math.Log(Math.Max(rh, 0.1) / 100.0) + a * t / (b + t);
        return b * g / (a - g);
    }

    public void ResetState()
    {
        Dc = new[] { true, true, true, true, true }; Usb = new[] { true, true, true, true, true, true };
        DewMode = new[] { 0, 0 }; DewAutoOn = new[] { true, true }; DewManual = new[] { 0, 0 };
    }

    public void KillConnections()
    {
        lock (_lock) { foreach (var c in _clients) try { c.Close(); } catch { } _clients.Clear(); }
    }

    private async Task AcceptLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _l.AcceptTcpClientAsync(); } catch { return; }
            lock (_lock) { _clients.Add(c); if (ResetOnConnect) ResetState(); }
            _ = Task.Run(() => ClientLoop(c));
        }
    }

    private void ClientLoop(TcpClient c)
    {
        var s = c.GetStream();
        var buf = new byte[256];
        var sb = new StringBuilder();
        var bootEnd = NowMs() + BootMs;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                int n = s.Read(buf, 0, buf.Length);
                if (n == 0) break;
                if (NowMs() < bootEnd) continue;
                foreach (var ch in Encoding.ASCII.GetString(buf, 0, n))
                {
                    if (ch == '#') { Handle(sb.ToString().Trim(), s); sb.Clear(); }
                    else if (ch != '\n' && ch != '\r') sb.Append(ch);
                }
            }
        }
        catch { }
        finally { lock (_lock) _clients.Remove(c); try { c.Close(); } catch { } }
    }

    private void Handle(string cmd, NetworkStream s)
    {
        lock (_lock) Log.Add(cmd + "#");
        if (Silent || cmd.Length < 2 || cmd[0] != '>') return;
        switch (cmd[1])
        {
            case 'H': Write(s, "*HGeminiPowerBoxPlusAdv3#"); return;
            case 'V': Write(s, "*V" + Firmware + "#"); return;
            case 'G': Write(s, StatusFrame()); return;
        }
        if (DropNextCommands > 0) { DropNextCommands--; return; }
        lock (_lock)
        {
            if (!int.TryParse(cmd.Substring(2), out var v)) return;
            switch (cmd[1])
            {
                case 'O' or 'C':
                    bool on = cmd[1] == 'O';
                    if (v is >= 2 and <= 5) Dc[v - 1] = on;      // DC1 is hard-wired on
                    else if (v is >= 6 and <= 11) Usb[v - 6] = on;
                    break;
                case 'M': DewMode[v / 10 - 1] = v % 10; break;
                case 'X': DewManual[0] = Clamp(v, 0, 100); break;
                case 'Y': DewManual[1] = Clamp(v, 0, 100); break;
                case 'Z': DewAutoOn[v / 10 - 1] = v % 10 == 1; break;
            }
        }
    }

    // What the heater really delivers right now: in Auto that is the controller's output, otherwise the manual setting.
    private int Out(int h) => ReportAutoOutput && DewMode[h] == 0 ? (int)Math.Round(HeaterPct(h)) : DewManual[h];

    public string StatusFrame()
    {
        var ic = CultureInfo.InvariantCulture;
        string F(double d, string f = "F1") => d.ToString(f, ic);
        string[] tok;
        lock (_lock)
            tok = new[]
            {
                new string(Dc.Skip(1).Select(b => b ? '1' : '0').ToArray()),
                new string(Usb.Select(b => b ? '1' : '0').ToArray()),
                (SensorSource?.Invoke()?.Aht ?? Aht) ? "1" : "0", (SensorSource?.Invoke()?.Ds ?? Ds) ? "1" : "0",
                DewAutoOn[0] ? "1" : "0", DewMode[0].ToString(ic),
                DewAutoOn[1] ? "1" : "0", DewMode[1].ToString(ic),
                Out(0).ToString(ic), Out(1).ToString(ic),
                F(LensC), F(AmbientC), F(Humidity), F(DewPointC),
                F(Volts, "F2"), F(Amps, "F2"), F(Volts * Amps, "F1"),
            };
        var sb = new StringBuilder("*G");
        for (int i = 0; i < tok.Length; i++) { sb.Append(tok[i]); if (i < FrameDelims.Length) sb.Append(FrameDelims[i]); }
        sb.Append('#');
        return sb.ToString();
    }

    private void Write(NetworkStream s, string text)
    {
        if (Silent) return;
        var b = Encoding.ASCII.GetBytes(text);
        try { lock (s) s.Write(b, 0, b.Length); } catch { }
    }

    private async Task PushLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            await Task.Delay(PushIntervalMs > 0 ? PushIntervalMs : 250);
            if (PushIntervalMs <= 0 || Silent) continue;
            TcpClient[] cs; lock (_lock) cs = _clients.ToArray();
            foreach (var c in cs) try { Write(c.GetStream(), StatusFrame()); } catch { }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _l.Stop(); } catch { }
        KillConnections();
    }
}
