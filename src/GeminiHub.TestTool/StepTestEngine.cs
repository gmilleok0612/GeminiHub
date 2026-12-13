using System.Globalization;
using GeminiHub.Core;

namespace GeminiHub.TestTool;

public enum ActKind { EnterManual, SetPct, ReturnAuto }

public sealed class Act
{
    public ActKind Kind;
    public int Heater;
    public int Pct;
    public override string ToString() => Kind + (Kind == ActKind.SetPct ? " " + Pct : "") + " h" + Heater;
}

/// <summary>Parameters of one staircase test. Times are in minutes and may be fractional (short dry runs).</summary>
/// <summary>All temperatures inside the engine are degrees C; everything shown or written is Fahrenheit.</summary>
public static class TempFmt
{
    public static double ToF(double c) => c * 1.8 + 32;
    public static string F(double c) => ToF(c).ToString("0.0") + " F";
    public static string D(double dc) => (dc * 1.8).ToString("0.0#") + " F";
    public static string Ds(double dc) => (dc * 1.8).ToString("+0.00;-0.00") + " F";
}

public sealed class StepTestConfig
{
    public int Heater = 1;
    public int[] Steps = { 15, 30, 50 };
    public double BaselineMin = 10;          // heater at 0 % before the first step (unheated lens offset)
    public double MinHoldMin = 15, MaxHoldMin = 40;
    public double SettleWindowMin = 10, SettleDeltaC = 0.10;   // settled = lens moved less than this over the window
    public double MinCooldownMin = 5, MaxCooldownMin = 30, CooldownBandC = 0.5;
    public double CeilingAboveAmbientC = 15, CeilingAbsoluteC = 45;
    public double RiseLimitCPerMin = 3.0;
    public double MinMarginC = 2.0;          // abort when lens - dew point stays below this (any phase)
    public double MarginDebounceSec = 20;
    public int MaxPct = 60;
    public double StaleSec = 15;

    public string? Validate()
    {
        if (Heater < 1 || Heater > 2) return "Heater must be 1 or 2.";
        if (Steps == null || Steps.Length == 0) return "Enter at least one step percent.";
        foreach (var s in Steps) if (s < 1 || s > MaxPct) return $"Every step must be 1..{MaxPct} % (the maximum is a safety limit).";
        if (BaselineMin < 0 || MinHoldMin <= 0 || MaxHoldMin < MinHoldMin) return "Check the baseline / hold times (max hold must be at least the minimum).";
        if (SettleWindowMin <= 0 || SettleWindowMin > 18 || MaxCooldownMin < MinCooldownMin) return "Check the settle window (max 18 min) and cooldown times.";
        if (CeilingAboveAmbientC < 1 || CeilingAbsoluteC < 10) return "Lens ceiling values are too low.";
        if (MinMarginC < 0.5) return "Minimum dew margin must be at least 0.9 F.";
        return null;
    }

    public static bool TryParseSteps(string text, out int[] steps)
    {
        var list = new List<int>();
        foreach (var part in (text ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) { steps = Array.Empty<int>(); return false; }
            list.Add(v);
        }
        steps = list.ToArray();
        return steps.Length > 0;
    }

    public string Describe() =>
        $"Heater {Heater}; steps {string.Join(",", Steps)} %; baseline {BaselineMin} min; hold {MinHoldMin}-{MaxHoldMin} min; " +
        $"settled when lens moves < {TempFmt.D(SettleDeltaC)} over {SettleWindowMin} min; cooldown {MinCooldownMin}-{MaxCooldownMin} min (band {TempFmt.D(CooldownBandC)}); " +
        $"abort if lens > min(ambient + {TempFmt.D(CeilingAboveAmbientC)}, {TempFmt.F(CeilingAbsoluteC)}) or rises > {TempFmt.D(RiseLimitCPerMin)}/min or lens - dew point < {TempFmt.D(MinMarginC)} for {MarginDebounceSec} s; max {MaxPct} %; stale data {StaleSec} s";
}

/// <summary>
/// Pure state machine for a staircase heater test: baseline at 0 %, then for each step hold until the lens settles,
/// then cool down at 0 %. No I/O and no clock: the caller passes the time and the latest status to <see cref="Tick"/> and
/// carries out the returned actions. Safety checks run on every tick and abort the test (heater to 0 %, then hub Auto).
/// </summary>
public sealed class StepTestEngine
{
    private enum P { Idle, Baseline, Hold, Cooldown, Done, Aborted }

    private readonly StepTestConfig _c;
    private P _p = P.Idle;
    private int _step;                       // 1-based during Hold / Cooldown
    private double _phaseStart, _startLens, _baseRef = double.NaN;
    private readonly List<(double t, double lens, double rf)> _hist = new();
    private double _mismatchSince = double.NaN, _lastResend = -1e9, _coolOkSince = double.NaN, _lowMarginSince = double.NaN;

    public StepTestEngine(StepTestConfig c) { _c = c; }

