namespace GeminiHub.Core;

/// <summary>What DewSmart does for one heater.</summary>
public enum DewSmartMode { Off = 0, Monitor = 1, Active = 2 }

/// <summary>
/// Dew-margin controller for one heater. Pure logic (no I/O, no clock): HubService calls <see cref="Update"/> once per
/// sample interval with the current margin (lens temperature minus dew point) and sends the result to the hub.
///
/// Output (percent) = learned baseline + P + I + D, clamped to 0..cap.
///  - Error e = target margin - actual margin (positive when the lens is too close to the dew point).
///  - P = Kp * e (percent per degree C).  I = integral of e with conditional anti-windup.
///  - D acts on the measured margin (not the error) and is low-pass filtered, so a changed target never kicks the output.
///  - Baseline is "the power that usually holds the target". It is learned slowly: while the loop is settled, a part of
///    the integral is moved into the baseline each sample (bumpless), so the integral stays small and the baseline follows
///    the real heater/scope/weather. The caller persists Baseline between sessions.
///  - After a start or reset the controller is "cautious" for StartupMinutes: larger margin target (+CautiousExtraC) and a
///    lower power cap, because the persisted baseline may belong to a different scope or probe position.
///  - Mismatch: |I| stays large for a long time, meaning the baseline no longer fits (setup changed, loose strap, probe moved).
/// In Monitor (open loop) the integral and learning are frozen at zero: the result is only P + D + baseline, shown for
/// comparison with what the hub's own Auto mode does.
/// </summary>
public sealed class DewPid
{
    // ---- tuning (shared defaults; tuned from the 2026-11-19 staircase log (strap response ~0.03-0.05 C per %, lag ~5-10 min); simulated stable for 0.7x-2x strap gain and 5-15 min lag)
    public double Kp { get; set; } = 30.0;          // percent per degC of margin error
    public double TiSec { get; set; } = 300.0;      // integral time
    public double TdSec { get; set; } = 0.0;        // derivative time (on measurement)
    public double TargetC { get; set; } = 2.5;      // wanted margin above the dew point
    /// <summary>Also keep the lens at least this many degC above the AIR temperature (0 = off). The target margin is the higher of this and TargetC.</summary>
    public double AmbFloorC { get; set; } = 0.0;
    public double MaxPct { get; set; } = 80.0;      // hard output cap
    public double StartupMinutes { get; set; } = 20.0;
    public double CautiousExtraC { get; set; } = 0.5;
    public double CautiousCapFactor { get; set; } = 0.75;
    public double LearnRate { get; set; } = 0.10;   // share of the integral moved into the baseline per settled sample
    public double SettleBandC { get; set; } = 0.4;  // |error| below this counts as settled
    public double SettleDriftCPerHour { get; set; } = 0.6;
    public int SettleSamples { get; set; } = 6;
    public double MismatchI { get; set; } = 20.0;   // |I| in percent points
    public double MismatchClearI { get; set; } = 10.0;
    public double MismatchMinutes { get; set; } = 15.0;
    /// <summary>On a mismatch, forget the learned baseline once and start cautious again (no user action needed).</summary>
    public bool AutoReset { get; set; } = true;
    /// <summary>Output pinned at the cap with the margin still short of target for this long means the heater cannot hold it.</summary>
    public double CannotHoldMinutes { get; set; } = 10.0;
    /// <summary>Settled this long after an automatic reset = the new setup is fine; a later change may be auto-reset again.</summary>
    public double ResetForgiveMinutes { get; set; } = 15.0;
    /// <summary>Dew-risk boost: margin below this (the warning margin setting, degC) = full power (MaxPct, the cautious-start cap does not apply). Never above target - 0.1.</summary>
    public double BoostBelowC { get; set; } = 1.0;
    /// <summary>The boost ends when the margin is back at the warning margin (plus this small hysteresis, degC); the normal controller then takes over.</summary>
    public double BoostHysteresisC { get; set; } = 0.05;
    public bool BoostEnabled { get; set; } = true;

