namespace GeminiHub.Core;

/// <summary>Saved DewSmart setup for one set of equipment (tube, strap, probe position): the numbers to load and the power DewSmart had learned.</summary>
public sealed class DewProfile
{
    public string Name { get; set; } = "";
    public double Target { get; set; } = 2.5;
    public int Ref { get; set; }
    public int MaxPct { get; set; } = 80;
    public double CeilAboveAmbC { get; set; } = 5.5;
    public double CeilAbsC { get; set; }
    public double Baseline { get; set; }
    /// <summary>Learning is switched off while this profile is active: its learned power never changes unless the user unfreezes it.</summary>
    public bool Frozen { get; set; }
}

public sealed class HubSettings
{
    /// <summary>Serial port of the hub, e.g. COM5 (or tcp://host:port for the simulator / a serial server).</summary>
    public string Port { get; set; } = "";
    /// <summary>Try every COM port with the identify command at connect (the vendor driver's "AutoSearch").</summary>
    public bool AutoSearch { get; set; }
    public bool Dtr { get; set; } = true;
    public bool Rts { get; set; } = true;
    /// <summary>Keep the serial port open while no client is connected.</summary>
    public bool HoldPortOpen { get; set; } = true;
    /// <summary>After the link drops and returns (hub reset), re-send outputs a client had switched.</summary>
    public bool RestoreOnReconnect { get; set; } = true;
    /// <summary>Lens-minus-dew-point margin (deg C) below which the gauge warns (DEW RISK, flashing) instead of just CAUTION, and DewSmart applies full power.</summary>
    public double DewWarnMarginC { get; set; } = 1.0 / 1.8;
    public bool DewSensorFallback { get; set; } = true;
    public int DewFallbackDelaySec { get; set; } = 20;
    /// <summary>Percent to use on sensor-loss fallback; -1 keeps the hub's stored manual value.</summary>
    public int DewFallbackPercent { get; set; } = -1;
    /// <summary>Desired mode per heater: 0 Auto, 1 Manual, 2 Switch.</summary>
    public int[] DewModes { get; set; } = { 0, 0 };
    /// <summary>Last Manual percent per heater (0-100), or -1 = never set (keep the hub's stored value).</summary>
    public int[] DewManual { get; set; } = { -1, -1 };
    /// <summary>Show temperatures in Fahrenheit in the UI. ASCOM values are always Celsius.</summary>
    public bool Fahrenheit { get; set; }
    /// <summary>Native driver: show the small live status window while connected.</summary>
    public bool ShowStatusWindow { get; set; } = true;
    /// <summary>Native driver: keep the live status window above other windows.</summary>
    public bool AlwaysOnTop { get; set; }
    /// <summary>The X on the live window hides it to the notification-area icon instead of closing it.</summary>
    public bool HideOnClose { get; set; } = true;
    /// <summary>Standalone app only: X hides to the tray instead of exiting. Off by default so closing the app frees the COM port.</summary>
    public bool AppHideOnClose { get; set; } = false;
    /// <summary>Sound an audible alarm (repeating) while the Dew Margin gauge reads DEW RISK. The gauge flashes red regardless.</summary>
    public bool DewRiskSound { get; set; } = true;
    /// <summary>Show the air / dew point / lens / humidity graph at the bottom of the ENVIRONMENT box.</summary>
    public bool ShowEnvGraph { get; set; }
    /// <summary>Bit mask of graph lines the user switched off by clicking their label (bit 0 air, 1 dew point, 2 lens, 3 humidity, 4 heater 1 %, 5 heater 2 %).</summary>
    public int EnvGraphHidden { get; set; }
    /// <summary>Minutes of history the graph shows (10 .. 720); the + and - buttons step through the allowed values.</summary>
    public int EnvGraphSpanMin { get; set; } = 60;
    /// <summary>Red display mode (night vision): the whole dashboard is shown in dim red only.</summary>
    public bool RedMode { get; set; }
    /// <summary>Output keys (0-5 USB A-F, 6-10 DC1-DC5) that the windows will not switch (protection against accidental clicks).</summary>
    public HashSet<int> Locked { get; set; } = new();
    /// <summary>Standalone app: last window position (int.MinValue = not saved yet).</summary>
    public int WindowX { get; set; } = int.MinValue;
    public int WindowY { get; set; } = int.MinValue;
    public bool Trace { get; set; }
    /// <summary>Write the hub readings (ambient, dew point, lens temperature, heaters) to a CSV file in the logs folder.</summary>
    public bool LogCsv { get; set; }
    /// <summary>Seconds between CSV lines (1-3600).</summary>
    public int LogCsvSeconds { get; set; } = 10;
    public Dictionary<int, string> Names { get; set; } = new();

