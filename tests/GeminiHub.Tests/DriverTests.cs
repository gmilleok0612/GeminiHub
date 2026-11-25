using System.Reflection;
using System.Runtime.Loader;
using GeminiHub.Core;
using Xunit;

namespace GeminiHub.Tests;

/// <summary>
/// Loads the real net48 COM driver DLL (ASCOM.GeminiHubAdv3.dll) into this process and drives its Switch /
/// ObservingConditions classes against the simulator. Covers ids, ranges, error mapping, connect/disconnect and
/// settings persistence. It cannot cover COM registration or the WinForms windows (those need Windows).
/// </summary>
[Collection("Driver")]
public class DriverTests
{
    private static Assembly Load()
    {
        var bin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/GeminiHub.Driver/bin"));
        var dll = new[] { "Release", "Debug" }.Select(c => Path.Combine(bin, c, "net48", "ASCOM.GeminiHubAdv3.dll"))
            .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? "missing";
        Assert.True(File.Exists(dll), "driver dll not built: " + dll);
        return Assembly.LoadFrom(dll);
    }

    private static string Name(Exception e) => (e is TargetInvocationException t ? t.InnerException! : e).GetType().Name;

    [Fact]
    public void Driver_end_to_end_against_simulator()
    {
        // Process-wide host state reads %LOCALAPPDATA% once: point it at a temp dir with a settings.ini first.
        var root = Path.Combine(Path.GetTempPath(), "ghdrv-" + Guid.NewGuid());
        var dir = Path.Combine(root, "GeminiHubAscom"); Directory.CreateDirectory(dir);
        using var sim = new SimulatedHub { BootMs = 0 };
        File.WriteAllText(Path.Combine(dir, "settings.ini"),
            $"Port={sim.Url}\nShowStatusWindow=0\nName.0=Camera USB\nLocked=0,7,99,101\nName.21=OldHeater\nHideOnClose=0\nFahrenheit=1\nDewMode1=1\n");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", root);          // Linux LocalApplicationData
        Environment.SetEnvironmentVariable("HOME", root);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", root);

        var dsDir = Path.Combine(Environment.GetEnvironmentVariable("HOME")!, ".nuget/packages");
        AssemblyLoadContext.Default.Resolving += (ctx, an) =>
            an.Name == "ASCOM.DeviceInterfaces"
                ? ctx.LoadFromAssemblyPath(Directory.GetFiles(
                    Path.Combine(Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
                        "ascom.deviceinterfaces", "7.1.2", "lib", "netstandard2.0"), "ASCOM.DeviceInterfaces.dll")[0])
                : null;

        var asm = Load();
        // Settings dir resolved via SpecialFolder.LocalApplicationData; confirm it landed in our temp root.
        dynamic sw = Activator.CreateInstance(asm.GetType("ASCOM.GeminiHubAdv3.Switch")!)!;
        dynamic oc = Activator.CreateInstance(asm.GetType("ASCOM.GeminiHubAdv3.ObservingConditions")!)!;
        var host = asm.GetType("ASCOM.GeminiHubAdv3.DriverHost")!;
        const BindingFlags SF = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        dynamic settings = host.GetProperty("Settings", SF)!.GetValue(null)!;   // the driver embeds its own copy of Core: no casts
        if ((string)settings.Port != sim.Url) { Assert.Fail("could not redirect LocalApplicationData on this OS: " + (string)settings.Port); }

        Assert.Equal(22, (int)sw.MaxSwitch);
        Assert.Equal("Camera USB", (string)sw.GetSwitchName((short)0));
        Assert.Equal("USB B", (string)sw.GetSwitchName((short)1));
        Assert.Equal(2, (int)sw.InterfaceVersion);
        Assert.False((bool)sw.Connected);

        // Not connected -> NotConnectedException, bad id -> InvalidValueException
        var ex = Record.Exception(() => { var x = sw.GetSwitchValue((short)0); }); Assert.Equal("NotConnectedException", Name(ex!));
        ex = Record.Exception(() => { var x = sw.GetSwitchName((short)99); }); Assert.Equal("InvalidValueException", Name(ex!));

        sw.Connected = true; oc.Connected = true;
        Assert.True((bool)sw.Connected);
        Assert.Equal(1.0, (double)sw.GetSwitchValue((short)0));   // simulator starts with everything on
        sw.SetSwitch((short)0, false);
        Assert.False((bool)sw.GetSwitch((short)0));
        Assert.False(sim.Usb[0]);
        sw.SetSwitchValue((short)7, 0.0);                      // DC2 off
        Assert.False(sim.Dc[1]);
        Assert.Equal(0.0, (double)sw.GetSwitchValue((short)7));

        ex = Record.Exception(() => { sw.SetSwitch((short)6, false); }); Assert.Equal("MethodNotImplementedException", Name(ex!));  // DC1 read-only
        ex = Record.Exception(() => { sw.SetSwitchValue((short)11, 150.0); }); Assert.Equal("InvalidValueException", Name(ex!));

        // DEW6 was configured Manual via the INI: percent works, mode reads back 1
        Assert.Equal(0.0, (double)sw.GetSwitchValue((short)13));   // INI says Manual -> Auto switch is OFF
        Assert.Equal(1.0, (double)sw.MaxSwitchValue((short)13));   // plain on/off switch
        Assert.Equal("DEW6 Auto", (string)sw.GetSwitchName((short)13));
        sw.SetSwitchValue((short)13, 1.0);                          // Auto ON
        Assert.Equal(1.0, (double)sw.GetSwitchValue((short)13));
        ex = Record.Exception(() => { sw.SetSwitchValue((short)11, 10.0); });
        Assert.NotNull(ex); Assert.Contains("Auto", ex!.Message.Length > 0 ? ex.Message : Name(ex));
        sw.SetSwitchValue((short)13, 0.0);                          // Auto OFF = back to Manual
        Assert.Equal(0.0, (double)sw.GetSwitchValue((short)13));
        sw.SetSwitchValue((short)11, 40.0);
        Assert.Equal(40.0, (double)sw.GetSwitchValue((short)11));

        // DEW6 as a plain on/off switch (ids 20/21)
        Assert.Equal("DEW6 Switch", (string)sw.GetSwitchName((short)20));
        sw.SetSwitchValue((short)20, 1.0);
        Assert.Equal(2, sim.DewMode[0]); Assert.True(sim.DewAutoOn[0]);
        Assert.Equal(1.0, (double)sw.GetSwitchValue((short)20)); Assert.Equal(0.0, (double)sw.GetSwitchValue((short)13));
        sw.SetSwitchValue((short)20, 0.0);
        Assert.False(sim.DewAutoOn[0]); Assert.Equal(2, sim.DewMode[0]); Assert.Equal(0.0, (double)sw.GetSwitchValue((short)20));
        sw.SetSwitchValue((short)13, 0.0);                          // Auto OFF leaves a Switch port alone
        Assert.Equal(2, sim.DewMode[0]);
        sw.SetSwitchValue((short)11, 25.0);                         // a power setting means heater use (Manual) again
        Assert.Equal(1, sim.DewMode[0]); Assert.Equal(25, sim.DewManual[0]);
        sw.SetSwitchValue((short)20, 1.0); sw.SetSwitchValue((short)13, 1.0);   // Auto ON leaves Switch mode
        Assert.Equal(0, sim.DewMode[0]); Assert.Equal(0.0, (double)sw.GetSwitchValue((short)20));
        sw.SetSwitchValue((short)13, 0.0); sw.SetSwitchValue((short)11, 40.0);

        Assert.True((double)sw.GetSwitchValue((short)15) > 5);         // volts
        // Fahrenheit=1 in the INI: temperature switches report degF, ObservingConditions stays degC
        Assert.Equal("Lens Temp(F)", (string)sw.GetSwitchName((short)18));
        Assert.Equal(Math.Round(11.0 * 1.8 + 32, 1), (double)sw.GetSwitchValue((short)18));
        Assert.Equal((11.0 - sim.DewPointC) * 1.8, (double)sw.GetSwitchValue((short)19), 1);
        Assert.Equal(-58.0, (double)sw.MinSwitchValue((short)18), 1);
        Assert.Equal(12.0, (double)oc.Temperature, 1);
        Assert.True((double)oc.Humidity > 0);
        Assert.Equal("PropertyNotImplementedException", Name(Record.Exception(() => { var x = oc.Pressure; })!));

        // Missing temperature probes must not make any read throw (NINA reads every switch on connect)
        sim.Ds = false; sim.Aht = false;
        ServiceFixture.Until(() => { try { return (double)sw.GetSwitchValue((short)18) < -50; } catch { return false; } }).GetAwaiter().GetResult();
        Assert.Equal(-58.0, (double)sw.GetSwitchValue((short)18), 1);    // degF minimum, no exception
        Assert.Equal(-90.0, (double)sw.GetSwitchValue((short)19), 1);
        Assert.Equal(12.4, (double)sw.GetSwitchValue((short)15), 1);     // electrical readings unaffected
        sim.Ds = true; sim.Aht = true;

        // Disconnect one client keeps the port for the other; last one closes it
        sw.Connected = false;
        dynamic hub = host.GetProperty("Hub", SF)!.GetValue(null)!;
        Assert.True((bool)hub.Running);
        oc.Connected = false;
        Assert.False((bool)hub.Running);

        // Renaming persists to the INI
        sw.SetSwitchName((short)2, "Mount");
        Assert.Contains("DewManual1=40", File.ReadAllText(Path.Combine(dir, "settings.ini")));
        Assert.Contains("Name.2=Mount", File.ReadAllText(Path.Combine(dir, "settings.ini")));

        Assert.False((bool)settings.HideOnClose);   // tray option read from the INI
        // Locks load from the INI (out-of-range ids dropped) and save back
        Assert.True((bool)settings.Locked.Contains(0)); Assert.True((bool)settings.Locked.Contains(7)); Assert.Equal(3, (int)settings.Locked.Count);   // 99 dropped, heater lock 101 kept
        settings.Locked.Add(3);
        sw.SetSwitchName((short)2, "Mount");   // any save
        Assert.Contains("Locked=0,3,7,101", File.ReadAllText(Path.Combine(dir, "settings.ini")));

        // Heater rename (key 20/21 in the shared name list) flows into the DEW switch names unless a switch has its own name
        settings.Names[100] = "Scope";
        Assert.Equal("Scope Auto", (string)sw.GetSwitchName((short)13));
        Assert.Equal("Scope Power %", (string)sw.GetSwitchName((short)11));
        Assert.Equal("OldHeater Power %", (string)sw.GetSwitchName((short)12));   // old heater name at key 21 migrated to 101
        sw.SetSwitchName((short)11, "Own");
        Assert.Equal("Own", (string)sw.GetSwitchName((short)11));
        sw.SetSwitchName((short)11, "");
        Assert.Equal("Scope Power %", (string)sw.GetSwitchName((short)11));
        Assert.Contains("Name.100=Scope", File.ReadAllText(Path.Combine(dir, "settings.ini")));
        // USB/DC rename shares the same list and a blank resets it
        sw.SetSwitchName((short)7, "Focuser");
        Assert.Equal("Focuser", (string)sw.GetSwitchName((short)7));
        sw.SetSwitchName((short)7, " ");
        Assert.Equal("DC2", (string)sw.GetSwitchName((short)7));

        try { Directory.Delete(root, true); } catch { }
    }
}
