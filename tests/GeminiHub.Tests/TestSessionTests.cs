using GeminiHub.Core;
using GeminiHub.TestTool;
using Xunit;

namespace GeminiHub.Tests;

public class TestSessionTests
{
    /// <summary>Whole chain against the simulated hub: connect, log, short staircase, return to Auto, CSV content.</summary>
    [Fact]
    public async Task ShortStaircaseRunsEndToEndAndLogs()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ghtest-" + Guid.NewGuid().ToString("N"));
        using var hub = new SimulatedHub { PushIntervalMs = 500, AmbientC = 10, LensC = 10.4 };
        using var s = new TestSession(dir) { PollSec = 1 };
        s.Connect(hub.Url);
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!s.LinkUp && DateTime.UtcNow < end) await Task.Delay(100);
        Assert.True(s.LinkUp);
        await Task.Delay(1500);

        // crude plant: lens follows ambient + 0.4 + 0.12 * heater % with a ~6 s time constant (real time)
        using var cts = new CancellationTokenSource();
        var plant = Task.Run(async () =>
        {
            while (!cts.IsCancellationRequested)
            {
                hub.LensC += (hub.AmbientC + 0.4 + 0.12 * hub.DewManual[0] - hub.LensC) * 0.5 / 6.0;
                await Task.Delay(500);
            }
        });

        s.AddMarker("test note");
        var cfg = new StepTestConfig
        {
            Steps = new[] { 10, 20 }, BaselineMin = 0.15, MinHoldMin = 0.3, MaxHoldMin = 0.6, SettleWindowMin = 0.2, SettleDeltaC = 0.15,
            MinCooldownMin = 0.1, MaxCooldownMin = 0.4, CooldownBandC = 0.5,
        };
        Assert.Null(s.StartTest(cfg));
        end = DateTime.UtcNow.AddSeconds(120);
        while (s.Engine!.Running && DateTime.UtcNow < end) await Task.Delay(250);
        cts.Cancel(); await plant;

        Assert.False(s.Engine.Running);
        Assert.False(s.Engine.Aborted, s.Engine.AbortReason);
        await Task.Delay(800);
        Assert.Equal(0, hub.DewMode[0]);              // back in hub Auto
        var path = s.CsvPath!;
        s.Disconnect();

        Assert.EndsWith(".txt", path);
        var lines = File.ReadAllLines(path);
        Assert.Contains(TestLog.ColumnHeader, lines);
        var data = lines.Where(l => l.Length > 0 && l[0] != '#' && l != TestLog.ColumnHeader).ToList();
        Assert.True(data.Count > 40, "rows: " + data.Count);
        Assert.Contains(lines, l => l.StartsWith("#") && l.Contains("NOTE: test note"));
        Assert.Contains(lines, l => l.StartsWith("#") && l.Contains("TEST START"));
        Assert.Contains(lines, l => l.StartsWith("#") && l.Contains("TEST COMPLETE"));
        Assert.Contains(data, l => l.Contains(" Hold2 "));
        Assert.Contains(data, l => l.Contains(" Baseline "));
        Assert.Contains(data, l => l.Contains(" AfterTest "));
        // F, whitespace-separated, 22 fields per data row; first row's lens is 10.4 C = 50.72 F
        Assert.All(data.Take(10), l => Assert.Equal(22, l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length));
        Assert.StartsWith("50.7", data[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[2]);
        Assert.True(File.Exists(Path.ChangeExtension(path, null) + "-config.txt"));
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public async Task SetAutoPutsHeaterInAutoAndEnablesIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ghtest-" + Guid.NewGuid().ToString("N"));
        using var hub = new SimulatedHub { PushIntervalMs = 500 };
        hub.DewMode[0] = 1; hub.DewAutoOn[0] = false; hub.DewMode[1] = 1;
        using var s = new TestSession(dir);
        Assert.Equal("Connect to the hub first.", s.SetAuto(1));
        s.Connect(hub.Url);
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!s.LinkUp && DateTime.UtcNow < end) await Task.Delay(100);
        await Task.Delay(1000);
        Assert.Null(await Task.Run(() => s.SetAuto(1)));
        Assert.Equal(0, hub.DewMode[0]);
        for (int w = 0; w < 50 && !hub.DewAutoOn[0]; w++) await Task.Delay(100);   // the enable command is sent without waiting for the hub
        Assert.True(hub.DewAutoOn[0]);          // it was disabled: must be enabled too
        Assert.Equal(1, hub.DewMode[1]);        // the other heater untouched
        var path = s.CsvPath!;
        s.Disconnect();
        Assert.Contains(File.ReadAllLines(path), l => l.StartsWith("#") && l.Contains("DEW6 set to Auto"));
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public async Task AbortSendsZeroThenAuto()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ghtest-" + Guid.NewGuid().ToString("N"));
        using var hub = new SimulatedHub { PushIntervalMs = 500 };
        using var s = new TestSession(dir);
        s.Connect(hub.Url);
        var end = DateTime.UtcNow.AddSeconds(15);
        while (!s.LinkUp && DateTime.UtcNow < end) await Task.Delay(100);
        await Task.Delay(1500);
        Assert.Null(s.StartTest(new StepTestConfig { Steps = new[] { 30 }, BaselineMin = 0.05, MinHoldMin = 5, MaxHoldMin = 6 }));
        await Task.Delay(500);
        Assert.Equal(1, hub.DewMode[0]);
        s.AbortTest();
        await Task.Delay(1200);
        Assert.Equal(0, hub.DewManual[0]);
        Assert.Equal(0, hub.DewMode[0]);
        s.Disconnect();
        try { Directory.Delete(dir, true); } catch { }
    }
}