    // DewSmart (software dew-margin controller; see DewPid)
    /// <summary>Per heater: 0 Off, 1 Monitor only (computes, never commands the heater), 2 Active (drives the heater in hub Manual mode).</summary>
    /// <summary>Effective DewSmart state: 0 Off, 1 Monitor, 2 Active. Follows DewAutoEngine while the heater is in AUTO; Manual or Switch turn Active off.</summary>
    public int[] DewSmartMode { get; set; } = { 0, 0 };
    /// <summary>Per heater: what the AUTO badge means. 0 = the hub firmware's own Auto, 1 = hub Auto with DewSmart only monitoring (logs), 2 = DewSmart drives the heater.</summary>
    public int[] DewAutoEngine { get; set; } = { 0, 0 };
    /// <summary>Wanted lens margin in degC above the dew point or the air temperature (see DewSmartRef).</summary>
    public double[] DewSmartTarget { get; set; } = { 2.5, 2.5 };
    /// <summary>Hard output cap in percent.</summary>
    public int[] DewSmartMaxPct { get; set; } = { 80, 80 };
    /// <summary>Learned "usual power" in percent (persisted so the next session starts from it).</summary>
    /// <summary>Per heater: what DewSmartTarget is measured above: 0 = the dew point, 1 = the air temperature.</summary>
    public int[] DewSmartRef { get; set; } = { 0, 0 };
    /// <summary>Per heater: if the lens gets this many degC above the air temperature DewSmart cuts the heater to 0 % until it
    /// cools about 1 degC (0 = off). Default about 10 F.</summary>
    public double[] DewSmartCeilAboveAmbC { get; set; } = { 5.5, 5.5 };
    /// <summary>Per heater: absolute lens temperature (degC) at which DewSmart cuts the heater to 0 % until the lens is 1 C lower. 0 = off.</summary>
    public double[] DewSmartCeilAbsC { get; set; } = { 0, 0 };
    public double[] DewSmartBaseline { get; set; } = { 0, 0 };
    /// <summary>Per heater: a newly learned power waiting for the user's confirmation (-1 = none). It is never used as the saved value until confirmed.</summary>
    public double[] DewSmartPending { get; set; } = { -1, -1 };
    /// <summary>Saved equipment profiles (see DewProfile) and, per heater, the name of the one in use ("" = none). The learned power of the active profile is kept up to date automatically.</summary>
    public System.Collections.Generic.List<DewProfile> DewProfiles { get; set; } = new System.Collections.Generic.List<DewProfile>();
    public string[] DewProfileActive { get; set; } = { "", "" };
    public double DewSmartKp { get; set; } = 30.0;
    public double DewSmartTiSec { get; set; } = 300.0;
    public double DewSmartTdSec { get; set; } = 0.0;
    /// <summary>Seconds between controller updates.</summary>
    public int DewSmartIntervalSec { get; set; } = 30;
    /// <summary>No fresh hub status for this long: Active heaters go back to hub Auto.</summary>
    public int DewSmartStaleSec { get; set; } = 60;

    // Bench simulation (see BenchSim). Simulation is on while the COM port is "Simulator".
    public bool BenchSimEnabled
    {
        get => TransportFactory.IsSimulator(Port);   // simulation = the COM port "Simulator" is chosen
        set { if (value) Port = TransportFactory.SimulatorPort; else if (TransportFactory.IsSimulator(Port)) Port = ""; }
    }
    /// <summary>The port the link really uses (the built-in simulated hub when "Simulator" is chosen).</summary>
    public string EffectivePort => Port;
    /// <summary>Simulation only: is the humidity (AHT20) sensor "attached"? / the lens temperature sensor?</summary>
    public bool BenchHumiditySensor { get; set; } = true;
    public bool BenchLensSensor { get; set; } = true;
    /// <summary>Simulated hub Auto mode: true = the stock V309 power ladder, false = our own smooth stand-in formula.</summary>
    /// <summary>Bumped to restart the simulated night from its starting values.</summary>
    public int BenchResetCount { get; set; }
    public double BenchAmbientC { get; set; } = 10.0;
    /// <summary>Air temperature fall in degC per hour.</summary>
    public double BenchFallCPerHour { get; set; } = 1.7;
    /// <summary>The air stops falling here (degC).</summary>
    public double BenchFloorC { get; set; } = 2.2;
    public double BenchHumidity { get; set; } = 70.0;
    /// <summary>Relative humidity change in percent points per hour (negative = drier).</summary>
    public double BenchHumidityRisePerHour { get; set; } = 7.65;
    /// <summary>Simulated seconds per real second (1 = real time).</summary>
    public double BenchSpeed { get; set; } = 10.0;
    /// <summary>Clear-sky radiative cooling: degC the unheated lens sits below the air.</summary>
    public double BenchLensBelowAirC { get; set; } = 1.7;
    /// <summary>Temperature rise of the lens at 100 % strap power (steady state), degC. Rise follows power^1.6.</summary>
    public double BenchStrapRiseC { get; set; } = 4.0;
    /// <summary>The front glass is this much colder than the lens probe on the tube (sky cooling of the glass itself), degC. Default 0 = glass at probe temperature. Only used to judge protection; it does not change what the sensors read.</summary>
    public double BenchGlassBelowProbeC { get; set; } = 0.0;
    /// <summary>Time constant of the lens/strap response, minutes.</summary>
    public double BenchLagMinutes { get; set; } = 6.0;
    public double BenchDeadTimeSec { get; set; } = 30.0;
    /// <summary>Which heater (1 or 2) warms the simulated lens sensor.</summary>
    public int BenchHeater { get; set; } = 1;

    // Alpaca server only
    public int HttpPort { get; set; } = 11111;
    public bool AllowRemote { get; set; }
    public Guid SwitchUniqueId { get; set; } = Guid.NewGuid();
    public Guid ConditionsUniqueId { get; set; } = Guid.NewGuid();
}

public interface ISettingsStore
{
    HubSettings Current { get; }
    void Save();
    /// <summary>Folder for settings and logs.</summary>
    string Dir { get; }
}

public class HubException : Exception { public HubException(string m) : base(m) { } }
public sealed class HubNotConnectedException : HubException { public HubNotConnectedException(string m) : base(m) { } }
