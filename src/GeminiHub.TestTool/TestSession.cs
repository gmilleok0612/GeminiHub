using System.Diagnostics;
using GeminiHub.Core;

namespace GeminiHub.TestTool;

/// <summary>
/// Hub link + CSV log + optional staircase test. A 1 s supervisor thread polls the hub for a fresh status frame, runs the
/// test engine, and carries out its actions. If a safe-state command cannot be sent (link down) it keeps retrying until
/// it gets through.
/// </summary>
public sealed class TestSession : IDisposable
{
    private readonly string _dir;
    private readonly IHubLog _log;
    private readonly object _lk = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private HubConnection? _conn;
    private TestLog? _csv;
    private StepTestEngine? _engine;
    private Timer? _timer;
    private int _busy, _tick;
    private readonly Queue<Act> _pending = new();
    private DateTime _t0 = DateTime.Now;

    public TestSession(string dir, IHubLog? log = null) { _dir = dir; _log = log ?? NullHubLog.Instance; }

    /// <summary>Seconds between >G# polls (0 = rely on the hub's own 3 s broadcast).</summary>
    public int PollSec { get; set; } = 0;
    public HubStatus? Latest => _conn?.Latest;
    public bool LinkUp => _conn?.LinkUp ?? false;
    public bool Connected => _conn != null;
    public int Firmware => _conn?.Firmware ?? 0;
    public double StatusAgeSec => _conn == null ? double.NaN : _conn.StatusAgeMs / 1000.0;
    public string? CsvPath => _csv?.Path;
    public StepTestEngine? Engine => _engine;
    public double NowSec => _clock.Elapsed.TotalSeconds;
    public string? LastError => _conn?.LastError;

    public event Action<HubStatus>? Status;
    public event Action<string>? Message;

    public void Connect(string port)
    {
        if (_conn != null) return;
        var c = new HubConnection(new HubOptions { Port = port }, _log);
        c.StatusReceived += OnStatus;
        c.LinkChanged += up => Say(up ? $"Hub link up, firmware {c.Firmware}" : "Hub link down");
        _t0 = DateTime.Now;
        _csv = new TestLog(Path.Combine(_dir, $"hub-test-{_t0:yyyyMMdd-HHmmss}.txt"), "Gemini Hub Test Logger 0.3.1");
        _conn = c;
        c.Start();
        _timer = new Timer(_ => Supervise(), null, 1000, 1000);
        Say("Logging to " + _csv.Path, false);
    }

    public void Disconnect()
    {
        if (_conn == null) return;
        if (_engine?.Running == true) AbortTest("disconnecting");
        FlushPending(1500);
        _timer?.Dispose(); _timer = null;
        var c = _conn; _conn = null;
        c.Stop();
        _csv?.Dispose(); _csv = null;
        _engine = null;
    }

    public void Dispose() => Disconnect();

    private void Say(string m, bool toLog = true) { _log.Info(m); if (toLog) _csv?.Note(m); try { Message?.Invoke(m); } catch { } }

    public string? StartTest(StepTestConfig cfg)
    {
        lock (_lk)
        {
            if (_conn == null || !_conn.LinkUp) return "Connect to the hub first.";
            if (_engine?.Running == true) return "A test is already running.";
            var eng = new StepTestEngine(cfg);
            var acts = eng.Start(NowSec, _conn.Latest, out var err);
            if (acts == null) return err;
            _engine = eng;
            try
            {
                File.WriteAllText(Path.ChangeExtension(_csv!.Path, null) + "-config.txt",
                    $"Started {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}Firmware {_conn.Firmware}{Environment.NewLine}{cfg.Describe()}{Environment.NewLine}");
            }
            catch { }
            Drain(eng);
            Enqueue(acts);
        }
        FlushPending(0);
        return null;
    }

