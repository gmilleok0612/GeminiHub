using System.Reflection;
using System.Runtime.Loader;
using GeminiHub.Core;
using Xunit;

namespace GeminiHub.Tests;

/// <summary>The Chinese (Simplified) edition: same driver sources built with ZH, own ProgIds/GUIDs/data folder, Chinese text.</summary>
[Collection("Driver")]
public class ChineseDriverTests
{
    private static Assembly Load()
    {
        var bin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/GeminiHub.Driver.CN/bin"));
        var dll = new[] { "Release", "Debug" }.Select(c => Path.Combine(bin, c, "net48", "ASCOM.GeminiHubAdv3CN.dll"))
            .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? "missing";
        Assert.True(File.Exists(dll), "Chinese driver dll not built: " + dll);
        return Assembly.LoadFrom(dll);
    }

    private static string Name(Exception e) => (e is TargetInvocationException t ? t.InnerException! : e).GetType().Name;

    [Fact]
    public void Chinese_edition_has_its_own_identity_and_chinese_text()
    {
        var root = Path.Combine(Path.GetTempPath(), "ghdrvcn-" + Guid.NewGuid());
        var dir = Path.Combine(root, "GeminiHubAscomCN"); Directory.CreateDirectory(dir);
        using var sim = new SimulatedHub { BootMs = 0 };
        File.WriteAllText(Path.Combine(dir, "settings.ini"), $"Port={sim.Url}\nShowStatusWindow=0\nDewMode1=0\n");
        Environment.SetEnvironmentVariable("XDG_DATA_HOME", root);
        Environment.SetEnvironmentVariable("HOME", root);
        Environment.SetEnvironmentVariable("LOCALAPPDATA", root);
        AssemblyLoadContext.Default.Resolving += (ctx, an) =>
            an.Name == "ASCOM.DeviceInterfaces"
                ? ctx.LoadFromAssemblyPath(Directory.GetFiles(
                    Path.Combine(Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages"),
                        "ascom.deviceinterfaces", "7.1.2", "lib", "netstandard2.0"), "ASCOM.DeviceInterfaces.dll")[0])
                : null;

        var asm = Load();
        var swType = asm.GetType("ASCOM.GeminiHubAdv3.Switch")!;
        var ocType = asm.GetType("ASCOM.GeminiHubAdv3.ObservingConditions")!;

        // Distinct COM identity, so it can live next to (or instead of) the English driver.
        Assert.Equal("ASCOM.GeminiHubAdv3CN.Switch", (string)swType.GetField("ProgIdValue")!.GetRawConstantValue()!);
        Assert.Equal("ASCOM.GeminiHubAdv3CN.ObservingConditions", (string)ocType.GetField("ProgIdValue")!.GetRawConstantValue()!);
        Assert.Equal("5A1C8E32-9B47-4D6F-A0E3-7C2D91B4F650", swType.GUID.ToString().ToUpperInvariant());
        Assert.Equal("C4F7A2D9-1E63-48B5-9D0A-3B8E6F5271AC", ocType.GUID.ToString().ToUpperInvariant());
        Assert.NotEqual("8F6B2B0E-5C1D-4C9E-9A57-3E1B7A0D4C21", swType.GUID.ToString().ToUpperInvariant());

        dynamic sw = Activator.CreateInstance(swType)!;
        dynamic oc = Activator.CreateInstance(ocType)!;

        Assert.Equal(22, (int)sw.MaxSwitch);                                   // same ids as the English driver
        Assert.Equal("USB A", (string)sw.GetSwitchName((short)0));
        Assert.Equal("DEW6 功率 %", (string)sw.GetSwitchName((short)11));
        Assert.Equal("DEW6 自动", (string)sw.GetSwitchName((short)13));
        Assert.Equal("DEW6 开关", (string)sw.GetSwitchName((short)20));
        Assert.Equal("镜头温度(C)", (string)sw.GetSwitchName((short)18));
        Assert.Contains("防露加热带", (string)sw.GetSwitchDescription((short)11));
        Assert.Contains("摄氏度", (string)sw.GetSwitchDescription((short)18));
        Assert.Contains("开关", (string)sw.Name);
        Assert.Contains("环境", (string)oc.Name);
        Assert.Contains("AHT20", (string)oc.SensorDescription("Temperature"));

        var ex = Record.Exception(() => { var x = sw.GetSwitchValue((short)0); });
        Assert.Equal("NotConnectedException", Name(ex!));
        Assert.Contains("未连接", (Exception)ex is TargetInvocationException t ? t.InnerException!.Message : ex!.Message);

        sw.Connected = true; oc.Connected = true;
        Assert.True((bool)sw.Connected);
        sw.SetSwitch((short)0, false);
        Assert.False(sim.Usb[0]);

        // DEW6 is Auto in the INI: writing the power is refused with a Chinese explanation.
        ex = Record.Exception(() => { sw.SetSwitchValue((short)11, 50.0); });
        var msg = ex is TargetInvocationException t2 ? t2.InnerException!.Message : ex!.Message;
        Assert.Contains("自动", msg);

        // Fahrenheit switches the unit in the Chinese names and descriptions too.
        var host = asm.GetType("ASCOM.GeminiHubAdv3.DriverHost")!;
        dynamic settings = host.GetProperty("Settings", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!.GetValue(null)!;
        settings.Fahrenheit = true;
        Assert.Equal("镜头温度(F)", (string)sw.GetSwitchName((short)18));
        Assert.Contains("华氏度", (string)sw.GetSwitchDescription((short)18));

        sw.Connected = false; oc.Connected = false;
        Assert.True(File.Exists(Path.Combine(dir, "settings.ini")));
        Assert.False(Directory.Exists(Path.Combine(root, "GeminiHubAscom")), "must not touch the English driver's data folder");
    }
}
