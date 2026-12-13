using GeminiHub.Core;
using Xunit;

namespace GeminiHub.Tests;

public class BenchSimModelTests
{
    private static (BenchSim sim, HubSettings s) Make(Action<HubSettings>? cfg = null)
    {
        var s = new HubSettings { BenchSimEnabled = true };
        cfg?.Invoke(s);
        return (new BenchSim(() => s), s);
    }

    [Fact]
    public void Dew_point_matches_the_Magnus_formula()
    {
        Assert.Equal(9.3, BenchSim.DewPoint(20, 50), 1);
        Assert.Equal(10.0, BenchSim.DewPoint(10, 100), 1);
        Assert.Equal(-6.8, BenchSim.DewPoint(0, 60), 1);
    }

    [Fact]
    public void Air_falls_at_the_set_rate_and_stops_at_the_floor()
    {
        var (sim, s) = Make(c => { c.BenchAmbientC = 10; c.BenchFallCPerHour = 2; c.BenchFloorC = 3; });
        sim.Advance(1800, 0); Assert.Equal(9.0, sim.AmbientC, 2);
        sim.Advance(3600 * 3, 0); Assert.Equal(3.0, sim.AmbientC, 2);     // 3.5 h at 2 C/h would be 3 C: floor reached
        sim.Advance(7200, 0); Assert.Equal(3.0, sim.AmbientC, 2);
    }

    [Fact]
    public void Humidity_changes_at_the_set_rate_and_is_limited_to_100()
    {
        var (sim, s) = Make(c => { c.BenchHumidity = 80; c.BenchHumidityRisePerHour = 10; });
        sim.Advance(3600, 0); Assert.Equal(90, sim.Humidity, 1);
        sim.Advance(3600 * 3, 0); Assert.Equal(100, sim.Humidity, 1);
    }

    [Fact]
    public void Unheated_lens_settles_below_the_air_by_the_sky_cooling_offset()
    {
        var (sim, s) = Make(c => { c.BenchAmbientC = 10; c.BenchFallCPerHour = 0; c.BenchLensBelowAirC = 2.5; c.BenchLagMinutes = 5; });
        sim.Advance(3600, 0);
        Assert.Equal(7.5, sim.LensC, 2);
    }

    [Fact]
    public void Heater_raises_the_lens_following_power_to_the_1_6_and_the_lag()
    {
        var (sim, s) = Make(c => { c.BenchFallCPerHour = 0; c.BenchLensBelowAirC = 2; c.BenchStrapRiseC = 4; c.BenchLagMinutes = 6; c.BenchDeadTimeSec = 0; });
        sim.Advance(3600, 0);
        double rest = sim.LensC;
        sim.Advance(360, 100);                                     // one time constant: 63 % of the way
        Assert.InRange(sim.LensC - rest, 4 * 0.60, 4 * 0.66);
        sim.Advance(3600, 100); Assert.Equal(rest + 4, sim.LensC, 1);
        sim.Advance(7200, 50); Assert.Equal(rest + 4 * Math.Pow(0.5, 1.6), sim.LensC, 1);
    }

    [Fact]
    public void Glass_colder_than_the_probe_counts_minutes_below_the_dew_point()
    {
        // air 10 C, 100 % RH -> dew point 10 C; probe rests 1.7 C below air; heater off the whole time
        var (sim, s) = Make(c => { c.BenchAmbientC = 10; c.BenchFloorC = 10; c.BenchFallCPerHour = 0; c.BenchHumidity = 100; c.BenchHumidityRisePerHour = 0; c.BenchLensBelowAirC = 0; c.BenchStrapRiseC = 4; c.BenchLagMinutes = 1; c.BenchDeadTimeSec = 0; c.BenchGlassBelowProbeC = 0.5; });
        sim.Advance(60, 100);                                       // the probe warms to ~ +0 .. above dew; glass is 0.5 C colder
        sim.Advance(1800, 100);                                     // 30 min at full power: probe about air + 4 C
        Assert.Equal(0, sim.ProbeBelowDewMin, 1);                   // the probe stayed above the dew point
        Assert.Equal(sim.LensC - 0.5, sim.GlassC, 3);
        var (sim2, s2) = Make(c => { c.BenchAmbientC = 10; c.BenchFloorC = 10; c.BenchFallCPerHour = 0; c.BenchHumidity = 100; c.BenchHumidityRisePerHour = 0; c.BenchLensBelowAirC = 0; c.BenchStrapRiseC = 4; c.BenchLagMinutes = 1; c.BenchDeadTimeSec = 0; c.BenchGlassBelowProbeC = 0.5; });
        sim2.Advance(3600, 0);                                      // no heat: probe = dew point, glass 0.5 C under it
        Assert.True(sim2.GlassBelowDewMin > 55);
    }