    /// <summary>
    /// Puts a heater into the hub's own Auto mode and makes sure it is enabled (Auto does nothing on a disabled port).
    /// Blocks for a few seconds: call it from a worker thread. Returns null on success, else a message.
    /// </summary>
    public string? SetAuto(int heater)
    {
        if (heater < 1 || heater > 2) return "Heater must be 1 or 2.";
        var c = _conn;
        if (c == null || !c.LinkUp) return "Connect to the hub first.";
        if (_engine?.Running == true) return "A test is running. Press ABORT first.";
        var st = c.SendConfirmedAsync(HubProtocol.SetDewMode(heater, DewMode.Auto), s => s.DewModeFlag[heater - 1] == 0).GetAwaiter().GetResult();
        if (st == null) { Say($"DEW{heater + 5}: hub did not confirm Auto"); return $"The hub did not confirm Auto for DEW{heater + 5}. Try again."; }
        if (st.DewEnabled[heater - 1] <= 0)
        {
            c.Send(HubProtocol.SetDewEnable(heater, true));
            Say($"DEW{heater + 5} was disabled: enabled it");
        }
        Say($"DEW{heater + 5} set to Auto");
        return null;
    }

    public void AbortTest(string reason = "user abort")
    {
        List<Act> acts;
        lock (_lk)
        {
            if (_engine == null) return;
            acts = _engine.Abort(reason);
            Drain(_engine);
            Enqueue(acts);
        }
        FlushPending(0);
    }

    public void AddMarker(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        Say("NOTE: " + text.Trim());
    }

    private void Enqueue(List<Act> acts) { foreach (var a in acts) _pending.Enqueue(a); }

    private void Drain(StepTestEngine eng)
    {
        foreach (var e in eng.Events) Say(e);
        eng.Events.Clear();
    }

    private void OnStatus(HubStatus st)
    {
        string phase; int step, cmd;
        lock (_lk)
        {
            var e = _engine;
            phase = e == null ? "Observe" : e.PhaseCode;
            step = e?.Step ?? 0; cmd = e?.CmdPct ?? 0;
        }
        var now = DateTime.Now;
        _csv?.Write(TestLog.Row(st, now, (now - _t0).TotalSeconds, phase, step, cmd));
        try { Status?.Invoke(st); } catch { }
    }

    private void Supervise()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        try
        {
            var c = _conn; if (c == null) return;
            if (PollSec > 0 && c.LinkUp && (++_tick % PollSec) == 0) { try { c.Send(HubProtocol.CmdStatus); } catch { } }
            lock (_lk)
            {
                var e = _engine;
                if (e != null && e.Running)
                {
                    var acts = e.Tick(NowSec, c.Latest, c.StatusAgeMs / 1000.0);
                    Drain(e);
                    Enqueue(acts);
                }
            }
            FlushPending(0);
        }
        catch (Exception ex) { _log.Warn("supervisor: " + ex.Message); }
        finally { Volatile.Write(ref _busy, 0); }
    }

    /// <summary>Sends queued actions in order. A failed send leaves the rest queued for the next second.</summary>
    private void FlushPending(int waitMs)
    {
        var end = _clock.ElapsedMilliseconds + waitMs;
        do
        {
            while (true)
            {
                Act a;
                lock (_lk) { if (_pending.Count == 0) return; a = _pending.Peek(); }
                var c = _conn;
                if (c == null || !c.LinkUp) { if (waitMs <= 0) return; break; }
                try { Apply(c, a); lock (_lk) { if (_pending.Count > 0) _pending.Dequeue(); } }
                catch (Exception ex) { _log.Warn($"could not send {a}: {ex.Message}"); if (waitMs <= 0) return; break; }
            }
            if (waitMs > 0) Thread.Sleep(100);
        } while (_clock.ElapsedMilliseconds < end);
    }

    private void Apply(HubConnection c, Act a)
    {
        switch (a.Kind)
        {
            case ActKind.EnterManual:
                c.Send(HubProtocol.SetDewMode(a.Heater, DewMode.Manual));
                Thread.Sleep(250);
                var s = c.Latest;
                if (s != null && s.DewEnabled[a.Heater - 1] <= 0) { c.Send(HubProtocol.SetDewEnable(a.Heater, true)); Thread.Sleep(250); }
                break;
            case ActKind.SetPct:
                c.Send(HubProtocol.SetDewManual(a.Heater, a.Pct));
                break;
            case ActKind.ReturnAuto:
                Thread.Sleep(250);
                c.Send(HubProtocol.SetDewMode(a.Heater, DewMode.Auto));
                break;
        }
    }
}
