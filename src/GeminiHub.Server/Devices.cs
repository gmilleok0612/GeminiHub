using ASCOM;
using ASCOM.Common.DeviceInterfaces;
using GeminiHub.Core;

namespace GeminiHub.Server;

/// <summary>Connection handling shared by both devices; each device holds one reference on the hub link.</summary>
public abstract class HubDeviceBase : IAscomDeviceV2
{
    protected readonly HubService Hub;
    private bool _requested;
    private volatile bool _connecting;
    private Exception? _connectError;

    protected HubDeviceBase(HubService hub) => Hub = hub;

    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract short InterfaceVersion { get; }
    public string DriverInfo => "Gemini Power & Data Hubs Advanced 3 Alpaca driver (replacement for the vendor ASCOM driver)";
    public string DriverVersion => "1.0.0";
    public IList<string> SupportedActions => new List<string>();
    public abstract List<StateValue> DeviceState { get; }

    public bool Connected
    {
        get => _requested && Hub.LinkUp;
        set { if (value) ConnectCore(); else DisconnectCore(); }
    }

    public bool Connecting
    {
        get
        {
            if (!_connecting && _connectError != null)
            {
                var e = _connectError; _connectError = null; throw e;
            }
            return _connecting;
        }
    }

    public void Connect()
    {
        if (_connecting) return;
        _connecting = true;
        _connectError = null;
        Task.Run(() =>
        {
            try { ConnectCore(); }
            catch (Exception ex) { _connectError = ex; }
            finally { _connecting = false; }
        });
    }

    public void Disconnect() => DisconnectCore();

    private void ConnectCore()
    {
        if (_requested) return;
        Hub.Acquire();
        _requested = true;
        if (!Hub.WaitForLinkAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult())
        {
            var why = Hub.LastError ?? "no response";
            _requested = false;
            Hub.Release();
            throw new DriverException($"Hub not responding on {Hub.Settings.Port}: {why}");
        }
    }

    private void DisconnectCore()
    {
        if (!_requested) return;
        _requested = false;
        Hub.Release();
    }

    /// <summary>Latest status, or NotConnected if this client isn't connected or the link is down.</summary>
    protected HubStatus Require()
    {
        if (!_requested) throw new NotConnectedException("Not connected");
        return Hub.Status ?? throw new NotConnectedException("Hub link is down (reconnecting)");
    }

    public string Action(string actionName, string actionParameters) =>
        throw new ActionNotImplementedException(actionName);
    public void CommandBlind(string command, bool raw = false) => throw new MethodNotImplementedException("CommandBlind");
    public bool CommandBool(string command, bool raw = false) => throw new MethodNotImplementedException("CommandBool");
    public string CommandString(string command, bool raw = false) => throw new MethodNotImplementedException("CommandString");
    public void Dispose() { DisconnectCore(); }
}

// =====================================================================================

public sealed class SwitchDevice : HubDeviceBase, ISwitchV3
{
    private enum K { Usb, Dc1, Dc, Dew, DewMode, Volts, Amps, Watts, Lens, Margin }
    private sealed record Def(string Name, string Desc, K Kind, int Ch, bool Write, double Min, double Max, double Step);

    // Ids 0..17 are identical to the vendor driver so existing NINA profiles keep working. 18+ are new.
    private static readonly Def[] Defs =
    {
        new("USB A", "USB port A (USB 3.2)", K.Usb, 6, true, 0, 1, 1),
        new("USB B", "USB port B (USB 3.2)", K.Usb, 7, true, 0, 1, 1),
        new("USB C", "USB port C (USB 2.0)", K.Usb, 8, true, 0, 1, 1),
        new("USB D", "USB port D (USB 2.0)", K.Usb, 9, true, 0, 1, 1),
        new("USB E", "USB port E (USB 2.0)", K.Usb, 10, true, 0, 1, 1),
        new("USB F", "USB port F (USB 2.0)", K.Usb, 11, true, 0, 1, 1),
        new("DC1", "12V output 1, always on (read-only)", K.Dc1, 1, false, 0, 1, 1),
        new("DC2", "12V output 2", K.Dc, 2, true, 0, 1, 1),
        new("DC3", "12V output 3", K.Dc, 3, true, 0, 1, 1),
        new("DC4", "12V output 4", K.Dc, 4, true, 0, 1, 1),
        new("DC5", "12V output 5", K.Dc, 5, true, 0, 1, 1),
        new("DEW6", "Dew heater 1 output, percent in Manual mode; in Auto/Switch mode 0 = off, >0 = on", K.Dew, 1, true, 0, 100, 1),
        new("DEW7", "Dew heater 2 output, percent in Manual mode; in Auto/Switch mode 0 = off, >0 = on", K.Dew, 2, true, 0, 100, 1),
        new("DEW6 Mode is", "Dew heater 1 mode: 0 Auto (PID), 1 Manual, 2 Switch", K.DewMode, 1, true, 0, 2, 1),
        new("DEW7 Mode is", "Dew heater 2 mode: 0 Auto (PID), 1 Manual, 2 Switch", K.DewMode, 2, true, 0, 2, 1),
        new("Voltage(V)", "Total input voltage", K.Volts, 0, false, 0, 30, 0.01),
        new("Current(A)", "Total 12V output current", K.Amps, 0, false, 0, 20, 0.01),
        new("Power(W)", "Total 12V output power", K.Watts, 0, false, 0, 300, 0.1),
        new("Lens Temp(C)", "DS18B20 lens/tube temperature", K.Lens, 0, false, -50, 100, 0.1),
        new("Dew Margin(C)", "Lens temperature minus ambient dew point; near 0 or below means dew is forming", K.Margin, 0, false, -50, 100, 0.1),
    };

