namespace GeminiHub.Core;

/// <summary>
/// Bench simulation of the night sky for testing the real hub with no sensors and no sky.
/// The air temperature falls at a set rate, humidity changes at a set rate, the dew point follows from them, and a simple
/// lens model (sky cooling + lag + dead time + strap power) responds to the heater percent the hub REALLY reports.
/// Everything the driver reads from the sensors (lens, air, humidity, dew point) is replaced by these values.
/// Time can be sped up so a whole night runs in minutes; DewSmart is given the same sped-up time.
/// </summary>
public sealed class BenchSim
{
    private readonly Func<HubSettings> _get;
    private HubSettings _s => _get();
    private readonly object _lk = new();
    private bool _was;
    private int _resetSeen;
    private long _lastMs;
    private readonly List<(double T, double U)> _hist = new();
    private bool _init;

    public double SimSec { get; private set; }
    public double AmbientC { get; private set; }
    public double Humidity { get; private set; }
    public double DewPointC { get; private set; }
    public double LensC { get; private set; }
    /// <summary>Temperature of the front glass: the probe reading minus the "glass colder than probe" setting.</summary>
    public double GlassC => LensC - _s.BenchGlassBelowProbeC;
    /// <summary>Simulated minutes since the night started that the PROBE was at or below the dew point / the GLASS was at or below it.</summary>
    public double ProbeBelowDewMin { get; private set; }
    public double GlassBelowDewMin { get; private set; }
    /// <summary>Heater percent the lens model last used (after dead time).</summary>
    public double UsedHeaterPct { get; private set; }

    /// <summary>Raised when a simulated night (re)starts or the simulation turns off: whatever DewSmart learned against the simulation must not carry over.</summary>
    public event Action? Changed;

    public BenchSim(Func<HubSettings> settings) { _get = settings; }

    public bool Active => _s.BenchSimEnabled;
    public double Speed => Active ? Num.Clamp(_s.BenchSpeed, 1, 60) : 1;

    /// <summary>Magnus dew point, degC.</summary>
    public static double DewPoint(double tC, double rhPct)
    {
        rhPct = Num.Clamp(rhPct, 1, 100);
        const double b = 17.62, c = 243.12;
        double g = Math.Log(rhPct / 100.0) + b * tC / (c + tC);
        return c * g / (b - g);
    }

    public double AmbientAt(double simSec) =>
        Math.Max(_s.BenchFloorC, _s.BenchAmbientC - _s.BenchFallCPerHour * simSec / 3600.0);
    public double HumidityAt(double simSec) =>
        Num.Clamp(_s.BenchHumidity + _s.BenchHumidityRisePerHour * simSec / 3600.0, 1, 100);

    private void Restart()
    {
        SimSec = 0; _hist.Clear(); _init = true;
        AmbientC = AmbientAt(0); Humidity = HumidityAt(0); DewPointC = DewPoint(AmbientC, Humidity);
        LensC = AmbientC - _s.BenchLensBelowAirC;     // resting lens with the heater off
        UsedHeaterPct = 0; ProbeBelowDewMin = 0; GlassBelowDewMin = 0;
    }

    /// <summary>Advance the model by <paramref name="simSeconds"/> with the heater at <paramref name="heaterPct"/>.</summary>
    public void Advance(double simSeconds, double heaterPct)
    {
        lock (_lk)
        {
            if (!_init) Restart();
            double tau = Math.Max(30, _s.BenchLagMinutes * 60.0), dead = Math.Max(0, _s.BenchDeadTimeSec);
            double left = simSeconds;
            while (left > 1e-9)
            {
                double dt = Math.Min(left, 5.0); left -= dt;
                _hist.Add((SimSec, Num.Clamp(heaterPct, 0, 100)));
                SimSec += dt;
                // the lens feels the heater percent as it was `dead` seconds ago
                double cutoff = SimSec - dead;
                while (_hist.Count >= 2 && _hist[1].T <= cutoff) _hist.RemoveAt(0);
                double u = _hist.Count > 0 && _hist[0].T <= cutoff ? _hist[0].U : 0;
                UsedHeaterPct = u;
                AmbientC = AmbientAt(SimSec); Humidity = HumidityAt(SimSec); DewPointC = DewPoint(AmbientC, Humidity);
                double target = AmbientC - _s.BenchLensBelowAirC + _s.BenchStrapRiseC * Math.Pow(u / 100.0, 1.6);
                LensC += (target - LensC) * (1 - Math.Exp(-dt / tau));
                if (LensC <= DewPointC) ProbeBelowDewMin += dt / 60.0;
                if (LensC - _s.BenchGlassBelowProbeC <= DewPointC) GlassBelowDewMin += dt / 60.0;
            }
        }
    }

    /// <summary>Replace the sensor fields of a real hub status with the simulated ones (no-op when the simulation is off).</summary>
    public HubStatus Apply(HubStatus raw)
    {
        if (!_s.BenchSimEnabled) { bool was = _was; _was = false; if (was) try { Changed?.Invoke(); } catch { } return raw; }
        bool restarted = false;
        lock (_lk)
        {
            long now = Clock.Ms;
            if (!_was || _resetSeen != _s.BenchResetCount) { _was = true; _resetSeen = _s.BenchResetCount; Restart(); _lastMs = now; restarted = true; }
        }
        if (restarted) try { Changed?.Invoke(); } catch { }
        double elapsed;
        lock (_lk) { elapsed = (Clock.Ms - _lastMs) / 1000.0; _lastMs = Clock.Ms; }
        int sel = Num.Clamp(_s.BenchHeater, 1, 2) - 1;
        double u = raw.DewOutputPct != null && raw.DewOutputPct.Length > sel ? raw.DewOutputPct[sel] : 0;
        if (elapsed > 0) Advance(elapsed * Speed, u);
        lock (_lk)
            return raw with
            {
                AhtPresent = _s.BenchHumiditySensor, DsPresent = _s.BenchLensSensor,
                LensTempC = _s.BenchLensSensor ? Math.Round(LensC, 2) : double.NaN,
                AmbientTempC = _s.BenchHumiditySensor ? Math.Round(AmbientC, 2) : double.NaN,
                HumidityPct = _s.BenchHumiditySensor ? Math.Round(Humidity, 1) : double.NaN,
                DewPointC = _s.BenchHumiditySensor ? Math.Round(DewPointC, 2) : double.NaN
            };
    }
}