    [Fact]
    public void Dead_time_delays_the_response()
    {
        var (sim, s) = Make(c => { c.BenchFallCPerHour = 0; c.BenchStrapRiseC = 4; c.BenchLagMinutes = 1; c.BenchDeadTimeSec = 40; });
        sim.Advance(1800, 0);
        double rest = sim.LensC;
        sim.Advance(30, 100);  Assert.Equal(rest, sim.LensC, 3);   // still inside the dead time
        sim.Advance(30, 100);  Assert.True(sim.LensC > rest + 0.01);
    }

    [Fact]
    public void Apply_replaces_the_sensors_even_when_the_hub_has_none_and_passes_through_when_off()
    {
        var (sim, s) = Make();
        var raw = new HubStatus { AhtPresent = false, DsPresent = false, LensTempC = double.NaN, AmbientTempC = double.NaN, DewOutputPct = new double[] { 0, 0 } };
        var o = sim.Apply(raw);
        Assert.True(o.AhtPresent && o.DsPresent);
        Assert.Equal(s.BenchAmbientC, o.AmbientTempC, 1);
        Assert.False(double.IsNaN(o.LensTempC)); Assert.False(double.IsNaN(o.DewPointC)); Assert.Equal(s.BenchHumidity, o.HumidityPct, 0);
        s.BenchSimEnabled = false;
        Assert.Same(raw, sim.Apply(raw));
    }

    [Fact]
    public void Reset_counter_restarts_the_night()
    {
        var (sim, s) = Make(c => { c.BenchSpeed = 120; });
        var raw = new HubStatus { DewOutputPct = new double[] { 0, 0 } };
        sim.Apply(raw); Thread.Sleep(300); sim.Apply(raw);
        Assert.True(sim.SimSec > 10);
        s.BenchResetCount++; sim.Apply(raw);
        Assert.True(sim.SimSec < 5);
    }
}

[Collection("Simulator")]
public class BenchSimServiceTests
{
    [Fact]
    public async Task Sensorless_hub_runs_DewSmart_against_the_simulated_night()
    {
        // The simulated hub reports NO sensors. The bench simulation supplies them; DewSmart must take over and heat as the night cools.
        using var f = new ServiceFixture(c =>
        {
            c.DewSmartMode = new[] { (int)DewSmartMode.Active, 0 };
            c.DewSmartIntervalSec = 30; c.DewSmartTarget = new[] { 3.0, 3.0 }; c.DewSmartMaxPct = new[] { 80, 80 };
            c.DewSmartCeilAboveAmbC = new[] { 0.0, 0.0 };
            c.BenchSimEnabled = true; c.BenchSpeed = 60;                    // 1 real second = 1 simulated minute
            c.BenchAmbientC = 10; c.BenchFallCPerHour = 3; c.BenchHumidity = 90; c.BenchHumidityRisePerHour = 2;
            c.BenchLensBelowAirC = 2; c.BenchStrapRiseC = 6; c.BenchLagMinutes = 5; c.BenchDeadTimeSec = 20;
        }, s => { s.Aht = false; s.Ds = false; TransportFactory.SimulatorUrl = () => s.Url; });
        Assert.Equal(DewSmartMode.Active, (DewSmartMode)f.Hub.Settings.DewSmartMode[0]);
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1, 25000);                         // took over although the hub has no sensors
        await ServiceFixture.Until(() => f.Sim.DewManual[0] > 5, 40000);                        // lens close to the dew point: heats
        var st = f.Hub.Status!;
        Assert.True(st.AhtPresent && st.DsPresent);
        Assert.True(f.Hub.BenchActive);
        TransportFactory.SimulatorUrl = null;
        // the heater percent the hub reports feeds the lens model: after a while the lens margin is held near the target, not collapsing
        await Task.Delay(20000);
        var m = f.Hub.Status!;
        Assert.True(m.LensTempC - m.DewPointC > 0.5, $"margin {m.LensTempC - m.DewPointC:0.0} C");
    }
}
