using System.Globalization;

namespace GeminiHub.Core;

public enum DewMode { Auto = 0, Manual = 1, Switch = 2 }

/// <summary>One decoded status frame from the hub.</summary>
public sealed record HubStatus
{
    /// <summary>USB A..F (index 0..5).</summary>
    public bool[] Usb { get; init; } = new bool[6];
    /// <summary>DC2..DC5 (index 0..3). DC1 is always on and is not reported by the hub.</summary>
    public bool[] Dc { get; init; } = new bool[4];
    public bool AhtPresent { get; init; }
    public bool DsPresent { get; init; }
    /// <summary>Heater 1/2 ENABLED flag (1 = on, 0 = off) in every mode. (Previously misnamed DewAutoValue.)</summary>
    public double[] DewEnabled { get; init; } = new double[2];
    /// <summary>Hub-reported mode per heater: 0 = Auto, 1 = Manual, 2 = ON/OFF.</summary>
    public int[] DewModeFlag { get; init; } = new int[2];
    /// <summary>ACTUAL heater PWM output percent (0-100) in every mode, including Auto. (Previously misnamed DewManualPercent.)</summary>
    public double[] DewOutputPct { get; init; } = new double[2];
    public double LensTempC { get; init; } = double.NaN;
    public double AmbientTempC { get; init; } = double.NaN;
    public double HumidityPct { get; init; } = double.NaN;
    public double DewPointC { get; init; } = double.NaN;
    public double Volts { get; init; }
    public double Amps { get; init; }
    public double Watts { get; init; }
    public DateTime ReceivedUtc { get; init; } = DateTime.UtcNow;
    public string Raw { get; init; } = "";
}

/// <summary>
/// Wire protocol of the Gemini Power &amp; Data Hubs Advanced 3 (19200 8N1, '#'-terminated frames).
/// Derived from the vendor driver v3.0.2 (firmware GeminiPowerBoxAdvanced 3.0.5+).
/// </summary>
public static class HubProtocol
{
    public const int BaudRate = 19200;
    public const string IdentReply = "*HGeminiPowerBoxPlusAdv3";
    public const int MinFirmware = 308;

    public const string CmdIdentify = ">H#";
    public const string CmdVersion = ">V#";
    public const string CmdStatus = ">G#";
    /// <summary>v310+ firmware: keepalive for the host dead-man timer (no reply).</summary>
    public const string CmdKeepAlive = ">K#";
    /// <summary>First firmware with the safeguards (dead-man timer, power cap, lens ceiling).</summary>
    public const int SafeguardFirmware = 310;
    /// <summary>v310+ firmware: arm (30..3600 s) or disarm (0) the host dead-man timer.</summary>
    public static string ArmDeadMan(int seconds) => $">T{Num.Clamp(seconds, 0, 3600)}#";

    // Characters the vendor driver splits the status payload on.
    private static readonly char[] Delims = { 'D', 'U', 'A', 'T', 'M', 'B', 'C', 'S', 'H', 'V', 'P' };

    /// <summary>Hub channel numbers: DC1..DC5 = 1..5, USB A..F = 6..11.</summary>
    public static string Channel(int channel, bool on) => $">{(on ? 'O' : 'C')}{channel}#";

    /// <summary>heater is 1 or 2 (DEW6 / DEW7 on the vendor labels).</summary>
    public static string SetDewMode(int heater, DewMode m) => $">M{heater}{(int)m}#";

    public static string SetDewManual(int heater, int percent) =>
        $">{(heater == 1 ? 'X' : 'Y')}{Num.Clamp(percent, 0, 100)}#";

    /// <summary>Enable/disable the heater when in Auto or Switch mode.</summary>
    public static string SetDewEnable(int heater, bool on) => $">Z{heater}{(on ? 1 : 0)}#";

    /// <summary>Strips whitespace and any garbage before the last '*' so a frame starts with "*X".</summary>
    public static string? NormalizeFrame(string raw)
    {
        int star = raw.LastIndexOf('*');
        if (star < 0) return null;
        var f = raw.Substring(star).TrimEnd();
        return f.Length >= 2 ? f : null;
    }

