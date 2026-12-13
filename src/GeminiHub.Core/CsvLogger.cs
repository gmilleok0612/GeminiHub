using System.Globalization;
using System.Text;

namespace GeminiHub.Core;

/// <summary>
/// Optional data log: one CSV line every few seconds with the hub's readings (ambient, humidity, dew point, lens
/// temperature, both heaters, volts/amps/watts). One new file per connection session, in the logs folder. Off by default.
/// </summary>
public sealed class CsvLogger
{
    // Dew*Mode: 0=Auto 1=Manual 2=ON/OFF. Dew*Enabled: heater on flag. Dew*OutputPct: actual PWM percent in every mode.
    public const string Header =
        "LocalTime,UtcTime,LensC,AmbientC,HumidityPct,DewPointC,LensMinusDewC,LensMinusAmbientC," +
        "Dew1Mode,Dew1Enabled,Dew1OutputPct,Dew2Mode,Dew2Enabled,Dew2OutputPct,Volts,Amps,Watts,RawFrame";

    private readonly ISettingsStore _store;
    private readonly IHubLog _log;
    private readonly object _lk = new();
    private string? _file;
    private DateTime _lastWrite = DateTime.MinValue;
    private bool _reportedError;

    /// <summary>Optional extra columns (inserted before RawFrame): the header text and a function returning the values for one row.</summary>
    public string? ExtraHeader { get; set; }
    public Func<string>? ExtraValues { get; set; }

    public CsvLogger(ISettingsStore store, IHubLog? log = null) { _store = store; _log = log ?? NullHubLog.Instance; }

    /// <summary>Path of the file being written, or null when nothing has been written this session.</summary>
    public string? CurrentFile { get { lock (_lk) return _file; } }

    /// <summary>Next reading starts a new file (called when the connection is closed or restarted).</summary>
    public void EndSession() { lock (_lk) { _file = null; _lastWrite = DateTime.MinValue; _reportedError = false; } }

    public void OnStatus(HubStatus st)
    {
        var s = _store.Current;
        if (!s.LogCsv) { lock (_lk) { _file = null; } return; }
        int every = Math.Max(1, Math.Min(3600, s.LogCsvSeconds));
        var now = DateTime.Now;
        lock (_lk)
        {
            if (_file != null && (now - _lastWrite).TotalSeconds < every - 0.2) return;
            try
            {
                if (_file == null)
                {
                    var dir = Path.Combine(_store.Dir, "logs");
                    Directory.CreateDirectory(dir);
                    _file = Path.Combine(dir, $"hub-data-{now:yyyyMMdd-HHmmss}.csv");
                    File.WriteAllText(_file, (ExtraHeader == null ? Header : Header.Replace(",RawFrame", "," + ExtraHeader + ",RawFrame")) + Environment.NewLine, new UTF8Encoding(false));
                    _log.Info("CSV data log started: " + _file);
                }
                File.AppendAllText(_file, Line(st, now, ExtraValues?.Invoke()) + Environment.NewLine, new UTF8Encoding(false));
                _lastWrite = now;
                _reportedError = false;
            }
            catch (Exception ex)
            {
                // e.g. the file is open in Excel. Skip this reading and try again at the next one.
                if (!_reportedError) { _reportedError = true; try { _log.Warn("CSV data log write failed: " + ex.Message); } catch { } }
            }
        }
    }

    internal static string Line(HubStatus st, DateTime local, string? extra = null)
    {
        string N(double v, string f) => double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString(f, CultureInfo.InvariantCulture);
        string Diff(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? "" : (a - b).ToString("0.00", CultureInfo.InvariantCulture);
        string raw = "\"" + (st.Raw ?? "").Replace("\"", "\"\"").Replace("\r", "").Replace("\n", " ") + "\"";
        return string.Join(",",
            local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            local.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            N(st.LensTempC, "0.00"), N(st.AmbientTempC, "0.00"), N(st.HumidityPct, "0.0"), N(st.DewPointC, "0.00"),
            Diff(st.LensTempC, st.DewPointC), Diff(st.LensTempC, st.AmbientTempC),
            st.DewModeFlag[0].ToString(CultureInfo.InvariantCulture), N(st.DewEnabled[0], "0.##"), N(st.DewOutputPct[0], "0.##"),
            st.DewModeFlag[1].ToString(CultureInfo.InvariantCulture), N(st.DewEnabled[1], "0.##"), N(st.DewOutputPct[1], "0.##"),
            N(st.Volts, "0.00"), N(st.Amps, "0.00"), N(st.Watts, "0.0"),
            extra == null ? raw : extra + "," + raw);
    }
}