    public int CmdPct { get; private set; }
    public string? AbortReason { get; private set; }
    public bool Running => _p == P.Baseline || _p == P.Hold || _p == P.Cooldown;
    public bool Finished => _p == P.Done || _p == P.Aborted;
    public bool Aborted => _p == P.Aborted;
    public int Step => _step;
    public int StepCount => _c.Steps.Length;
    public double BaselineRef => _baseRef;
    /// <summary>Human-readable events since the last drain (phase changes, results, warnings).</summary>
    public List<string> Events { get; } = new();

    public string Phase => _p switch
    {
        P.Idle => "Idle",
        P.Baseline => "Baseline (heater 0 %)",
        P.Hold => $"Step {_step}/{_c.Steps.Length}: holding {CmdPct} %",
        P.Cooldown => $"Cooling down after step {_step}/{_c.Steps.Length} (0 %)",
        P.Done => "Done",
        _ => "Aborted",
    };

    /// <summary>Single-token phase name for the text log.</summary>
    public string PhaseCode => _p switch { P.Idle => "Observe", P.Baseline => "Baseline", P.Hold => "Hold" + _step, P.Cooldown => "Cool" + _step, P.Done => "AfterTest", _ => "AfterAbort" };

    public double PhaseElapsedSec(double now) => Running ? now - _phaseStart : 0;

