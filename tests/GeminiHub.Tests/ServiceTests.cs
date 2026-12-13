using GeminiHub.Core;
using GeminiHub.Server;
using Xunit;

namespace GeminiHub.Tests;

public sealed class ServiceFixture : IDisposable
{
    public SimulatedHub Sim;
    public HubService Hub;
    public SettingsStore Store;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ghtest-" + Guid.NewGuid());

    public ServiceFixture(Action<HubSettings>? cfg = null, Action<SimulatedHub>? sim = null)
    {
        Sim = new SimulatedHub(); sim?.Invoke(Sim);
        Store = new SettingsStore(_dir);
        Store.Current.Port = Sim.Url;
        cfg?.Invoke(Store.Current);
        Hub = new HubService(Store);
        Hub.Acquire();
        Assert.True(Hub.WaitForLinkAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
    }

    public static async Task Until(Func<bool> c, int ms = 10000)
    {
        var end = Environment.TickCount64 + ms;
        while (!c() && Environment.TickCount64 < end) await Task.Delay(50);
        Assert.True(c(), "condition not met in time");
    }

    public void Dispose() { Hub.Dispose(); Sim.Dispose(); try { Directory.Delete(_dir, true); } catch { } }
}

public class HubServiceTests
{
    [Fact]
    public void Configured_manual_mode_is_applied_on_connect()
    {
        using var f = new ServiceFixture(c => c.DewModes = new[] { 1, 2 });
        ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewMode[1] == 2).GetAwaiter().GetResult();
    }

    [Fact]
    public void Manual_dew_value_is_confirmed_and_read_back()
    {
        using var f = new ServiceFixture(c => c.DewModes = new[] { 1, 0 });
        ServiceFixture.Until(() => f.Sim.DewMode[0] == 1).GetAwaiter().GetResult();
        f.Hub.SetDewValue(1, 63);
        Assert.Equal(63, f.Sim.DewManual[0]);
        Assert.Equal(63, f.Hub.GetDewValue(1, f.Hub.Status!));
    }

    [Fact]
    public void Returning_to_manual_restores_the_last_chosen_percent()
    {
        using var f = new ServiceFixture(c => c.DewModes = new[] { 1, 0 });
        ServiceFixture.Until(() => f.Sim.DewMode[0] == 1).GetAwaiter().GetResult();
        f.Hub.SetDewValue(1, 60);
        f.Hub.SetDewMode(1, DewMode.Auto);
        f.Sim.DewManual[0] = 0;                       // the hub forgot its Manual power while in Auto
        f.Hub.SetDewMode(1, DewMode.Manual);
        ServiceFixture.Until(() => f.Sim.DewManual[0] == 60).GetAwaiter().GetResult();
        ServiceFixture.Until(() => (int)f.Hub.Status!.DewOutputPct[0] == 60).GetAwaiter().GetResult();
    }

    [Fact]
    public void Throws_when_hub_never_confirms_output()
    {
        using var f = new ServiceFixture(sim: s => s.DropNextCommands = 10);
        Assert.Throws<HubException>(() => f.Hub.SetChannel(9, false));
    }

    [Fact]
    public async Task Outputs_are_restored_after_hub_reset()
    {
        using var f = new ServiceFixture();
        f.Sim.ResetOnConnect = true;
        f.Hub.SetChannel(8, false);                 // USB C off
        f.Hub.SetChannel(3, false);                 // DC3 off
        Assert.False(f.Sim.Usb[2]);
        f.Sim.KillConnections();                    // link drops, reconnect "resets" the hub to all-on
        await ServiceFixture.Until(() => !f.Sim.Usb[2] && !f.Sim.Dc[2], 20000);
        Assert.True(f.Sim.Usb[0]);                  // untouched outputs stay at their reset state
    }