    // ---- state
    public double Baseline { get; set; }
    public double Integral { get; private set; }
    public double Output { get; private set; }
    public double Margin { get; private set; } = double.NaN;
    public double EffectiveTarget { get; private set; }
    /// <summary>True while the ambient floor, not the dew-point target, sets the margin being held.</summary>
    public bool FloorActive { get; private set; }
    public bool Cautious => _elapsedSec < StartupMinutes * 60.0;
    public bool Mismatch { get; private set; }
    /// <summary>Number of automatic resets done since the last stable period (see ResetForgiveMinutes).</summary>
    public int AutoResets { get; private set; }
    /// <summary>True when an automatic reset happened on the last Update (the caller logs it and saves the baseline).</summary>
    public bool JustAutoReset { get; private set; }
    /// <summary>The heater is at its power cap and still cannot reach the target margin (strap too weak for the conditions).</summary>
    public bool CannotHold { get; private set; }
    public bool Settled { get; private set; }
    /// <summary>The dew-risk boost is on: the heater is at full power because the lens is close to the dew point.</summary>
    public bool Boosting { get; private set; }
    public double Pterm { get; private set; }
    public double Dterm { get; private set; }

    private double _elapsedSec;
    private double _prevMargin = double.NaN;
    private double _dFilt;
    private int _settledCount;
    private double _mismatchSec, _satSec, _stableSec;

    public DewPid(double baseline = 0) { Baseline = baseline; EffectiveTarget = TargetC; }

    /// <summary>Forget the integral/filters and start cautious again. Baseline: keep (hint) or pass a value to replace it.</summary>
    public void Reset(double? baseline = null)
    {
        if (baseline.HasValue) Baseline = Num.Clamp(baseline.Value, 0, 100);
        Integral = 0; Output = 0; _elapsedSec = 0; _prevMargin = double.NaN; _dFilt = 0; _settledCount = 0;
        _mismatchSec = 0; Mismatch = false; Settled = false; _satSec = 0; _stableSec = 0; CannotHold = false; JustAutoReset = false; Boosting = false;
    }

    /// <summary>Stop integrating/learning for now (sensor loss, stale data) but keep the learned baseline.</summary>
    public void Hold() { _prevMargin = double.NaN; _dFilt = 0; _settledCount = 0; Settled = false; }