    private static bool Ok(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    private static double Rf(HubStatus s) => s.LensTempC - (Ok(s.AmbientTempC) ? s.AmbientTempC : 0);
    private double Ceiling(HubStatus s) =>
        Math.Min(_c.CeilingAbsoluteC, (Ok(s.AmbientTempC) ? s.AmbientTempC : _startLens) + _c.CeilingAboveAmbientC);

    private List<Act> Mk(params Act[] a) => new(a);
    private Act Manual() => new() { Kind = ActKind.EnterManual, Heater = _c.Heater };
    private Act Pct(int p) => new() { Kind = ActKind.SetPct, Heater = _c.Heater, Pct = p };
    private Act Auto() => new() { Kind = ActKind.ReturnAuto, Heater = _c.Heater };

    /// <summary>Begins the test. Returns the first actions, or null with <paramref name="error"/> set.</summary>
    public List<Act>? Start(double now, HubStatus? st, out string? error)
    {
        error = _c.Validate();
        if (error == null && _p != P.Idle && Finished == false) error = "A test is already running.";
        if (error == null && (st == null || !st.DsPresent || !Ok(st.LensTempC))) error = "No valid lens (DS18B20) reading from the hub.";
        if (error != null) return null;
        if (!Ok(st!.DewPointC)) { error = "No dew point reading (AHT20 missing), so the dew-margin guard cannot work."; return null; }
        double margin0 = st.LensTempC - st.DewPointC;
        if (margin0 < _c.MinMarginC + 1) { error = $"Lens is only {TempFmt.D(margin0)} above the dew point; wait for at least {TempFmt.D(_c.MinMarginC + 1)} (this test holds the heater at 0 % for a while)."; return null; }
        _startLens = st.LensTempC;
        if (_startLens >= Ceiling(st) - 2) { error = $"Lens is already {TempFmt.F(_startLens)}, too close to the ceiling ({TempFmt.F(Ceiling(st))})."; return null; }
        _hist.Clear(); _step = 0; CmdPct = 0; AbortReason = null; _baseRef = double.NaN;
        _mismatchSince = double.NaN; _lastResend = -1e9; _coolOkSince = double.NaN; _lowMarginSince = double.NaN;
        _p = P.Baseline; _phaseStart = now;
        Events.Add($"TEST START: {_c.Describe()}");
        return Mk(Manual(), Pct(0));
    }

    public List<Act> Abort(string reason)
    {
        if (!Running) return new List<Act>();
        _p = P.Aborted; AbortReason = reason; CmdPct = 0;
        Events.Add("ABORT: " + reason + " -> heater 0 % then hub Auto");
        return Mk(Pct(0), Auto());
    }

    /// <param name="ageSec">seconds since the last status frame arrived.</param>
    public List<Act> Tick(double now, HubStatus? st, double ageSec)
    {
        if (!Running) return new List<Act>();
        if (st == null || ageSec > _c.StaleSec) return Abort($"no fresh hub data for {ageSec:0} s");
        if (!st.DsPresent || !Ok(st.LensTempC)) return Abort("lens (DS18B20) reading lost");

        double lens = st.LensTempC;
        _hist.Add((now, lens, Rf(st)));
        while (_hist.Count > 0 && now - _hist[0].t > 20 * 60) _hist.RemoveAt(0);

        double ceil = Ceiling(st);
        if (lens >= ceil) return Abort($"lens {TempFmt.F(lens)} reached the ceiling {TempFmt.F(ceil)}");

        // dew guard: the lens must stay clear of the dew point in every phase
        if (Ok(st.DewPointC) && lens - st.DewPointC < _c.MinMarginC)
        {
            if (double.IsNaN(_lowMarginSince)) _lowMarginSince = now;
            if (now - _lowMarginSince >= _c.MarginDebounceSec)
                return Abort($"lens only {TempFmt.D(lens - st.DewPointC)} above the dew point (limit {TempFmt.D(_c.MinMarginC)})");
        }
        else _lowMarginSince = double.NaN;

        if (CmdPct > 0)
        {
            var old = At(now - 60);
            if (old.HasValue && now - old.Value.t >= 45)
            {
                double rate = (lens - old.Value.lens) / ((now - old.Value.t) / 60.0);
                if (rate > _c.RiseLimitCPerMin) return Abort($"lens rising {TempFmt.D(rate)}/min (limit {TempFmt.D(_c.RiseLimitCPerMin)}/min)");
            }
        }

        // the hub must actually follow the commanded percent; resend after 12 s, give up after 90 s
        double rep = st.DewOutputPct[_c.Heater - 1];
        if (!Ok(rep) || Math.Abs(rep - CmdPct) > 1.5)
        {
            if (double.IsNaN(_mismatchSince)) _mismatchSince = now;
            double dur = now - _mismatchSince;
            if (dur > 90) return Abort($"hub output {rep:0} % does not follow the command {CmdPct} %");
            if (dur > 12 && now - _lastResend > 12)
            {
                _lastResend = now;
                Events.Add($"hub reports {rep:0} %, commanded {CmdPct} %: resending");
                return Mk(Manual(), Pct(CmdPct));
            }
        }
        else _mismatchSince = double.NaN;

        double el = now - _phaseStart;
        switch (_p)
        {
            case P.Baseline:
                if (el >= _c.BaselineMin * 60)
                {
                    _baseRef = MeanRef(now - 120);
                    Events.Add($"baseline lens-minus-ambient = {TempFmt.D(_baseRef)}");
                    return BeginHold(1, now);
                }
                break;

            case P.Hold:
                if (el >= _c.MinHoldMin * 60)
                {
                    bool settled = Settled(now, lens, out double moved);
                    if (settled || el >= _c.MaxHoldMin * 60)
                    {
                        Events.Add(settled
                            ? $"step {_step} ({CmdPct} %) settled after {el / 60:0.0} min, lens {TempFmt.Ds(Rf(st) - _baseRef)} vs baseline"
                            : $"step {_step} ({CmdPct} %) max hold reached ({el / 60:0.0} min), NOT settled (moved {TempFmt.D(moved)}), lens {TempFmt.Ds(Rf(st) - _baseRef)} vs baseline");
                        return BeginCooldown(now);
                    }
                }
                break;

            case P.Cooldown:
                bool near = Ok(_baseRef) && Math.Abs(Rf(st) - _baseRef) < _c.CooldownBandC;
                if (near) { if (double.IsNaN(_coolOkSince)) _coolOkSince = now; } else _coolOkSince = double.NaN;
                bool cooled = el >= _c.MinCooldownMin * 60 && !double.IsNaN(_coolOkSince) && now - _coolOkSince >= 60;
                if (cooled || el >= _c.MaxCooldownMin * 60)
                {
                    Events.Add(cooled ? $"cooldown {_step} complete ({el / 60:0.0} min)" : $"cooldown {_step} max time reached, lens still {TempFmt.Ds(Rf(st) - _baseRef)} from baseline");
                    if (_step >= _c.Steps.Length)
                    {
                        _p = P.Done; CmdPct = 0;
                        Events.Add("TEST COMPLETE -> heater back to hub Auto");
                        return Mk(Auto());
                    }
                    return BeginHold(_step + 1, now);
                }
                break;
        }
        return new List<Act>();
    }

    private List<Act> BeginHold(int k, double now)
    {
        _p = P.Hold; _step = k; CmdPct = _c.Steps[k - 1]; _phaseStart = now; _mismatchSince = double.NaN;
        Events.Add($"step {k}/{_c.Steps.Length}: heater {CmdPct} %");
        return Mk(Pct(CmdPct));
    }

    private List<Act> BeginCooldown(double now)
    {
        _p = P.Cooldown; CmdPct = 0; _phaseStart = now; _coolOkSince = double.NaN; _mismatchSince = double.NaN;
        Events.Add($"cooldown after step {_step}: heater 0 %");
        return Mk(Pct(0));
    }

    private (double t, double lens, double rf)? At(double t)
    {
        (double t, double lens, double rf)? best = null;
        foreach (var h in _hist) { if (h.t <= t) best = h; else break; }
        return best;
    }

    private double MeanRef(double since)
    {
        double sum = 0; int n = 0;
        foreach (var h in _hist) if (h.t >= since) { sum += h.rf; n++; }
        return n > 0 ? sum / n : _hist.Count > 0 ? _hist[_hist.Count - 1].rf : double.NaN;
    }

    private bool Settled(double now, double lens, out double moved)
    {
        moved = double.NaN;
        var old = At(now - _c.SettleWindowMin * 60);
        if (!old.HasValue) return false;
        moved = Math.Abs(lens - old.Value.lens);
        return moved < _c.SettleDeltaC;
    }
}
