using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    internal enum K { Usb, Dc1, Dc, Dew, DewMode, Volts, Amps, Watts, Lens, Margin, DewSwitch }

    internal sealed class Def
    {
        public string Name, Desc; public K Kind; public int Ch; public bool Write; public double Min, Max, Step;
        public Def(string n, string d, K k, int ch, bool w, double min, double max, double step)
        { Name = n; Desc = d; Kind = k; Ch = ch; Write = w; Min = min; Max = max; Step = step; }
    }

    /// <summary>The 22 switches the hub exposes. Kept apart from the COM class so the standalone app can list them without ASCOM.</summary>
    internal static class SwitchTable
    {
        // Ids 0..17 are identical to the vendor driver so existing NINA profiles/sequences keep working. 18+ are new.
        public static readonly Def[] Defs =
        {
            new Def("USB A", L.T("USB port A (USB 3.2)", "USB 端口 A（USB 3.2）"), K.Usb, 6, true, 0, 1, 1),
            new Def("USB B", L.T("USB port B (USB 3.2)", "USB 端口 B（USB 3.2）"), K.Usb, 7, true, 0, 1, 1),
            new Def("USB C", L.T("USB port C (USB 2.0)", "USB 端口 C（USB 2.0）"), K.Usb, 8, true, 0, 1, 1),
            new Def("USB D", L.T("USB port D (USB 2.0)", "USB 端口 D（USB 2.0）"), K.Usb, 9, true, 0, 1, 1),
            new Def("USB E", L.T("USB port E (USB 2.0)", "USB 端口 E（USB 2.0）"), K.Usb, 10, true, 0, 1, 1),
            new Def("USB F", L.T("USB port F (USB 2.0)", "USB 端口 F（USB 2.0）"), K.Usb, 11, true, 0, 1, 1),
            new Def("DC1", L.T("12V output 1, always on (read-only)", "12V 输出 1，常开（只读）"), K.Dc1, 1, false, 0, 1, 1),
            new Def("DC2", L.T("12V output 2", "12V 输出 2"), K.Dc, 2, true, 0, 1, 1),
            new Def("DC3", L.T("12V output 3", "12V 输出 3"), K.Dc, 3, true, 0, 1, 1),
            new Def("DC4", L.T("12V output 4", "12V 输出 4"), K.Dc, 4, true, 0, 1, 1),
            new Def("DC5", L.T("12V output 5", "12V 输出 5"), K.Dc, 5, true, 0, 1, 1),
            new Def(L.T("DEW6 Power %", "DEW6 功率 %"), L.T("Dew heater 1 power in percent. Only settable while DEW6 Auto is OFF (Manual); in Auto the hub controls the power", "防露加热带 1 的功率百分比。仅当 DEW6 自动 关闭（手动）时可设置；自动模式下由集线器控制功率"), K.Dew, 1, true, 0, 100, 1),
            new Def(L.T("DEW7 Power %", "DEW7 功率 %"), L.T("Dew heater 2 power in percent. Only settable while DEW7 Auto is OFF (Manual); in Auto the hub controls the power", "防露加热带 2 的功率百分比。仅当 DEW7 自动 关闭（手动）时可设置；自动模式下由集线器控制功率"), K.Dew, 2, true, 0, 100, 1),
            new Def(L.T("DEW6 Auto", "DEW6 自动"), L.T("Dew heater 1: ON = Auto (hub controls it), OFF = Manual (power set by DEW6 Power %)", "防露加热带 1：开 = 自动（由集线器控制），关 = 手动（功率由 DEW6 功率 % 设定）"), K.DewMode, 1, true, 0, 1, 1),
            new Def(L.T("DEW7 Auto", "DEW7 自动"), L.T("Dew heater 2: ON = Auto (hub controls it), OFF = Manual (power set by DEW7 Power %)", "防露加热带 2：开 = 自动（由集线器控制），关 = 手动（功率由 DEW7 功率 % 设定）"), K.DewMode, 2, true, 0, 1, 1),
            new Def(L.T("Voltage(V)", "电压(V)"), L.T("Total input voltage", "总输入电压"), K.Volts, 0, false, 0, 30, 0.01),
            new Def(L.T("Current(A)", "电流(A)"), L.T("Total 12V output current", "12V 输出总电流"), K.Amps, 0, false, 0, 20, 0.01),
            new Def(L.T("Power(W)", "功率(W)"), L.T("Total 12V output power", "12V 输出总功率"), K.Watts, 0, false, 0, 300, 0.1),
            new Def(L.T("Lens Temp(C)", "镜头温度(C)"), L.T("DS18B20 lens/tube temperature, degrees C (shows the minimum of the range when the probe is not connected)", "DS18B20 镜头/镜筒温度，摄氏度（未连接探头时显示量程下限）"), K.Lens, 0, false, -50, 100, 0.1),
            new Def(L.T("Dew Margin(C)", "露点余量(C)"), L.T("Lens temperature minus ambient dew point, degrees C; near 0 or below means dew is forming (shows the minimum of the range when a probe is not connected)", "镜头温度减去环境露点，摄氏度；接近 0 或为负表示正在结露（未连接探头时显示量程下限）"), K.Margin, 0, false, -50, 100, 0.1),
            new Def(L.T("DEW6 Switch", "DEW6 开关"), L.T("Dew port 1 as a plain on/off switch (hub Switch mode). ON = Switch mode and on. OFF = Switch mode and off. Set DEW6 Auto ON, or set DEW6 Power %, to use the port as a heater again", "将防露端口 1 用作普通开关（集线器开关模式）。开 = 开关模式且通电；关 = 开关模式且断电。将 DEW6 自动 设为开，或设置 DEW6 功率 %，可恢复为加热带"), K.DewSwitch, 1, true, 0, 1, 1),
            new Def(L.T("DEW7 Switch", "DEW7 开关"), L.T("Dew port 2 as a plain on/off switch (hub Switch mode). ON = Switch mode and on. OFF = Switch mode and off. Set DEW7 Auto ON, or set DEW7 Power %, to use the port as a heater again", "将防露端口 2 用作普通开关（集线器开关模式）。开 = 开关模式且通电；关 = 开关模式且断电。将 DEW7 自动 设为开，或设置 DEW7 功率 %，可恢复为加热带"), K.DewSwitch, 2, true, 0, 1, 1),
        };


        /// <summary>Default names, exposed so the Setup window can list the same switches.</summary>
        public static IReadOnlyList<string> DefaultNames => Defs.Select(d => d.Name).ToList();

        /// <summary>Longest name the windows let you type for an output or heater.</summary>
        public const int MaxName = 14;
        /// <summary>Name-list keys for the two dew heaters (the switch ids 0..21 are taken by the switches themselves).</summary>
        public const int HeaterKey0 = 100;
        public static int HeaterKey(int h) => HeaterKey0 + h;   // h = 0 or 1

        /// <summary>Which heater (0/1) a Power % / Auto switch id belongs to, or -1.</summary>
        public static int HeaterOf(int id) => id == 11 || id == 13 || id == 20 ? 0 : id == 12 || id == 14 || id == 21 ? 1 : -1;

        public static string? Custom(IDictionary<int, string> names, int key) =>
            names.TryGetValue(key, out var n) && !string.IsNullOrWhiteSpace(n) ? n.Trim() : null;

        /// <summary>Name shown for USB/DC (ids 0..10) or a heater (keys 20/21): the custom name, else the default.</summary>
        public static string Display(IDictionary<int, string> names, int key)
        {
            var c = Custom(names, key); if (c != null) return c;
            return key >= HeaterKey0 ? "DEW" + (key - HeaterKey0 + 6) : Defs[key].Name;
        }

        /// <summary>ASCOM switch name for id: own custom name, else (heater switches) the default with the heater's custom name, else the default.</summary>
        public static string SwitchName(IDictionary<int, string> names, int id)
        {
            var c = Custom(names, id); if (c != null) return c;
            int h = HeaterOf(id);
            var hc = h >= 0 ? Custom(names, HeaterKey(h)) : null;
            var d = Defs[id].Name;
            return hc != null && d.StartsWith("DEW" + (h + 6)) ? hc + d.Substring(4) : d;
        }
    }
}