    public static bool TryParseStatus(string frame, out HubStatus status)
    {
        status = null!;
        if (frame.Length < 3 || frame[0] != '*' || frame[1] != 'G') return false;
        var body = frame.Substring(2);
        // Normal path: exactly 17 tokens when split on the label letters.
        var p = body.Split(Delims);
        if (p.Length == 17 && Build(p, frame, out status)) return true;
        // A missing sensor can put text in a value (e.g. NAN, OVF, ERR) that contains label letters and shifts every
        // token. Re-parse by locating the trailing labels from the end instead.
        var q = Anchored(body);
        return q != null && Build(q, frame, out status);
    }

    /// <summary>Splits "...head... lens S amb T hum H dew D volts V amps C watts P" by finding the labels from the end.</summary>
    private static string[]? Anchored(string body)
    {
        string t = body.TrimEnd();
        int pL = t.Length - 1; if (pL < 0 || t[pL] != 'P') return null;
        int cL = t.LastIndexOf('C', pL - 1); if (cL < 0) return null;
        int vL = t.LastIndexOf('V', cL - 1); if (vL < 0) return null;
        int dL = t.LastIndexOf('D', vL - 1); if (dL < 0) return null;
        int hL = t.LastIndexOf('H', dL - 1); if (hL < 0) return null;
        int tL = t.LastIndexOf('T', hL - 1); if (tL < 0) return null;
        int sL = t.LastIndexOf('S', tL - 1); if (sL < 0) return null;
        // the lens value sits between the head's last 'C' label and 'S'
        int headEnd = t.LastIndexOf('C', sL - 1); if (headEnd < 0) return null;
        var head = t.Substring(0, headEnd + 1).Split(Delims);
        if (head.Length < 10) return null;
        var r = new string[17];
        for (int i = 0; i < 10; i++) r[i] = head[i];
        r[10] = t.Substring(headEnd + 1, sL - headEnd - 1);
        r[11] = t.Substring(sL + 1, tL - sL - 1);
        r[12] = t.Substring(tL + 1, hL - tL - 1);
        r[13] = t.Substring(hL + 1, dL - hL - 1);
        r[14] = t.Substring(dL + 1, vL - dL - 1);
        r[15] = t.Substring(vL + 1, cL - vL - 1);
        r[16] = t.Substring(cL + 1, pL - cL - 1);
        return r;
    }

    private static bool Build(string[] p, string frame, out HubStatus status)
    {
        status = null!;
        if (p.Length < 17 || p[0].Length < 4 || p[1].Length < 6) return false;

        static double D(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
        static bool B(char c) => c == '1';
        static int I(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : -1;

        bool aht = p[2] == "1", ds = p[3] == "1";
        double volts = D(p[14]), amps = D(p[15]), watts = D(p[16]);
        if (double.IsNaN(volts) || double.IsNaN(amps) || double.IsNaN(watts)) return false;

        status = new HubStatus
        {
            Dc = Enumerable.Range(0, 4).Select(i => B(p[0][i])).ToArray(),
            Usb = Enumerable.Range(0, 6).Select(i => B(p[1][i])).ToArray(),
            AhtPresent = aht,
            DsPresent = ds,
            DewEnabled = new[] { D(p[4]), D(p[6]) },
            DewModeFlag = new[] { I(p[5]), I(p[7]) },
            DewOutputPct = new[] { D(p[8]), D(p[9]) },
            LensTempC = ds ? D(p[10]) : double.NaN,
            AmbientTempC = aht ? D(p[11]) : double.NaN,
            HumidityPct = aht ? D(p[12]) : double.NaN,
            DewPointC = aht ? D(p[13]) : double.NaN,
            Volts = volts, Amps = amps, Watts = watts,
            ReceivedUtc = DateTime.UtcNow,
            Raw = frame,
        };
        return true;
    }
}