    [Fact]
    public async Task Restore_can_be_disabled()
    {
        using var f = new ServiceFixture(c => c.RestoreOnReconnect = false);
        f.Sim.ResetOnConnect = true;
        f.Hub.SetChannel(8, false);
        f.Sim.KillConnections();
        await Task.Delay(500);
        Assert.True(await f.Hub.WaitForLinkAsync(TimeSpan.FromSeconds(15)));
        await Task.Delay(1500);
        Assert.True(f.Sim.Usb[2]);                  // stays at hub's reset default
    }

    [Fact]
    public async Task Dew_port_works_as_a_plain_switch()
    {
        using var f = new ServiceFixture();
        await ServiceFixture.Until(() => f.Sim.DewMode[1] == 0);
        f.Hub.SetDewSwitch(2, true);
        Assert.Equal(2, f.Sim.DewMode[1]); Assert.True(f.Sim.DewAutoOn[1]);
        Assert.True(f.Hub.DewSwitchOn(2, f.Hub.Status!));
        f.Hub.SetDewSwitch(2, false);
        Assert.False(f.Sim.DewAutoOn[1]); Assert.Equal(2, f.Sim.DewMode[1]);
        Assert.False(f.Hub.DewSwitchOn(2, f.Hub.Status!));
    }

    [Fact]
    public async Task Sensor_loss_falls_back_to_manual_then_recovers_to_auto()
    {
        using var f = new ServiceFixture(c => { c.DewFallbackDelaySec = 2; c.DewFallbackPercent = 35; });
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 0);
        f.Sim.Ds = false;
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 1 && f.Sim.DewManual[0] == 35, 12000);
        Assert.True(f.Hub.DewFallbackActive(1));
        f.Sim.Ds = true;
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 0 && !f.Hub.DewFallbackActive(1), 15000);
    }

    [Fact]
    public async Task Brief_sensor_glitch_does_not_trigger_fallback()
    {
        using var f = new ServiceFixture(c => c.DewFallbackDelaySec = 5);
        await Task.Delay(1200);
        f.Sim.Aht = false;
        await Task.Delay(2000);
        f.Sim.Aht = true;
        await Task.Delay(3500);
        Assert.Equal(0, f.Sim.DewMode[0]);
        Assert.False(f.Hub.DewFallbackActive(1));
    }

    [Fact]
    public async Task Auto_mode_is_repaired_if_hub_drifts_out_of_it()
    {
        using var f = new ServiceFixture();
        await Task.Delay(1500);
        f.Sim.DewMode[0] = 1;       // something else switched the hub to manual
        await ServiceFixture.Until(() => f.Sim.DewMode[0] == 0, 15000);
    }

    [Fact]
    public async Task Fallback_disabled_leaves_hub_alone()
    {
        using var f = new ServiceFixture(c => { c.DewSensorFallback = false; c.DewFallbackDelaySec = 1; });
        f.Sim.Ds = false;
        await Task.Delay(4000);
        Assert.Equal(0, f.Sim.DewMode[0]);
    }
}

public class PortReleaseTests
{
    private sealed class Spy : ITransport
    {
        public static int Opened, Closed;
        private readonly ITransport _in;
        public Spy(ITransport inner) { _in = inner; Interlocked.Increment(ref Opened); }
        public void Write(byte[] d) => _in.Write(d);
        public int Read(byte[] b) => _in.Read(b);
        public void Dispose() { Interlocked.Increment(ref Closed); _in.Dispose(); }
    }

    private static void Run(Action<HubService> end)
    {
        Spy.Opened = 0; Spy.Closed = 0;
        using var sim = new SimulatedHub();
        var dir = Path.Combine(Path.GetTempPath(), "ghtest-" + Guid.NewGuid());
        var store = new SettingsStore(dir);
        store.Current.Port = sim.Url; store.Current.HoldPortOpen = false;
        var hub = new HubService(store, null, (p, d, r) => new Spy(TransportFactory.Open(p, d, r)));
        hub.Acquire();
        Assert.True(hub.WaitForLinkAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
        end(hub);
        Assert.Equal(Spy.Opened, Spy.Closed);
        Assert.True(Spy.Closed >= 1);
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact] public void Last_release_closes_the_port() => Run(h => h.Release());
    [Fact] public void Dispose_closes_the_port_even_with_a_client_still_connected() => Run(h => h.Dispose());
}

public class CsvLoggerTests
{
    private static HubStatus St(double lens, double amb, double dew) => new HubStatus
    {
        LensTempC = lens, AmbientTempC = amb, HumidityPct = 55, DewPointC = dew,
        DewEnabled = new[] { 42.0, 0 }, DewOutputPct = new[] { 0.0, 30 }, Volts = 12.1, Amps = 1.2, Watts = 14.5,
        Raw = "*Gtest\"quote"
    };

