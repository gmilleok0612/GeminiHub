using System.Globalization;
using GeminiHub.Core;
using Xunit;

namespace GeminiHub.Tests;

public class ParserTests
{
    [Fact]
    public void Parses_simulator_frame_roundtrip()
    {
        using var sim = new SimulatedHub { };
        sim.Usb[2] = false; sim.Dc[3] = false; sim.DewManual[1] = 37; sim.AmbientC = -4.5; sim.Humidity = 81.2;
        Assert.True(HubProtocol.TryParseStatus(sim.StatusFrame().TrimEnd('#'), out var s));
        Assert.False(s.Usb[2]); Assert.True(s.Usb[0]);
        Assert.False(s.Dc[2]);              // DC4 is index 2 of DC2..DC5
        Assert.Equal(37, s.DewOutputPct[1]);
        Assert.Equal(-4.5, s.AmbientTempC);
        Assert.Equal(81.2, s.HumidityPct);
        Assert.Equal(12.4, s.Volts, 2);
        Assert.True(s.AhtPresent && s.DsPresent);
    }

    [Fact]
    public void Parsing_ignores_machine_culture()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");   // decimal comma
            using var sim = new SimulatedHub();
            Assert.True(HubProtocol.TryParseStatus(sim.StatusFrame().TrimEnd('#'), out var s));
            Assert.Equal(12.0, s.AmbientTempC);
            Assert.Equal(12.4, s.Volts, 2);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void Absent_sensors_give_NaN()
    {
        using var sim = new SimulatedHub { Aht = false, Ds = false };
        Assert.True(HubProtocol.TryParseStatus(sim.StatusFrame().TrimEnd('#'), out var s));
        Assert.True(double.IsNaN(s.AmbientTempC) && double.IsNaN(s.LensTempC) && double.IsNaN(s.DewPointC));
    }

    [Theory]
    [InlineData("")] [InlineData("*G")] [InlineData("*H1234")] [InlineData("*G1111D11U1A1T")]
    public void Rejects_malformed(string f) => Assert.False(HubProtocol.TryParseStatus(f, out _));

    [Fact]
    public void Normalize_resyncs_on_garbage()
    {
        Assert.Equal("*V308", HubProtocol.NormalizeFrame("\r\n\u0001xx*V308\r\n"));
        Assert.Null(HubProtocol.NormalizeFrame("no star here"));
    }

    [Theory]
    [InlineData(1, true, ">O1#")] [InlineData(11, false, ">C11#")]
    public void Channel_commands(int ch, bool on, string exp) => Assert.Equal(exp, HubProtocol.Channel(ch, on));

    [Fact]
    public void Dew_commands_match_stock_driver()
    {
        Assert.Equal(">M10#", HubProtocol.SetDewMode(1, DewMode.Auto));
        Assert.Equal(">M21#", HubProtocol.SetDewMode(2, DewMode.Manual));
        Assert.Equal(">M12#", HubProtocol.SetDewMode(1, DewMode.Switch));
        Assert.Equal(">X55#", HubProtocol.SetDewManual(1, 55));
        Assert.Equal(">Y100#", HubProtocol.SetDewManual(2, 250));
        Assert.Equal(">Z11#", HubProtocol.SetDewEnable(1, true));
        Assert.Equal(">Z20#", HubProtocol.SetDewEnable(2, false));
    }
}

public class ConnectionTests
{
    private static HubConnection Make(SimulatedHub sim, int linkTimeout = 10000) =>
        new(new HubOptions { Port = sim.Url, BootDelayMs = 0, LinkTimeoutMs = linkTimeout, StatusIdleMs = 500, ConfirmMs = 800 },
            NullHubLog.Instance);

    [Fact]
    public async Task Connects_identifies_and_reads_status()
    {
        using var sim = new SimulatedHub();
        using var c = Make(sim); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        Assert.Equal(308, c.Firmware);
        Assert.Equal(HubProtocol.IdentReply, c.Ident);
        Assert.NotNull(c.Latest);
    }

    [Fact]
    public async Task Old_firmware_never_gets_deadman_commands()
    {
        using var sim = new SimulatedHub();           // reports 308
        using var c = new HubConnection(new HubOptions { Port = sim.Url, BootDelayMs = 0, StatusIdleMs = 500, DeadManSec = 30 }, NullHubLog.Instance);
        c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        await Task.Delay(1500);
        lock (sim) Assert.DoesNotContain(sim.Log, l => l.StartsWith(">T") || l.StartsWith(">K"));
    }