    /// <param name="margin">lens - dew point, degC.</param>
    /// <param name="ambMinusDewC">air temperature minus dew point, degC (only used with AmbFloorC).</param>
    /// <param name="closedLoop">true = the output really drives the heater (Active); false = Monitor.</param>
    /// <param name="dtSec">seconds since the previous call.</param>
    public double Update(double margin, bool closedLoop, double dtSec, double ambMinusDewC = double.NaN)
    {
        if (double.IsNaN(margin) || double.IsInfinity(margin) || dtSec <= 0) return Output;
        _elapsedSec += dtSec;
        JustAutoReset = false;
        Margin = margin;
        bool cautious = Cautious;
        EffectiveTarget = TargetC + (cautious ? CautiousExtraC : 0.0);
        FloorActive = false;
        if (AmbFloorC > 0 && !double.IsNaN(ambMinusDewC) && !double.IsInfinity(ambMinusDewC))
        {
            double want = AmbFloorC + ambMinusDewC;          // margin that puts the lens AmbFloorC above the air
            if (want > EffectiveTarget) { EffectiveTarget = want; FloorActive = true; }
        }
        // Dew-risk boost: the lens is close to the dew point, so heat at once with everything the strap may take. The cautious-start
        // cap protects against a baseline that does not fit; dew on the lens is the bigger risk. Hysteresis keeps it from chattering.
        // Full power while the margin is below the warning margin (the gauge's DEW RISK line); off again as soon as it is back at
        // or above it. NOT the DewSmart target: heating up to the target at full power would overheat the lens.
        double boostOn = Math.Min(BoostBelowC, EffectiveTarget - 0.1);
        double boostOff = boostOn + BoostHysteresisC;
        if (!BoostEnabled) Boosting = false;
        else if (!Boosting && margin < boostOn) Boosting = true;
        else if (Boosting && margin >= boostOff) Boosting = false;
        double cap = Num.Clamp(MaxPct, 0, 100) * (cautious && !Boosting ? CautiousCapFactor : 1.0);
        double e = EffectiveTarget - margin;

        double dPv = double.IsNaN(_prevMargin) ? 0.0 : (margin - _prevMargin) / dtSec;   // degC per second
        _prevMargin = margin;
        _dFilt = 0.7 * _dFilt + 0.3 * dPv;
        Pterm = Kp * e;
        Dterm = Num.Clamp(-Kp * TdSec * _dFilt, -20.0, 20.0);

        if (closedLoop)
        {
            double ki = TiSec > 1 ? Kp / TiSec : 0.0;
            double iNew = Integral + ki * e * dtSec;
            double uTry = Baseline + Pterm + iNew + Dterm;
            bool satHigh = uTry > cap && e > 0, satLow = uTry < 0 && e < 0;
            if (!satHigh && !satLow && !Boosting) Integral = Num.Clamp(iNew, -cap, cap);

            // settled? small error, small drift, output not pinned
            double driftPerHour = Math.Abs(_dFilt) * 3600.0;
            bool calm = Math.Abs(e) < SettleBandC && driftPerHour < SettleDriftCPerHour && !satHigh && !satLow && !Boosting;
            _settledCount = calm ? _settledCount + 1 : 0;
            Settled = _settledCount >= SettleSamples;
            if (Settled)
            {
                double move = LearnRate * Integral;
                double nb = Num.Clamp(Baseline + move, 0, Num.Clamp(MaxPct, 0, 100));
                Integral -= nb - Baseline;      // move only what the baseline actually accepted
                Baseline = nb;
            }

            // mismatch: a big integral that does not go away
            // A big integral is normal while nothing is learned yet (Baseline 0: the integral is how the needed power is found) and while the
            // loop is settled (learning is moving the integral into the baseline). It only means "does not fit" when a learned baseline exists
            // and the loop still cannot settle.
            bool suspect = Math.Abs(Integral) >= MismatchI && Baseline > 0.5 && !Settled;
            if (suspect) { _mismatchSec += dtSec; if (_mismatchSec >= MismatchMinutes * 60.0) Mismatch = true; }
            else if (Math.Abs(Integral) < MismatchClearI) { _mismatchSec = 0; Mismatch = false; }

            // cannot hold: pinned at the cap, margin still short, after the cautious start
            if (!cautious && satHigh && e > SettleBandC) { _satSec += dtSec; if (_satSec >= CannotHoldMinutes * 60.0) CannotHold = true; }
            else if (e <= 0 || !satHigh) { _satSec = 0; CannotHold = false; }

            // forgive: a long settled period after an automatic reset
            if (Settled) { _stableSec += dtSec; if (_stableSec >= ResetForgiveMinutes * 60.0) AutoResets = 0; } else _stableSec = 0;

            // automatic reset: once per unsettled period, new setup assumed; a second mismatch is left flagged
            if (Mismatch && AutoReset && AutoResets == 0)
            {
                int n = AutoResets + 1;
                double keep = Num.Clamp(Output, 0, cap * CautiousCapFactor);   // bumpless: relearning must not cut the heater while the lens is protected by it
                Reset(0); AutoResets = n; JustAutoReset = true;
                Integral = Num.Clamp(keep - Pterm - Dterm, -cap, cap);        // the power that is working now becomes the new starting point (baseline 0, integral carries it)
                Output = Num.Clamp(Pterm + Integral + Dterm, 0, cap * CautiousCapFactor); return Output;
            }
        }
        else { Integral = 0; _settledCount = 0; Settled = false; _mismatchSec = 0; Mismatch = false; }

        Output = Boosting ? cap : Num.Clamp(Baseline + Pterm + Integral + Dterm, 0, cap);
        return Output;
    }
}
