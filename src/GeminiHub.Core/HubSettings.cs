namespace GeminiHub.Core;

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