    private readonly SettingsStore _store;

    public SwitchDevice(HubService hub, SettingsStore store) : base(hub) => _store = store;

    public override string Name => "Gemini Power & Data Hubs Advanced 3 (Switch)";
    public override string Description => "Switch interface of the Gemini Power & Data Hubs Advanced 3";
    public override short InterfaceVersion => 3;
    public short MaxSwitch => (short)Defs.Length;

    private Def D(short id) =>
        id >= 0 && id < Defs.Length ? Defs[id] : throw new InvalidValueException("id", id.ToString(), $"0 to {Defs.Length - 1}");

    public string GetSwitchName(short id)
    {
        var d = D(id);
        return Hub.Settings.Names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : d.Name;
    }

    public void SetSwitchName(short id, string name)
    {
        D(id);
        if (string.IsNullOrWhiteSpace(name)) Hub.Settings.Names.Remove(id);
        else Hub.Settings.Names[id] = name.Trim();
        _store.Save();
    }

    public string GetSwitchDescription(short id) => D(id).Desc;
    public bool CanWrite(short id) => D(id).Write;
    public double MinSwitchValue(short id) => D(id).Min;
    public double MaxSwitchValue(short id) => D(id).Max;
    public double SwitchStep(short id) => D(id).Step;

    public double GetSwitchValue(short id)
    {
        var d = D(id);
        var s = Require();
        double v = d.Kind switch
        {
            K.Usb => s.Usb[d.Ch - 6] ? 1 : 0,
            K.Dc1 => 1,
            K.Dc => s.Dc[d.Ch - 2] ? 1 : 0,
            K.Dew => Hub.GetDewValue(d.Ch, s),
            K.DewMode => (int)Hub.GetDewMode(d.Ch),
            K.Volts => s.Volts,
            K.Amps => s.Amps,
            K.Watts => s.Watts,
            K.Lens => s.LensTempC,
            K.Margin => s.LensTempC - s.DewPointC,
            _ => 0
        };
        if (double.IsNaN(v)) throw new ValueNotSetException($"{d.Name}: sensor not attached");
        return v;
    }

    public bool GetSwitch(short id)
    {
        var d = D(id);
        return GetSwitchValue(id) > d.Min + (d.Max - d.Min) / 2;
    }

    public void SetSwitch(short id, bool state)
    {
        var d = D(id);
        if (!d.Write) throw new MethodNotImplementedException("SetSwitch");
        SetSwitchValue(id, state ? d.Max : d.Min);
    }

    public void SetSwitchValue(short id, double value)
    {
        var d = D(id);
        if (!d.Write) throw new MethodNotImplementedException("SetSwitchValue");
        if (double.IsNaN(value) || value < d.Min || value > d.Max)
            throw new InvalidValueException("SetSwitchValue", value.ToString("R"), $"{d.Min} to {d.Max}");
        Require();
        switch (d.Kind)
        {
            case K.Usb or K.Dc: Hub.SetChannel(d.Ch, value >= 0.5); break;
            case K.Dew: Hub.SetDewValue(d.Ch, value); break;
            case K.DewMode: Hub.SetDewMode(d.Ch, (DewMode)(int)Math.Round(value)); break;
        }
    }

    // Everything completes synchronously (the hub confirms before we return).
    public bool CanAsync(short id) { D(id); return false; }
    public bool StateChangeComplete(short id) { D(id); throw new MethodNotImplementedException("StateChangeComplete"); }
    public void CancelAsync(short id) { D(id); throw new MethodNotImplementedException("CancelAsync"); }
    public void SetAsync(short id, bool state) { D(id); throw new MethodNotImplementedException("SetAsync"); }
    public void SetAsyncValue(short id, double value) { D(id); throw new MethodNotImplementedException("SetAsyncValue"); }

