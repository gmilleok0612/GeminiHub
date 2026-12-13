using GeminiHub.Core;
using GeminiHub.Server;
using Xunit;

namespace GeminiHub.Tests;

/// <summary>Simple first-order lens model with dead time: margin = baseMargin + gain * delayedPower, lagged by tau.</summary>
internal sealed class ThermalPlant
{
    public double BaseMargin, GainCPerPct = 0.08, TauSec = 600, DelaySec = 60, Margin;
    private readonly Queue<double> _delay = new();
    public ThermalPlant(double baseMargin) { BaseMargin = baseMargin; Margin = baseMargin; }
    public void Step(double powerPct, double dt)
    {
        _delay.Enqueue(powerPct);
        double applied = powerPct;
        int n = (int)Math.Round(DelaySec / dt);
        if (_delay.Count > n) applied = _delay.Dequeue();
        double ss = BaseMargin + GainCPerPct * applied;
        Margin += (ss - Margin) * (dt / TauSec);
    }
}

public class DewPidTests
{
    private const double Dt = 30;

    [Fact]
    public void Closed_loop_reaches_target_without_big_overshoot_and_learns_the_baseline()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 60 };
        var plant = new ThermalPlant(0.5);           // needs (2.5-0.5)/0.08 = 25 % at steady state
        double maxMargin = 0, u = 0;
        for (int i = 0; i < 6 * 120; i++)             // 6 hours
        {
            plant.Step(u, Dt);
            u = pid.Update(plant.Margin, true, Dt);
            maxMargin = Math.Max(maxMargin, plant.Margin);
            Assert.InRange(u, 0, 60);
        }
        Assert.InRange(plant.Margin, 2.3, 2.7);
        Assert.True(maxMargin < 3.6, "overshoot too large: " + maxMargin);
        Assert.InRange(pid.Baseline, 18, 32);         // learned roughly the 25 % that the plant needs
        Assert.True(pid.Settled);
        Assert.False(pid.Mismatch);
    }

    [Fact]
    public void Output_never_exceeds_the_cap_and_integral_does_not_wind_up()
    {
        var pid = new DewPid { TargetC = 5, MaxPct = 30, StartupMinutes = 0 };
        var plant = new ThermalPlant(-2);              // cannot reach 5 C with 30 %
        double u = 0;
        for (int i = 0; i < 4 * 120; i++) { plant.Step(u, Dt); u = pid.Update(plant.Margin, true, Dt); Assert.True(u <= 30.0001); }
        Assert.True(pid.Integral <= 30.0001);
        // conditions improve: power must drop promptly instead of staying pinned by wound-up integral
        plant.BaseMargin = 6;
        double after = 0;
        for (int i = 0; i < 40; i++) { plant.Step(u, Dt); u = pid.Update(plant.Margin, true, Dt); after = u; }
        Assert.True(after < 10, "still pinned after conditions improved: " + after);
    }

    [Fact]
    public void First_minutes_are_cautious_lower_cap_and_larger_target()
    {
        var pid = new DewPid { TargetC = 2.0, MaxPct = 60, Baseline = 50 };
        double u = pid.Update(1.2, true, Dt);          // well short of the target but not in dew risk: would command the cap (the dew-risk boost has its own tests)
        Assert.True(pid.Cautious);
        Assert.InRange(u, 44.9, 45.1);                 // 75 % of 60
        Assert.Equal(2.5, pid.EffectiveTarget, 3);
        for (int i = 0; i < 45; i++) u = pid.Update(1.2, true, Dt);   // 22 minutes
        Assert.False(pid.Cautious);
        Assert.InRange(u, 59.9, 60.1);
    }

    [Fact]
    public void Monitor_mode_never_integrates_or_learns()
    {
        var pid = new DewPid { TargetC = 3, MaxPct = 60, StartupMinutes = 0 };
        for (int i = 0; i < 500; i++) pid.Update(0.5, false, Dt);
        Assert.Equal(0, pid.Integral);
        Assert.Equal(0, pid.Baseline);
        Assert.False(pid.Mismatch);
        Assert.True(pid.Output > 0);                    // still produces a suggestion (P term)
    }

    [Fact]
    public void Mismatch_resets_automatically_once_and_starts_cautious()
    {
        // lens stuck 1.5 C below target whatever the controller does (strap swapped/loose, probe moved), learned baseline 30 %
        var pid = new DewPid { TargetC = 3, MaxPct = 100, StartupMinutes = 0, Baseline = 30 };
        int stepsToReset = 0;
        for (int i = 0; i < 6 * 120 && !pid.JustAutoReset; i++) { pid.Update(1.5, true, Dt); stepsToReset++; }
        Assert.True(pid.JustAutoReset);               // happened without any user action
        Assert.InRange(stepsToReset * Dt / 60.0, 15, 30);   // about 15 min of mismatch, not an hour
        Assert.Equal(1, pid.AutoResets);
        Assert.Equal(0, pid.Baseline);
        Assert.True(pid.Output > 0);                  // bumpless: the heater is not cut; the working power is carried by the integral while relearning
        Assert.False(pid.Mismatch);
        pid.StartupMinutes = 20;                      // the test disabled the cautious window; turn it on to check the restart
        Assert.True(pid.Cautious);
    }

    [Fact]
    public void Weak_strap_pinned_at_cap_flags_cannot_hold_and_stays_at_cap()
    {
        var plant = new ThermalPlant(-2.0) { GainCPerPct = 0.02 };   // 80 % can only add 1.6 C: target 2.5 C is out of reach
        var pid = new DewPid { TargetC = 2.5, MaxPct = 80, StartupMinutes = 20 };
        for (int i = 0; i < 6 * 180; i++) { double u = pid.Update(plant.Margin, true, Dt); plant.Step(u, Dt); }
        Assert.True(pid.CannotHold);
        Assert.InRange(pid.Output, 75, 80.01);
        Assert.Equal(0, pid.AutoResets);          // resetting cannot help a weak strap
    }

    [Fact]
    public void Persistent_large_integral_raises_mismatch_and_reset_clears_it()
    {
        var pid = new DewPid { TargetC = 3, MaxPct = 100, StartupMinutes = 0, Baseline = 30, AutoReset = false };
        // lens stuck 1.5 C below target no matter what the controller does (loose strap / moved probe)
        for (int i = 0; i < 6 * 120 && !pid.Mismatch; i++) pid.Update(1.5, true, Dt);
        Assert.True(pid.Mismatch);
        pid.StartupMinutes = 20;
        pid.Reset(0);
        Assert.False(pid.Mismatch);
        Assert.Equal(0, pid.Integral);
        Assert.True(pid.Cautious);
    }

    [Fact]
    public void Ambient_floor_raises_the_target_margin_only_when_it_is_higher()
    {
        // air only 0.5 C above the dew point: lens 1.1 C above the air = margin 1.6 C, which beats the 1.0 C dew target
        var pid = new DewPid { TargetC = 1.0, AmbFloorC = 1.1, StartupMinutes = 0 };
        pid.Update(1.0, true, Dt, 0.5);
        Assert.True(pid.FloorActive);
        Assert.InRange(pid.EffectiveTarget, 1.59, 1.61);
        // dry-ish air with the floor off: unchanged
        var off = new DewPid { TargetC = 1.0, AmbFloorC = 0, StartupMinutes = 0 };
        off.Update(1.0, true, Dt, 0.5);
        Assert.False(off.FloorActive);
        Assert.Equal(1.0, off.EffectiveTarget, 3);
        // no ambient reading: floor ignored
        var nan = new DewPid { TargetC = 1.0, AmbFloorC = 1.1, StartupMinutes = 0 };
        nan.Update(1.0, true, Dt);
        Assert.False(nan.FloorActive);
    }

    [Fact]
    public void Ambient_floor_closed_loop_holds_the_lens_above_the_air()
    {
        var plant = new ThermalPlant(-0.5);                     // unheated lens 0.5 C below the dew point; air 0.3 C above the dew point
        var pid = new DewPid { TargetC = 0.5, AmbFloorC = 1.1, StartupMinutes = 0, MaxPct = 80 };
        for (int i = 0; i < 6 * 240; i++) { double u = pid.Update(plant.Margin, true, Dt, 0.3); plant.Step(u, Dt); }
        Assert.InRange(plant.Margin - 0.3, 0.9, 1.4);           // lens - air about +1.1 C
    }

    [Fact]
    public void Garbage_input_is_ignored()
    {
        var pid = new DewPid { Baseline = 10 };
        double before = pid.Output;
        Assert.Equal(before, pid.Update(double.NaN, true, Dt));
        Assert.Equal(before, pid.Update(double.PositiveInfinity, true, Dt));
        Assert.Equal(before, pid.Update(1.0, true, 0));
    }
}