    private static (CsvLogger log, SettingsStore store, string dir) Make(Action<HubSettings>? cfg = null)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ghcsv-" + Guid.NewGuid());
        var store = new SettingsStore(dir);
        cfg?.Invoke(store.Current);
        return (new CsvLogger(store), store, dir);
    }

    [Fact]
    public void Off_by_default_writes_nothing()
    {
        var (log, _, dir) = Make();
        log.OnStatus(St(10, 12, 8));
        Assert.Null(log.CurrentFile);
        Assert.False(Directory.Exists(Path.Combine(dir, "logs")));
    }

    [Fact]
    public void Writes_header_and_rows_with_derived_columns_and_throttles()
    {
        var (log, _, dir) = Make(c => { c.LogCsv = true; c.LogCsvSeconds = 60; });
        log.OnStatus(St(10.5, 12.0, 8.0));
        log.OnStatus(St(10.6, 12.0, 8.0));   // inside the interval: skipped
        var lines = File.ReadAllLines(log.CurrentFile!);
        Assert.Equal(CsvLogger.Header, lines[0]);
        Assert.Equal(2, lines.Length);
        var cols = lines[1].Split(',');
        Assert.Equal("10.50", cols[2]); Assert.Equal("12.00", cols[3]); Assert.Equal("8.00", cols[5]);
        Assert.Equal("2.50", cols[6]);      // lens - dew point
        Assert.Equal("-1.50", cols[7]);     // lens - ambient
        Assert.Equal("42", cols[9]); Assert.Equal("30", cols[13]);
        Assert.EndsWith("\"*Gtest\"\"quote\"", lines[1]);
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void Missing_sensor_gives_empty_cells_and_new_session_new_file()
    {
        var (log, _, dir) = Make(c => { c.LogCsv = true; c.LogCsvSeconds = 1; });
        log.OnStatus(St(double.NaN, 12, double.NaN));
        var f1 = log.CurrentFile!;
        var cols = File.ReadAllLines(f1)[1].Split(',');
        Assert.Equal("", cols[2]); Assert.Equal("", cols[6]); Assert.Equal("", cols[7]);
        log.EndSession();
        Thread.Sleep(1100);   // file names carry seconds
        log.OnStatus(St(10, 12, 8));
        Assert.NotEqual(f1, log.CurrentFile);
        try { Directory.Delete(dir, true); } catch { }
    }
}

public class CsvLoggerIntegrationTests
{
    [Fact]
    public void Connected_hub_writes_a_csv_file_with_live_readings()
    {
        using var f = new ServiceFixture(c => { c.LogCsv = true; c.LogCsvSeconds = 1; });
        var logs = Path.Combine(f.Store.Dir, "logs");
        ServiceFixture.Until(() => Directory.Exists(logs) && Directory.GetFiles(logs, "hub-data-*.csv").Length == 1
            && File.ReadAllLines(Directory.GetFiles(logs, "hub-data-*.csv")[0]).Length >= 2, 15000).GetAwaiter().GetResult();
        var lines = File.ReadAllLines(Directory.GetFiles(logs, "hub-data-*.csv")[0]);
        Assert.StartsWith(CsvLogger.Header.Substring(0, CsvLogger.Header.Length - ",RawFrame".Length), lines[0]);
        Assert.EndsWith(",RawFrame", lines[0]);
        Assert.Contains("Pid1Mode", lines[0]);
        Assert.True(lines[1].Split(',').Length >= CsvLogger.Header.Split(',').Length + 12, "row has all columns");
    }
}