    public override List<StateValue> DeviceState
    {
        get
        {
            var l = new List<StateValue>();
            if (Hub.Status != null && Connected)
                for (short i = 0; i < Defs.Length; i++)
                    try
                    {
                        double v = GetSwitchValue(i);
                        l.Add(new StateValue($"GetSwitch{i}", GetSwitch(i)));
                        l.Add(new StateValue($"GetSwitchValue{i}", v));
                    }
                    catch (ValueNotSetException) { }
            l.Add(new StateValue(DateTime.UtcNow));
            return l;
        }
    }
}

// =====================================================================================

public sealed class ObservingConditionsDevice : HubDeviceBase, IObservingConditionsV2
{
    public ObservingConditionsDevice(HubService hub) : base(hub) { }

    public override string Name => "Gemini Power & Data Hubs Advanced 3 (Conditions)";
    public override string Description => "Ambient temperature, humidity and dew point from the hub's AHT20 sensor";
    public override short InterfaceVersion => 2;

    private double Sensor(Func<HubStatus, double> f, string what)
    {
        var s = Require();
        if (!s.AhtPresent) throw new ValueNotSetException($"{what}: AHT20 sensor not attached");
        var v = f(s);
        if (double.IsNaN(v)) throw new ValueNotSetException($"{what}: no valid reading");
        return v;
    }

    public double Temperature => Sensor(s => s.AmbientTempC, "Temperature");
    public double Humidity => Sensor(s => s.HumidityPct, "Humidity");
    public double DewPoint => Sensor(s => s.DewPointC, "DewPoint");

    // The hub reports instantaneous values; averaging is not offered.
    public double AveragePeriod
    {
        get => 0;
        set { if (value != 0) throw new InvalidValueException("AveragePeriod", value.ToString("R"), "0 only (instantaneous)"); }
    }

    public double CloudCover => throw new PropertyNotImplementedException("CloudCover", false);
    public double Pressure => throw new PropertyNotImplementedException("Pressure", false);
    public double RainRate => throw new PropertyNotImplementedException("RainRate", false);
    public double SkyBrightness => throw new PropertyNotImplementedException("SkyBrightness", false);
    public double SkyQuality => throw new PropertyNotImplementedException("SkyQuality", false);
    public double SkyTemperature => throw new PropertyNotImplementedException("SkyTemperature", false);
    public double StarFWHM => throw new PropertyNotImplementedException("StarFWHM", false);
    public double WindDirection => throw new PropertyNotImplementedException("WindDirection", false);
    public double WindGust => throw new PropertyNotImplementedException("WindGust", false);
    public double WindSpeed => throw new PropertyNotImplementedException("WindSpeed", false);

    private static string Norm(string n) => (n ?? "").Trim().ToLowerInvariant();

    public double TimeSinceLastUpdate(string propertyName)
    {
        switch (Norm(propertyName))
        {
            case "" or "temperature" or "humidity" or "dewpoint":
                var s = Require();
                return Math.Max(0, (DateTime.UtcNow - s.ReceivedUtc).TotalSeconds);
            case "cloudcover" or "pressure" or "rainrate" or "skybrightness" or "skyquality" or "skytemperature"
                or "starfwhm" or "winddirection" or "windgust" or "windspeed":
                throw new MethodNotImplementedException($"TimeSinceLastUpdate({propertyName})");
            default:
                throw new InvalidValueException("TimeSinceLastUpdate", propertyName, "a valid ObservingConditions property name");
        }
    }

    public string SensorDescription(string propertyName)
    {
        switch (Norm(propertyName))
        {
            case "temperature": return "Hub AHT20 ambient air temperature, degrees C";
            case "humidity": return "Hub AHT20 relative humidity, percent";
            case "dewpoint": return "Dew point calculated by the hub from AHT20 readings, degrees C";
            case "cloudcover" or "pressure" or "rainrate" or "skybrightness" or "skyquality" or "skytemperature"
                or "starfwhm" or "winddirection" or "windgust" or "windspeed":
                throw new MethodNotImplementedException($"SensorDescription({propertyName})");
            default:
                throw new InvalidValueException("SensorDescription", propertyName, "a valid ObservingConditions property name");
        }
    }

    public void Refresh() => Require();   // the hub streams continuously; nothing to trigger

    public override List<StateValue> DeviceState
    {
        get
        {
            var l = new List<StateValue>();
            var s = Hub.Status;
            if (s != null && Connected && s.AhtPresent)
            {
                l.Add(new StateValue("Temperature", s.AmbientTempC));
                l.Add(new StateValue("Humidity", s.HumidityPct));
                l.Add(new StateValue("DewPoint", s.DewPointC));
            }
            l.Add(new StateValue(DateTime.UtcNow));
            return l;
        }
    }
}
