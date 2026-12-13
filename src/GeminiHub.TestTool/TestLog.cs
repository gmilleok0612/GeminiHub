using System.Globalization;
using System.Text;
using GeminiHub.Core;

namespace GeminiHub.TestTool;

/// <summary>
/// Plain text log: a few '#' header lines, one column-aligned row per status frame (temperatures in F), and '#' lines for
/// events and your marker notes at the moment they happen. Flushed at once and readable while it is being written.
/// Data rows are whitespace-separated, so any text tool or script can read them.
/// </summary>
public sealed class TestLog : IDisposable
{
    private static readonly (string name, int w)[] Cols =
    {
        ("Time", 19), ("Elapsed_s", 9), ("Lens_F", 7), ("Amb_F", 6), ("Hum_%", 5), ("Dew_F", 6), ("Margin_F", 8), ("LensMinusAmb_F", 14),
        ("DEW6_mode", 9), ("DEW6_%", 6), ("DEW6_en", 7), ("DEW7_mode", 9), ("DEW7_%", 6), ("DEW7_en", 7),
        ("AHT", 3), ("DS", 2), ("Volts", 5), ("Amps", 5), ("Watts", 5), ("Phase", 10), ("Step", 4), ("Cmd_%", 5),
    };

    public static readonly string ColumnHeader = string.Join(" ", Cols.Select(c => c.name.PadRight(c.w))).TrimEnd();

    private readonly StreamWriter _w;
    private readonly object _lk = new();
    public string Path { get; }

    public TestLog(string path, string title)
    {
        Path = path;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        _w = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
        _w.WriteLine("# " + title);
        _w.WriteLine("# Started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        _w.WriteLine("# Temperatures in degrees F. Margin_F = lens minus dew point. LensMinusAmb_F = lens minus air.");
        _w.WriteLine("# DEW6_% / DEW7_% = actual heater output percent in every mode. DEW6_en / DEW7_en = heater enabled flag (1 = on).");
        _w.WriteLine("# AHT / DS = air sensor and lens probe present (1 = ok). Volts/Amps/Watts = whole hub input.");
        _w.WriteLine("# Lines starting with '#' are events and notes; '--' = no reading.");
        _w.WriteLine(ColumnHeader);
    }

    private static string Tf(double c) => double.IsNaN(c) || double.IsInfinity(c) ? "--" : (c * 1.8 + 32).ToString("0.00", CultureInfo.InvariantCulture);
    private static string Td(double a, double b) => double.IsNaN(a) || double.IsNaN(b) ? "--" : ((a - b) * 1.8).ToString("0.00", CultureInfo.InvariantCulture);
    private static string N(double v, string f) => double.IsNaN(v) || double.IsInfinity(v) ? "--" : v.ToString(f, CultureInfo.InvariantCulture);
    private static string Mode(int m) => m == 0 ? "Auto" : m == 1 ? "Manual" : m == 2 ? "OnOff" : "?";

    public static string Row(HubStatus st, DateTime local, double elapsedS, string phase, int step, int cmdPct)
    {
        string B(bool v) => v ? "1" : "0";
        string En(double v) => double.IsNaN(v) ? "--" : v > 0 ? "1" : "0";
        var v = new[]
        {
            local.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture), elapsedS.ToString("0.0", CultureInfo.InvariantCulture),
            Tf(st.LensTempC), Tf(st.AmbientTempC), N(st.HumidityPct, "0.0"), Tf(st.DewPointC),
            Td(st.LensTempC, st.DewPointC), Td(st.LensTempC, st.AmbientTempC),
            Mode(st.DewModeFlag[0]), N(st.DewOutputPct[0], "0.##"), En(st.DewEnabled[0]),
            Mode(st.DewModeFlag[1]), N(st.DewOutputPct[1], "0.##"), En(st.DewEnabled[1]),
            B(st.AhtPresent), B(st.DsPresent), N(st.Volts, "0.0"), N(st.Amps, "0.000"), N(st.Watts, "0.0"),
            phase, step.ToString(CultureInfo.InvariantCulture), cmdPct.ToString(CultureInfo.InvariantCulture),
        };
        var sb = new StringBuilder();
        for (int i = 0; i < v.Length; i++) { sb.Append(i < v.Length - 1 ? v[i].PadRight(Cols[i].w) + " " : v[i]); }
        return sb.ToString();
    }

    public void Write(string line)
    {
        lock (_lk) { try { _w.WriteLine(line); } catch { /* disk full / locked: never crash the test */ } }
    }

    public void Note(string text) => Write("# " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + text);

    public void Dispose() { lock (_lk) { try { _w.Dispose(); } catch { } } }
}