    [Fact]
    public async Task Firmware_310_arms_deadman_sends_keepalives_and_disarms_on_stop()
    {
        using var sim = new SimulatedHub { Firmware = 310 };
        var c = new HubConnection(new HubOptions { Port = sim.Url, BootDelayMs = 0, StatusIdleMs = 500, DeadManSec = 30 }, NullHubLog.Instance);
        c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        await Task.Delay(9000);                       // keepalive every 30/4 = 7.5 s
        lock (sim) { Assert.Contains(">T30#", sim.Log); Assert.Contains(">K#", sim.Log); }
        c.Stop();
        await Task.Delay(300);
        lock (sim) Assert.Equal(">T0#", sim.Log.Last(l => l.StartsWith(">T")));
    }

    [Fact]
    public async Task Confirmed_write_changes_hub_state()
    {
        using var sim = new SimulatedHub();
        using var c = Make(sim); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        var st = await c.SendConfirmedAsync(HubProtocol.Channel(7, false), s => !s.Usb[1]);
        Assert.NotNull(st);
        Assert.False(sim.Usb[1]);
    }

    [Fact]
    public async Task Resends_once_when_hub_drops_a_command()
    {
        using var sim = new SimulatedHub { DropNextCommands = 1 };
        using var c = Make(sim); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        Assert.NotNull(await c.SendConfirmedAsync(HubProtocol.Channel(2, false), s => !s.Dc[0]));
        Assert.False(sim.Dc[1]);
    }

    [Fact]
    public async Task Reports_failure_when_hub_never_confirms()
    {
        using var sim = new SimulatedHub { DropNextCommands = 5 };
        using var c = Make(sim); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        Assert.Null(await c.SendConfirmedAsync(HubProtocol.Channel(2, false), s => !s.Dc[0]));
    }

    [Fact]
    public async Task Polls_when_hub_does_not_push()
    {
        using var sim = new SimulatedHub { PushIntervalMs = 0 };
        using var c = Make(sim); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        var first = c.Latest!.ReceivedUtc;
        await Task.Delay(1800);
        Assert.True(c.Latest!.ReceivedUtc > first);
    }

    [Fact]
    public async Task Reconnects_after_dropped_connection()
    {
        using var sim = new SimulatedHub();
        using var c = Make(sim); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        sim.KillConnections();
        await Task.Delay(300);
        Assert.False(c.LinkUp);
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task Detects_silent_hub_and_recovers()
    {
        using var sim = new SimulatedHub();
        using var c = Make(sim, linkTimeout: 1500); c.Start();
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(8)));
        sim.Silent = true;
        await Task.Delay(2600);
        Assert.False(c.LinkUp);
        sim.Silent = false;
        Assert.True(await c.WaitForLinkAsync(TimeSpan.FromSeconds(12)));
    }

    // Real frame captured from a hub (fw 3.0.9) with a missing-sensor variants: the value text may contain label letters.
    [Theory]
    [InlineData("*G0000D100000U1A1T1A0M1B0M0C0C 23.75S 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, true)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C -127.00S 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C nanS 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C NANS 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C OVFS 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C ERRS 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C --S 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    [InlineData("*G0000D100000U1A0T1A0M1B0M0C0C S 24.23T 67.00H 17.71D12.3V 0.06C  0.76P", true, false)]
    public void Status_frame_survives_a_missing_lens_sensor(string frame, bool parses, bool dsPresent)
    {
        Assert.Equal(parses, HubProtocol.TryParseStatus(frame, out var s));
        Assert.Equal(dsPresent, s.DsPresent);
        Assert.Equal(12.3, s.Volts, 3);
        Assert.Equal(0.76, s.Watts, 3);
        Assert.True(s.AhtPresent);
        Assert.Equal(24.23, s.AmbientTempC, 3);
        Assert.Equal(17.71, s.DewPointC, 3);
        if (!dsPresent) Assert.True(double.IsNaN(s.LensTempC));
        else Assert.Equal(23.75, s.LensTempC, 3);
        Assert.Equal(new[] { true, false, false, false, false, false }, s.Usb);
        Assert.Equal(new[] { false, false, false, false }, s.Dc);
        Assert.Equal(new[] { 0, 0 }, s.DewModeFlag);
        Assert.Equal(new[] { 1.0, 1.0 }, s.DewEnabled);
    }

    [Fact]
    public void Status_frame_with_both_sensors_missing_still_parses()
    {
        Assert.True(HubProtocol.TryParseStatus("*G0000D100000U0A0T1A0M1B0M0C0C NANS NANT NANH NAND12.3V 0.06C  0.76P", out var s));
        Assert.False(s.AhtPresent); Assert.False(s.DsPresent);
        Assert.Equal(12.3, s.Volts, 3);
    }
}
