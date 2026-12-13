using GeminiHub.Core;
using GeminiHub.Server;
using Xunit;

namespace GeminiHub.Tests;

/// <summary>"Run Simulation": the link goes to the built-in simulated hub, driven by the Bench test parameters.</summary>
[Collection("Simulator")]
public class SimulationModeTests
{
    private static (HubService hub, SimulatedHub sim, SettingsStore store, string dir) Make(Action<HubSettings> cfg)
    {
        var sim = new SimulatedHub { PushIntervalMs = 200, ReportAutoOutput = true };
        TransportFactory.SimulatorUrl = () => sim.Url;
        var dir = Path.Combine(Path.GetTempPath(), "ghsim-" + Guid.NewGuid());
        var store = new SettingsStore(dir);
        store.Current.Port = "";                 // no COM port at all
        store.Current.BenchSimEnabled = true;
        cfg(store.Current);
        var hub = new HubService(store);
        sim.SensorSource = () => (store.Current.BenchHumiditySensor, store.Current.BenchLensSensor, hub.Bench.LensC, hub.Bench.DewPointC);
        return (hub, sim, store, dir);
    }

    private static void Done(HubService hub, SimulatedHub sim, string dir)
    {
        hub.Dispose(); sim.Dispose(); TransportFactory.SimulatorUrl = null;
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void Effective_port_is_the_simulator_only_while_the_simulation_runs()
    {
        var s = new HubSettings { Port = "COM5" };
        Assert.Equal("COM5", s.EffectivePort);
        Assert.False(s.BenchSimEnabled);
        s.Port = "Simulator";
        Assert.True(s.BenchSimEnabled);
        Assert.True(TransportFactory.IsSimulator(s.EffectivePort));
    }

    [Fact]
    public void Simulation_connects_without_any_com_port_and_shows_the_bench_night()
    {
        var (hub, sim, store, dir) = Make(c => { c.BenchAmbientC = 8; c.BenchHumidity = 80; });
        try
        {
            hub.Acquire();
            Assert.True(hub.WaitForLinkAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
            ServiceFixture.Until(() => hub.Status != null).GetAwaiter().GetResult();
            Assert.Equal(8, hub.Status!.AmbientTempC, 0);
            Assert.Equal(80, hub.Status.HumidityPct, 0);
            Assert.True(hub.Status.AhtPresent && hub.Status.DsPresent);
        }
        finally { Done(hub, sim, dir); }
    }

    [Fact]
    public void Detached_sensors_read_as_missing()
    {
        var (hub, sim, store, dir) = Make(c => { c.BenchHumiditySensor = false; c.BenchLensSensor = false; });
        try
        {
            hub.Acquire();
            Assert.True(hub.WaitForLinkAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
            ServiceFixture.Until(() => hub.Status != null).GetAwaiter().GetResult();
            Assert.False(hub.Status!.AhtPresent); Assert.False(hub.Status.DsPresent);
            Assert.True(double.IsNaN(hub.Status.LensTempC));
            Assert.Equal(0, sim.HeaterPct(0));        // the hub's Auto does nothing without its sensors
        }
        finally { Done(hub, sim, dir); }
    }

    [Fact]
    public void Hub_auto_follows_the_simulated_night_on_both_heaters()
    {
        // lens 1.7 C under the air, humid: the margin is small, so both Auto heaters must be working and reported
        var (hub, sim, store, dir) = Make(c => { c.BenchAmbientC = 10; c.BenchHumidity = 95; c.BenchLensBelowAirC = 1.0; c.BenchFallCPerHour = 0; });
        try
        {
            hub.Acquire();
            Assert.True(hub.WaitForLinkAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
            ServiceFixture.Until(() => hub.Status != null && hub.Status.DewOutputPct[0] > 0 && hub.Status.DewOutputPct[1] > 0, 15000).GetAwaiter().GetResult();
        }
        finally { Done(hub, sim, dir); }
    }

    [Fact]
    public void Typical_night_defaults_saturate_after_twelve_degrees_F()
    {
        var d = new HubSettings();
        double drop = d.BenchFallCPerHour * ((100 - d.BenchHumidity) / d.BenchHumidityRisePerHour);   // degrees C fallen when RH hits 100
        Assert.Equal(12.0 * 5 / 9, drop, 1);
        Assert.Equal(d.BenchAmbientC - 14.0 * 5 / 9, d.BenchFloorC, 1);                              // bottoms out 2 F lower still
    }
}
