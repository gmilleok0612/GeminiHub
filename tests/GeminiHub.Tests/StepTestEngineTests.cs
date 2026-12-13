using GeminiHub.Core;
using GeminiHub.TestTool;
using Xunit;

namespace GeminiHub.Tests;

public class StepTestEngineTests
{
    /// <summary>First-order lens model: lens = ambient + offset + gain*pct, settling with time constant tau.</summary>
    private sealed class Plant
    {
        public double Amb = 10, Lens = 10.4, Gain = 0.15, Tau = 240, Offset = 0.4;
        public double Pct;            // what the heater is really doing
        public bool IgnoreCommands;   // hub not following
        public double RateBoost = 1;  // runaway multiplier on gain
        public void Step(double dt) => Lens += (Amb + Offset + Gain * RateBoost * Pct - Lens) * dt / Tau;
        public HubStatus Status(double reportedPct) => new()
        {
            DsPresent = true, AhtPresent = true, LensTempC = Lens, AmbientTempC = Amb, HumidityPct = 70, DewPointC = Amb - 3,
            DewOutputPct = new[] { reportedPct, 0.0 }, DewModeFlag = new[] { 1, 0 }, DewEnabled = new double[] { 1, 0 },
            Volts = 13, Amps = 1, Watts = 13, Raw = "*Gtest#",
        };
    }

    private static StepTestConfig Cfg() => new() { BaselineMin = 5, MinHoldMin = 8, MaxHoldMin = 40, SettleWindowMin = 6, SettleDeltaC = 0.1, MinCooldownMin = 3, MaxCooldownMin = 40, CooldownBandC = 0.3 };

    private static (StepTestEngine e, List<Act> all, double t) Run(StepTestConfig c, Plant p, double maxSec, Func<double, StepTestEngine, bool>? stop = null)
    {
        var e = new StepTestEngine(c);
        var all = new List<Act>();
        double t = 0;
        var first = e.Start(t, p.Status(0), out var err);
        Assert.Null(err);
        all.AddRange(first!);
        Apply(first!, p);
        for (; t < maxSec && !e.Finished; t += 1)
        {
            p.Step(1);
            var acts = e.Tick(t + 1, p.Status(p.Pct), 1);
            all.AddRange(acts); Apply(acts, p);
            if (stop != null && stop(t, e)) break;
        }
        return (e, all, t);
    }

    private static void Apply(List<Act> acts, Plant p)
    {
        foreach (var a in acts) if (a.Kind == ActKind.SetPct && !p.IgnoreCommands) p.Pct = a.Pct;
        foreach (var a in acts) if (a.Kind == ActKind.ReturnAuto) p.Pct = 0;
    }

    [Fact]
    public void NormalStaircaseCompletesAndReturnsToAuto()
    {
        var p = new Plant();
        var (e, all, t) = Run(Cfg(), p, 12 * 3600);
        Assert.True(e.Finished); Assert.False(e.Aborted);
        var pcts = all.Where(a => a.Kind == ActKind.SetPct).Select(a => a.Pct).ToList();
        // baseline 0, then 15,0,30,0,50,0 (cooldowns)
        Assert.Equal(new[] { 0, 15, 0, 30, 0, 50, 0 }, pcts);
        Assert.Equal(ActKind.ReturnAuto, all.Last().Kind);
        Assert.Contains(e.Events, s => s.Contains("settled"));
        Assert.Contains(e.Events, s => s.StartsWith("TEST COMPLETE"));
    }

    [Fact]
    public void SettleDetectionMeasuresGainReasonably()
    {
        var p = new Plant();
        var (e, _, _) = Run(Cfg(), p, 12 * 3600);
        // step 1 (15 %) should have settled near +2.25 C (= +4.05 F) vs baseline
        var line = e.Events.First(s => s.StartsWith("step 1 (15 %) settled"));
        Assert.Matches(@"lens \+(3\.[6-9]\d|4\.[0-1]\d) F", line);
    }

    [Fact]
    public void CeilingAbortsAndDropsHeater()
    {
        var p = new Plant { Gain = 0.9 };           // 50 % would settle 45 C above ambient
        var c = Cfg(); c.Steps = new[] { 50 }; c.CeilingAboveAmbientC = 8; c.RiseLimitCPerMin = 50;
        var (e, all, _) = Run(c, p, 6 * 3600);
        Assert.True(e.Aborted);
        Assert.Contains("ceiling", e.AbortReason);
        var tail = all.TakeLast(2).ToList();
        Assert.Equal(ActKind.SetPct, tail[0].Kind); Assert.Equal(0, tail[0].Pct);
        Assert.Equal(ActKind.ReturnAuto, tail[1].Kind);
    }