public class DewSmartServiceTests
{
    private static void Cfg(HubSettings c, DewSmartMode m)
    {
        c.DewSmartMode = new[] { (int)m, 0 };
        c.DewSmartIntervalSec = 5; c.DewSmartTarget = new[] { 3.0, 3.0 };
        c.DewSmartMaxPct = new[] { 60, 60 };
    }

    [Fact]
    public async Task Monitor_only_never_changes_the_hub()
    {
        using var f = new ServiceFixture(c => Cfg(c, DewSmartMode.Monitor), s => { s.LensC = 4.0; });   // margin ~ -1: PID would heat hard
        await ServiceFixture.Until(() => f.Hub.DewSmart(1).MarginC is double m && !double.IsNaN(m), 15000);
        await Task.Delay(2500);
        Assert.Equal(0, f.Sim.DewMode[0]);
        Assert.DoesNotContain(f.Sim.Log, l => l.Contains(">M11#"));
        var d = f.Hub.DewSmart(1);
        Assert.Equal(DewSmartMode.Monitor, d.Mode);
        Assert.True(d.SuggestPct > 0);
        Assert.False(d.HubManual);
    }

    [Fact]
    public async Task Engage_from_the_window_hands_the_heater_to_DewSmart_and_it_takes_over()
    {
        using var f = new ServiceFixture(c => Cfg(c, DewSmartMode.Off), s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp, 15000);
        Assert.False(f.Hub.DewSmartEngaged(1));
        await Task.Run(() => f.Hub.EngageDewSmart(1));
        Assert.True(f.Hub.DewSmartEngaged(1));
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] > 0, 25000);   // DewSmart took over (hub Manual, heating)
        Assert.False(f.Hub.DewSmartEngaged(2));
        await Task.Run(() => f.Hub.SetDewMode(1, DewMode.Manual));                                // the ASCOM path still hands the heater back by hand
        Assert.False(f.Hub.DewSmartEngaged(1));
    }

    [Fact]
    public async Task A_learned_power_is_only_saved_after_the_user_confirms()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Off); c.DewProfiles.Add(new DewProfile { Name = "AP155", Baseline = 30 }); c.DewProfileActive[0] = "AP155"; c.DewSmartBaseline[0] = 30; }, s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp, 15000);
        f.Hub.Settings.DewSmartPending[0] = 42;                       // what the learning proposes
        Assert.Equal(30, f.Hub.SavedLearned(1));
        Assert.True(f.Hub.LearnPromptDue(1));                          // DewSmart not in control: ask now
        f.Hub.MarkLearnAsked(1); Assert.False(f.Hub.LearnPromptDue(1));
        f.Hub.DiscardLearned(1);                                        // No: nothing is overwritten
        Assert.Equal(30, f.Hub.SavedLearned(1)); Assert.Equal(30, f.Hub.Settings.DewProfiles[0].Baseline); Assert.True(f.Hub.PendingLearned(1) < 0);
        f.Hub.Settings.DewSmartPending[0] = 42;
        f.Hub.CommitLearned(1);                                         // Yes
        Assert.Equal(42, f.Hub.SavedLearned(1)); Assert.Equal(42, f.Hub.Settings.DewProfiles[0].Baseline); Assert.True(f.Hub.PendingLearned(1) < 0);
    }

    [Fact]
    public async Task A_learned_power_can_be_saved_to_another_or_a_new_profile_leaving_the_saved_value_alone()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Off); c.DewProfiles.Add(new DewProfile { Name = "A", Baseline = 30 }); c.DewProfiles.Add(new DewProfile { Name = "B", Baseline = 20 }); c.DewProfileActive[0] = "A"; c.DewSmartBaseline[0] = 30; }, s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp, 15000);
        f.Hub.Settings.DewSmartPending[0] = 44;
        f.Hub.CommitLearnedToProfile(1, "B");
        Assert.Equal(44, f.Hub.Settings.DewProfiles[1].Baseline); Assert.Equal(30, f.Hub.Settings.DewProfiles[0].Baseline); Assert.Equal(30, f.Hub.SavedLearned(1));
        f.Hub.Settings.DewSmartPending[0] = 51;
        f.Hub.CommitLearnedToProfile(1, "Dark site");
        var np = f.Hub.Settings.DewProfiles.Find(x => x.Name == "Dark site")!;
        Assert.Equal(51, np.Baseline); Assert.Equal(f.Hub.Settings.DewSmartMaxPct[0], np.MaxPct); Assert.Equal(30, f.Hub.SavedLearned(1)); Assert.True(f.Hub.PendingLearned(1) < 0);
    }

    [Fact]
    public async Task A_frozen_profile_never_asks_and_never_learns()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Off); c.DewProfiles.Add(new DewProfile { Name = "AP155", Baseline = 30, Frozen = true }); c.DewProfileActive[0] = "AP155"; }, s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp, 15000);
        Assert.True(f.Hub.IsProfileFrozen(0));
        f.Hub.Settings.DewSmartPending[0] = 42;
        Assert.False(f.Hub.LearnPromptDue(1));
    }

    [Fact]
    public async Task Loading_an_equipment_profile_starts_DewSmart_from_its_learned_power_and_keeps_it_up_to_date()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Active); c.DewProfiles.Add(new DewProfile { Name = "AP155", Baseline = 35 }); c.DewProfileActive[0] = "AP155"; }, s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp, 15000);
        await Task.Run(() => f.Hub.LoadDewBaseline(1, 35));
        await ServiceFixture.Until(() => f.Hub.DewSmart(1).BaselinePct > 30, 15000);              // seeded from the profile, not from 0
        await Task.Run(() => f.Hub.ResetDewSmart(1));                                              // forgetting the learning also clears the active profile's power
        Assert.Equal(0, f.Hub.Settings.DewProfiles[0].Baseline);
    }

    [Fact]
    public async Task Auto_follows_the_AUTO_choice_firmware_monitor_or_DewSmart_and_Manual_leaves_it_alone()
    {
        using var f = new ServiceFixture(c => Cfg(c, DewSmartMode.Off), s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp, 15000);
        f.Hub.Settings.DewAutoEngine[0] = 0;                                                       // hub firmware Auto
        await Task.Run(() => f.Hub.EngageAuto(1));
        Assert.Equal(DewMode.Auto, f.Hub.GetDewMode(1)); Assert.False(f.Hub.DewSmartEngaged(1));
        Assert.Equal((int)DewSmartMode.Off, f.Hub.Settings.DewSmartMode[0]);
        f.Hub.Settings.DewAutoEngine[0] = 1;                                                       // hub Auto, DewSmart only monitors
        await Task.Run(() => f.Hub.EngageAuto(1));
        Assert.False(f.Hub.DewSmartEngaged(1)); Assert.Equal((int)DewSmartMode.Monitor, f.Hub.Settings.DewSmartMode[0]);
        f.Hub.Settings.DewAutoEngine[0] = 2;                                                       // DewSmart in control
        await Task.Run(() => f.Hub.ApplyAutoEngine(1));                                            // the heater is in AUTO: applies now
        Assert.True(f.Hub.DewSmartEngaged(1));
        await Task.Run(() => f.Hub.SetDewMode(1, DewMode.Manual));                                 // Manual turns DewSmart off but keeps the AUTO choice
        Assert.False(f.Hub.DewSmartEngaged(1)); Assert.Equal(2, f.Hub.Settings.DewAutoEngine[0]);
        f.Hub.Settings.DewAutoEngine[0] = 0;
        await Task.Run(() => f.Hub.ApplyAutoEngine(1));                                            // in Manual: changing the choice does not switch the heater
        Assert.Equal(DewMode.Manual, f.Hub.GetDewMode(1));
        await Task.Run(() => f.Hub.EngageAuto(1));                                                 // back to AUTO = hub firmware now
        Assert.Equal(DewMode.Auto, f.Hub.GetDewMode(1)); Assert.False(f.Hub.DewSmartEngaged(1));
    }

    [Fact]
    public async Task DewSmart_with_a_missing_sensor_ends_in_manual_not_in_the_hubs_hold_last_power_Auto()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Active); c.DewFallbackDelaySec = 2; c.DewFallbackPercent = 35; }, s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] > 0, 20000);   // DewSmart is driving
        f.Sim.Ds = false;                                                                           // lens probe lost
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] == 35 && f.Hub.DewFallbackActive(1), 25000);
        Assert.True(f.Hub.DewSmartEngaged(1));                                                      // the choice is kept
        f.Sim.Ds = true;                                                                            // probe back: DewSmart takes over again
        await ServiceFixture.Until(() => !f.Hub.DewFallbackActive(1) && f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] != 35, 40000);
        Assert.True(f.Hub.DewSmartEngaged(1));
    }

    [Fact]
    public async Task A_bench_simulation_does_not_hide_missing_real_probes_from_a_firmware_Auto_heater()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Off); c.DewFallbackDelaySec = 2; c.DewFallbackPercent = 35; }, s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Hub.LinkUp && f.Sim.DewMode[0] == 0, 15000);
        f.Sim.Ds = false;                                                  // the real probe is missing
        f.Hub.Settings.BenchSimEnabled = true;                             // the simulation feeds good readings
        Assert.True(f.Hub.Status!.DsPresent);                              // as seen by DewSmart
        await ServiceFixture.Until(() => f.Hub.HeaterSensorsMissing(1), 5000);   // firmware Auto needs the real probe
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] == 35 && f.Hub.DewFallbackActive(1), 25000);
    }

    [Fact]
    public async Task Active_takes_over_in_manual_and_returns_to_auto_on_shutdown()
    {
        var f = new ServiceFixture(c => Cfg(c, DewSmartMode.Active), s => { s.LensC = 4.0; });
        try
        {
            await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] > 0, 20000);
            Assert.InRange(f.Sim.DewManual[0], 1, 60);      // lens 0.2 C above the dew point = dew risk: the boost ignores the cautious cap and uses the full 60 %
            Assert.True(f.Hub.DewSmart(1).HubManual);
            Assert.Equal(0, f.Sim.DewMode[1]);              // heater 2 untouched
        }
        finally { f.Hub.Release(); }                         // last client leaves
        f.Hub.Dispose();                                     // closes the link: must hand the heater back first
        Assert.Equal(0, f.Sim.DewMode[0]);
        f.Sim.Dispose();
    }

    [Fact]
    public async Task Setting_the_heater_by_hand_turns_active_off()
    {
        using var f = new ServiceFixture(c => Cfg(c, DewSmartMode.Active), s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1, 20000);
        f.Hub.SetDewMode(1, DewMode.Auto);
        Assert.Equal((int)DewSmartMode.Off, f.Hub.Settings.DewSmartMode[0]);
        await Task.Delay(2500);
        Assert.Equal(0, f.Sim.DewMode[0]);
    }

    [Fact]
    public async Task Lens_over_the_limit_above_air_cuts_the_heater_and_resumes_when_it_cools()
    {
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Active); c.DewSmartCeilAboveAmbC = new[] { 5.5, 5.5 }; },
                                         s => { s.AmbientC = 10; s.LensC = 11; s.Humidity = 95; });
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1, 20000);          // DewSmart took over (margin small: it heats)
        f.Sim.LensC = 17;                                                         // 7 C above the air, limit 5.5
        await ServiceFixture.Until(() => f.Hub.DewSmart(1).State.Contains("temperature limit"), 15000);
        await ServiceFixture.Until(() => f.Sim.DewManual[0] == 0, 15000);
        Assert.Equal(1, f.Sim.DewMode[0]);                                        // stays Manual at 0 %, not hub Auto (which would heat)
        Assert.Contains("limit", f.Hub.DewSmartNotice);
        f.Sim.LensC = 10.5;                                                       // cooled to 0.5 C above the air
        await ServiceFixture.Until(() => !f.Hub.DewSmart(1).State.Contains("temperature limit"), 15000);
    }

    [Fact]
    public async Task Absolute_lens_limit_cuts_the_heater_even_when_the_air_is_warm_and_resumes_when_it_cools()
    {
        // ambient limit off; only the absolute limit (20 C) is set. Air 18, lens 19: fine. Lens to 21 C: cut. Back to 18.5: resumes.
        using var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Active); c.DewSmartCeilAboveAmbC = new[] { 0.0, 0.0 }; c.DewSmartCeilAbsC = new[] { 20.0, 0.0 }; },
                                         s => { s.AmbientC = 18; s.LensC = 19; s.Humidity = 95; });
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1, 20000);
        Assert.DoesNotContain("temperature limit", f.Hub.DewSmart(1).State);
        f.Sim.LensC = 21;
        await ServiceFixture.Until(() => f.Hub.DewSmart(1).State.Contains("temperature limit"), 15000);
        await ServiceFixture.Until(() => f.Sim.DewManual[0] == 0, 15000);
        Assert.Equal(1, f.Sim.DewMode[0]);
        f.Sim.LensC = 19.5;                                                       // inside the 1 C hysteresis: still cut
        await Task.Delay(2500);
        Assert.Contains("temperature limit", f.Hub.DewSmart(1).State);
        f.Sim.LensC = 18.5;
        await ServiceFixture.Until(() => !f.Hub.DewSmart(1).State.Contains("temperature limit"), 15000);
    }

    [Fact]
    public async Task Reference_toggle_measures_the_target_above_the_air_instead_of_the_dew_point()
    {
        // dry air: dew point far below the air. Lens = air. Target 2 above the DEW POINT is already met (no heat);
        // target 2 above the AIR is not (heat).
        void Dry(SimulatedHub s) { s.AmbientC = 10; s.LensC = 10; s.Humidity = 40; }
        using (var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Active); c.DewSmartTarget = new[] { 2.0, 2.0 }; c.DewSmartRef = new[] { 0, 0 }; c.DewSmartCeilAboveAmbC = new[] { 0.0, 0.0 }; }, Dry))
        {
            await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1, 20000);
            await Task.Delay(8000);
            Assert.True(f.Sim.DewManual[0] <= 1, "dew-point reference: no heat needed, got " + f.Sim.DewManual[0]);
        }
        using (var f = new ServiceFixture(c => { Cfg(c, DewSmartMode.Active); c.DewSmartTarget = new[] { 2.0, 2.0 }; c.DewSmartRef = new[] { 1, 0 }; c.DewSmartCeilAboveAmbC = new[] { 0.0, 0.0 }; }, Dry))
        {
            await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] > 5, 20000);
        }
    }

    [Fact]
    public async Task Missing_sensor_hands_the_heater_back_to_auto()
    {
        using var f = new ServiceFixture(c => Cfg(c, DewSmartMode.Active), s => { s.LensC = 4.0; });
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1, 20000);
        f.Sim.Ds = false;
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 0, 20000);
    }

    [Fact]
    public void Csv_gets_pid_columns_before_the_raw_frame()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ghcsv-" + Guid.NewGuid());
        try
        {
            var store = new SettingsStore(dir);
            var csv = new CsvLogger(store) { ExtraHeader = "A,B", ExtraValues = () => "1,2" };
            store.Current.LogCsv = true; store.Current.LogCsvSeconds = 1;
            csv.OnStatus(new HubStatus { Raw = "*G#" });
            var lines = File.ReadAllLines(csv.CurrentFile!);
            Assert.EndsWith("Watts,A,B,RawFrame", lines[0]);
            Assert.EndsWith(",1,2,\"*G#\"", lines[1]);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
