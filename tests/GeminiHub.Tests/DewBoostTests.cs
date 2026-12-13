using GeminiHub.Core;
using Xunit;

namespace GeminiHub.Tests;

public class DewBoostTests
{
    [Fact]
    public void Close_to_the_dew_point_goes_to_full_power_even_in_the_cautious_start()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 100 };          // cautious start would cap at 75 %
        Assert.True(pid.Update(0.8, true, 30) >= 100 - 1e-9);
        Assert.True(pid.Boosting);
        Assert.True(pid.Cautious);
    }

    [Fact]
    public void Boost_ends_at_the_warning_margin_not_at_the_target()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 80, StartupMinutes = 0, BoostBelowC = 1.0 };
        pid.Update(0.5, true, 30); Assert.True(pid.Boosting);
        pid.Update(0.98, true, 30); Assert.True(pid.Boosting);
        Assert.Equal(80, pid.Output, 6);
        pid.Update(1.1, true, 30); Assert.False(pid.Boosting);           // above the warning margin: back to normal control
        Assert.True(pid.Output < 80);
    }

    [Fact]
    public void Warning_margin_is_the_setting_and_cautious_extra_does_not_move_it()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 100, BoostBelowC = 0.556 };
        pid.Update(0.4, true, 30); Assert.True(pid.Boosting);
        pid.Update(0.62, true, 30); Assert.False(pid.Boosting);
        pid.Update(0.5, true, 30); Assert.True(pid.Boosting);            // below it again
    }

    [Fact]
    public void No_boost_when_the_margin_is_comfortable_or_boost_is_off()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 80 };
        pid.Update(1.6, true, 30); Assert.False(pid.Boosting);
        var off = new DewPid { TargetC = 2.5, MaxPct = 80, BoostEnabled = false };
        off.Update(0.2, true, 30); Assert.False(off.Boosting); Assert.True(off.Output < 80 + 1e-9);
    }

    [Fact]
    public void Low_target_never_boosts_above_the_wanted_margin()
    {
        var pid = new DewPid { TargetC = 0.5, MaxPct = 80, StartupMinutes = 0 };
        pid.Update(0.45, true, 30); Assert.False(pid.Boosting);           // warning margin is capped just under the target
        pid.Update(-0.5, true, 30); Assert.True(pid.Boosting);            // actually under the dew point
    }

    [Fact]
    public void Boost_does_not_wind_up_the_integral()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 80, StartupMinutes = 0 };
        for (int i = 0; i < 40; i++) pid.Update(0.2, true, 30);
        Assert.True(pid.Boosting);
        Assert.True(Math.Abs(pid.Integral) < 1e-9);
    }

    [Fact]
    public void Boost_gets_the_lens_out_of_dew_risk_faster_than_without()
    {
        double Run(bool boost)
        {
            var plant = new ThermalPlant(0.3) { GainCPerPct = 0.04, TauSec = 420, DelaySec = 30 };
            var pid = new DewPid { TargetC = 2.5, MaxPct = 100, BoostEnabled = boost };
            double t = 0;
            for (int i = 0; i < 240; i++)                                  // 2 hours at 30 s
            {
                double u = pid.Update(plant.Margin, true, 30);
                plant.Step(u, 30); t += 30;
                if (plant.Margin >= 1.0) return t;
            }
            return t;
        }
        Assert.True(Run(true) < Run(false));
    }

    [Fact]
    public void A_big_integral_with_nothing_learned_yet_is_not_a_mismatch()
    {
        var pid = new DewPid { TargetC = 2.5, MaxPct = 100, StartupMinutes = 0, BoostEnabled = false };   // baseline 0: the integral is how the needed power is found
        for (int i = 0; i < 120; i++) pid.Update(1.5, true, 30);
        Assert.False(pid.Mismatch); Assert.Equal(0, pid.AutoResets);
    }

    [Fact]
    public void Automatic_relearning_does_not_cut_the_heater()
    {
        var pid = new DewPid(40) { TargetC = 2.5, MaxPct = 100, StartupMinutes = 0, BoostEnabled = false };
        double last = 0; bool reset = false;
        for (int i = 0; i < 200 && !reset; i++)
        {
            last = pid.Update(1.5, true, 30);                              // learned 40 % does not hold the target: unsettled with a big integral
            if (pid.JustAutoReset) { reset = true; Assert.True(pid.Output >= last * 0.7 - 1, "output " + pid.Output + " vs " + last); }
        }
        Assert.True(reset);
    }
}