    [Fact]
    public void FastRiseAborts()
    {
        var p = new Plant { Tau = 20, Gain = 0.9 };  // probe sitting right on the strap
        var c = Cfg(); c.Steps = new[] { 15 }; c.CeilingAbsoluteC = 200; c.CeilingAboveAmbientC = 100; c.RiseLimitCPerMin = 1.0;
        var (e, _, _) = Run(c, p, 6 * 3600);
        Assert.True(e.Aborted);
        Assert.Contains("rising", e.AbortReason);
    }

    [Fact]
    public void StaleDataAborts()
    {
        var c = Cfg(); var e = new StepTestEngine(c); var p = new Plant();
        Assert.NotNull(e.Start(0, p.Status(0), out _));
        var acts = e.Tick(60, p.Status(0), 40);
        Assert.True(e.Aborted); Assert.Equal(ActKind.ReturnAuto, acts.Last().Kind);
    }

    [Fact]
    public void DewMarginGuardAbortsAfterDebounceAndRefusesBadStart()
    {
        var c = Cfg(); var e = new StepTestEngine(c); var p = new Plant();
        Assert.NotNull(e.Start(0, p.Status(0), out _));
        // dew point climbs to 1 C below the lens: margin 1.4 < 2
        var wet = p.Status(0) with { DewPointC = p.Lens - 1.4 };
        e.Tick(10, wet, 1); e.Tick(20, wet, 1);
        Assert.False(e.Aborted);                       // still inside the 20 s debounce
        var acts = e.Tick(31, wet, 1);
        Assert.True(e.Aborted); Assert.Contains("dew point", e.AbortReason);
        Assert.Equal(ActKind.ReturnAuto, acts.Last().Kind);
        // a short dip that recovers does not abort
        var e2 = new StepTestEngine(c); e2.Start(0, p.Status(0), out _);
        e2.Tick(10, wet, 1); e2.Tick(20, p.Status(0), 1); e2.Tick(45, wet, 1);
        Assert.False(e2.Aborted);
        // start refused when the margin is already thin, or the dew point is missing
        var e3 = new StepTestEngine(c);
        Assert.Null(e3.Start(0, p.Status(0) with { DewPointC = p.Lens - 2.5 }, out var err)); Assert.Contains("above the dew point", err);
        Assert.Null(new StepTestEngine(c).Start(0, p.Status(0) with { DewPointC = double.NaN }, out err)); Assert.Contains("dew point", err);
    }

    [Fact]
    public void LostLensAborts()
    {
        var c = Cfg(); var e = new StepTestEngine(c); var p = new Plant();
        e.Start(0, p.Status(0), out _);
        var bad = p.Status(0) with { DsPresent = false, LensTempC = double.NaN };
        e.Tick(5, bad, 1);
        Assert.True(e.Aborted); Assert.Contains("lens", e.AbortReason);
    }

    [Fact]
    public void HubNotFollowingIsResentThenAborted()
    {
        var p = new Plant { IgnoreCommands = true };
        var c = Cfg(); c.BaselineMin = 0.1; c.Steps = new[] { 15 };
        var (e, all, _) = Run(c, p, 3600);
        Assert.True(e.Aborted); Assert.Contains("does not follow", e.AbortReason);
        Assert.Contains(e.Events, s => s.Contains("resending"));
    }

    [Fact]
    public void RejectsBadConfigAndMissingLens()
    {
        var e = new StepTestEngine(new StepTestConfig { Steps = new[] { 80 }, MaxPct = 60 });
        Assert.Null(e.Start(0, new Plant().Status(0), out var err)); Assert.Contains("1..60", err);
        var e2 = new StepTestEngine(Cfg());
        Assert.Null(e2.Start(0, new Plant().Status(0) with { LensTempC = double.NaN }, out err)); Assert.Contains("lens", err);
        var hot = new Plant { Lens = 24, Amb = 10 };
        var e3 = new StepTestEngine(Cfg());
        Assert.Null(e3.Start(0, hot.Status(0), out err)); Assert.Contains("ceiling", err);
    }

    [Fact]
    public void AbortWhenIdleDoesNothingAndParsesSteps()
    {
        Assert.Empty(new StepTestEngine(Cfg()).Abort("x"));
        Assert.True(StepTestConfig.TryParseSteps("15, 30;50", out var s)); Assert.Equal(new[] { 15, 30, 50 }, s);
        Assert.False(StepTestConfig.TryParseSteps("15,abc", out _));
    }

    [Fact]
    public void UnsettledStepIsReportedAtMaxHold()
    {
        var p = new Plant { Tau = 4000 };            // never settles within the hold
        var c = Cfg(); c.Steps = new[] { 15 }; c.MaxHoldMin = 10; c.MinHoldMin = 8; c.MaxCooldownMin = 5; c.MinCooldownMin = 3;
        var (e, _, _) = Run(c, p, 6 * 3600);
        Assert.Contains(e.Events, s => s.Contains("NOT settled"));
        Assert.False(e.Aborted);
    }
}
