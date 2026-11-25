using System.Globalization;
using System.IO.Ports;
using System.Text;
using GeminiHub.Core;

namespace ASCOM.GeminiHubAdv3
{
    /// <summary>Settings kept in a small INI file under %LOCALAPPDATA%\GeminiHubAscom (no registry, no user.config).</summary>
    internal sealed class IniSettingsStore : ISettingsStore
    {
        private readonly object _lk = new object();
        public string Dir { get; }
        public string FilePath => Path.Combine(Dir, "settings.ini");
        public HubSettings Current { get; } = new HubSettings();

        public IniSettingsStore(string dir)
        {
            Dir = dir;
            Current.HoldPortOpen = false;   // native driver: open on connect, close on disconnect (like the vendor driver)
            Load();
        }

        private static string Inv(double d) => d.ToString("R", CultureInfo.InvariantCulture);

        private void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('=');
                    if (i <= 0 || line[0] == ';' || line[0] == '#') continue;
                    kv[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                }
                string S(string k, string d) => kv.TryGetValue(k, out var v) ? v : d;
                bool B(string k, bool d) => kv.TryGetValue(k, out var v) ? v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) : d;
                int I(string k, int d) => kv.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : d;

                var c = Current;
                c.Port = S("Port", "");
                c.AutoSearch = B("AutoSearch", false);
                c.Trace = B("Trace", false);
                c.LogCsv = B("LogCsv", false);
                c.LogCsvSeconds = Math.Max(1, Math.Min(3600, I("LogCsvSeconds", 10)));
                c.Fahrenheit = B("Fahrenheit", false);
                c.ShowStatusWindow = B("ShowStatusWindow", true);
                c.AlwaysOnTop = B("AlwaysOnTop", false);
                c.HideOnClose = B("HideOnClose", true);
                c.AppHideOnClose = B("AppHideOnClose", false);
                c.WindowX = I("WindowX", int.MinValue); c.WindowY = I("WindowY", int.MinValue);
                c.Dtr = B("Dtr", true); c.Rts = B("Rts", true);
                c.RestoreOnReconnect = B("RestoreOnReconnect", true);
                c.DewSensorFallback = B("DewSensorFallback", true);
                c.DewFallbackDelaySec = Math.Max(1, I("DewFallbackDelaySec", 20));
                c.DewFallbackPercent = I("DewFallbackPercent", -1);
                c.DewModes = new[] { Num(I("DewMode1", 0)), Num(I("DewMode2", 0)) };
                c.DewManual = new[] { Math.Max(-1, Math.Min(100, I("DewManual1", -1))), Math.Max(-1, Math.Min(100, I("DewManual2", -1))) };
                c.Locked = new HashSet<int>();
                foreach (var t in S("Locked", "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    if (int.TryParse(t.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var lk) && ((lk >= 0 && lk <= 10) || lk == 100 || lk == 101)) c.Locked.Add(lk);
                foreach (var p in kv)
                    if (p.Key.StartsWith("Name.", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(p.Key.Substring(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) &&
                        !string.IsNullOrWhiteSpace(p.Value))
                        c.Names[id] = p.Value;
                // Before NamesV=2 the two heater names lived at keys 20/21; those ids are now the DEW Switch switches.
                if (I("NamesV", 1) < 2)
                    for (int h = 0; h < 2; h++)
                        if (c.Names.TryGetValue(20 + h, out var old)) { c.Names.Remove(20 + h); if (!c.Names.ContainsKey(100 + h)) c.Names[100 + h] = old; }
            }
            catch { /* corrupt file: run on defaults */ }
        }

        private static int Num(int m) => m < 0 ? 0 : m > 2 ? 2 : m;

        public void Save()
        {
            lock (_lk)
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    var c = Current; var sb = new StringBuilder();
                    sb.AppendLine("; Gemini Power & Data Hubs Advanced 3 - ASCOM driver settings (edited by the driver's Setup window)");
                    sb.AppendLine("Port=" + c.Port);
                    sb.AppendLine("AutoSearch=" + (c.AutoSearch ? 1 : 0));
                    sb.AppendLine("NamesV=2");
                    sb.AppendLine("Trace=" + (c.Trace ? 1 : 0));
                    sb.AppendLine("LogCsv=" + (c.LogCsv ? 1 : 0));
                    sb.AppendLine("LogCsvSeconds=" + c.LogCsvSeconds.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("Fahrenheit=" + (c.Fahrenheit ? 1 : 0));
                    sb.AppendLine("ShowStatusWindow=" + (c.ShowStatusWindow ? 1 : 0));
                    sb.AppendLine("AlwaysOnTop=" + (c.AlwaysOnTop ? 1 : 0));
                    sb.AppendLine("HideOnClose=" + (c.HideOnClose ? 1 : 0));
                    sb.AppendLine("AppHideOnClose=" + (c.AppHideOnClose ? 1 : 0));
                    if (c.WindowX != int.MinValue) { sb.AppendLine("WindowX=" + c.WindowX.ToString(CultureInfo.InvariantCulture)); sb.AppendLine("WindowY=" + c.WindowY.ToString(CultureInfo.InvariantCulture)); }
                    sb.AppendLine("Dtr=" + (c.Dtr ? 1 : 0));
                    sb.AppendLine("Rts=" + (c.Rts ? 1 : 0));
                    sb.AppendLine("RestoreOnReconnect=" + (c.RestoreOnReconnect ? 1 : 0));
                    sb.AppendLine("DewSensorFallback=" + (c.DewSensorFallback ? 1 : 0));
                    sb.AppendLine("DewFallbackDelaySec=" + c.DewFallbackDelaySec.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewFallbackPercent=" + c.DewFallbackPercent.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewMode1=" + c.DewModes[0].ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewMode2=" + c.DewModes[1].ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewManual1=" + c.DewManual[0].ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewManual2=" + c.DewManual[1].ToString(CultureInfo.InvariantCulture));
                    if (c.Locked.Count > 0) sb.AppendLine("Locked=" + string.Join(",", c.Locked.OrderBy(k => k).Select(k => k.ToString(CultureInfo.InvariantCulture))));
                    foreach (var n in c.Names.OrderBy(k => k.Key))
                        if (!string.IsNullOrWhiteSpace(n.Value))
                            sb.AppendLine("Name." + n.Key.ToString(CultureInfo.InvariantCulture) + "=" + n.Value.Replace("\r", " ").Replace("\n", " "));
                    var tmp = FilePath + ".tmp";
                    File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                    if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                }
                catch { /* read-only profile: keep running on in-memory settings */ }
            }
        }
    }

    /// <summary>Log to %LOCALAPPDATA%\GeminiHubAscom\logs; per-frame lines only when Trace is on.</summary>
    internal sealed class DriverLog : IHubLog
    {
        private readonly FileHubLog _file; private readonly Func<bool> _trace;
        public DriverLog(string dir, Func<bool> trace) { _file = new FileHubLog(dir, "driver"); _trace = trace; }
        public void Debug(string m) { _file.IncludeDebug = _trace(); _file.Debug(m); }
        public void Info(string m) => _file.Info(m);
        public void Warn(string m) => _file.Warn(m);
    }

    /// <summary>
    /// Process-wide state shared by the Switch and ObservingConditions COM objects so the one serial port is
    /// opened once per process (when the first client connects) and closed when the last one disconnects.
    /// </summary>
    internal static class DriverHost
    {
        private static readonly object Lk = new object();
        private static IniSettingsStore? _store;
        private static HubService? _hub;
        private static DriverLog? _log;
        private static int _connected;
        /// <summary>True in the standalone app: the app owns the window, so the driver's own status window never opens.</summary>
        public static bool Standalone;

        public static IniSettingsStore Store { get { Init(); return _store!; } }
        public static HubService Hub { get { Init(); return _hub!; } }
        public static IHubLog Log { get { Init(); return _log!; } }
        public static HubSettings Settings => Store.Current;

        private static void Init()
        {
            lock (Lk)
            {
                if (_hub != null) return;
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Edition.DataFolder);
                _store = new IniSettingsStore(dir);
                _log = new DriverLog(Path.Combine(dir, "logs"), () => _store.Current.Trace);
                _hub = new HubService(_store, _log)
                {
                    NoPortMessage = Standalone
                        ? L.T("No COM port selected. Open Settings.", "未选择 COM 端口。请打开设置。")
                        : L.T("No COM port is selected. Open the driver's Setup window (ASCOM Chooser > Properties) and choose the hub's COM port.", "未选择 COM 端口。请打开驱动的设置窗口（ASCOM 选择器 > 属性）并选择集线器的 COM 端口。")
                };
                try
                {
                    AppDomain.CurrentDomain.UnhandledException += (o, e) =>
                    {
                        try { _log!.Warn("UNHANDLED " + (e.IsTerminating ? "(fatal) " : "") + e.ExceptionObject); } catch { }
                    };
                    TaskScheduler.UnobservedTaskException += (o, e) => { try { _log!.Warn("Unobserved task error: " + e.Exception); } catch { } };
                }
                catch { }
                // Safety net: whatever way the process ends (NINA closed, app killed from Task Manager is not catchable),
                // close the COM port so the next program can open it.
                try
                {
                    AppDomain.CurrentDomain.ProcessExit += (o, e) => Shutdown();
                    AppDomain.CurrentDomain.DomainUnload += (o, e) => Shutdown();
                }
                catch { }
                _log.Info("Driver loaded, process " + System.Diagnostics.Process.GetCurrentProcess().ProcessName);
            }
        }

        /// <summary>One client connects. Opens the port on the first one. Blocks until the hub answers.</summary>
        public static void Connect()
        {
            var hub = Hub; var s = Settings;
            Log.Info("Connect: start (port '" + s.Port + "', autosearch " + s.AutoSearch + ")");
            lock (Lk)
            {
                if (_connected == 0) ResolvePort(s);
            }
            Log.Info("Connect: opening link on '" + s.Port + "'");
            hub.Acquire();   // throws HubException when no port is configured
            if (!hub.WaitForLinkAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult())
            {
                Log.Warn("Connect: no answer from the hub");
                string why = hub.LastError ?? L.T("no response", "无响应");
                hub.Release();
                throw new HubException(L.T("The hub did not answer on " + s.Port + " (" + why + "). " +
                    "Check the COM port in Setup and that no other program (e.g. the vendor tool) has it open.",
                    "集线器在 " + s.Port + " 上没有响应（" + why + "）。请在设置中检查 COM 端口，并确认没有其他程序（例如厂商工具）占用该端口。"));
            }
            lock (Lk) { _connected++; }
            Log.Info("Connect: link is up");
            StatusWindow.OnClientConnected();
            Log.Info("Connect: done");
        }

        /// <summary>Standalone app: open the link and return at once. The link supervisor keeps (re)connecting by itself.</summary>
        public static void ConnectNoWait()
        {
            var hub = Hub; var s = Settings;
            Log.Info("Connect (app): port '" + s.Port + "', autosearch " + s.AutoSearch);
            lock (Lk) { if (_connected == 0) ResolvePort(s); }
            hub.Acquire();   // throws HubException when no port is configured
            lock (Lk) { _connected++; }
        }

        /// <summary>Force-close the COM port now, whatever the client count. Safe to call more than once.</summary>
        public static void Shutdown()
        {
            HubService? hub; lock (Lk) { hub = _hub; _connected = 0; }
            if (hub == null) return;
            try { hub.Dispose(); } catch (Exception ex) { try { _log?.Warn("Shutdown: " + ex.Message); } catch { } }
        }

        public static void Disconnect()
        {
            bool last;
            lock (Lk) { if (_connected > 0) _connected--; last = _connected == 0; }
            if (last) StatusWindow.OnLastClientDisconnected();
            Hub.Release();
        }

        private static void ResolvePort(HubSettings s)
        {
            if (!s.AutoSearch && !string.IsNullOrWhiteSpace(s.Port)) return;
            if (!s.AutoSearch)   // no port and no auto search: let HubService produce the standard message
                return;
            // A configured port that exists is used as it is: probing it first only delays the connect (and fails
            // when another program already has it open). Searching is for a missing or unset port.
            if (!string.IsNullOrWhiteSpace(s.Port) &&
                SerialPort.GetPortNames().Any(p => string.Equals(p, s.Port, StringComparison.OrdinalIgnoreCase))) return;
            var ports = new List<string>();
            if (!string.IsNullOrWhiteSpace(s.Port)) ports.Add(s.Port);
            ports.AddRange(SerialPort.GetPortNames().Where(p => !ports.Contains(p)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
            Log.Info("AutoSearch over " + string.Join(",", ports));
            var found = PortFinder.Find(ports, s.Dtr, s.Rts, p => Log.Info("AutoSearch probing " + p));
            Log.Info("AutoSearch result: " + (found ?? "none"));
            if (found == null)
                throw new HubException(L.T("No Gemini hub found on any COM port (", "未在任何 COM 端口找到 Gemini 集线器（") + string.Join(", ", ports) + L.T(").", "）。"));
            if (!string.Equals(found, s.Port, StringComparison.OrdinalIgnoreCase))
            {
                Log.Info("AutoSearch found hub on " + found);
                s.Port = found; Store.Save(); Hub.Restart();
            }
        }

        /// <summary>Called after Setup OK: save, and reconnect if the link options changed.</summary>
        public static void ApplySettings(string oldPort, bool oldDtr, bool oldRts)
        {
            Store.Save();
            var s = Settings;
            if (Hub.Running && (!string.Equals(oldPort, s.Port, StringComparison.OrdinalIgnoreCase) || oldDtr != s.Dtr || oldRts != s.Rts))
                Hub.Restart();
            StatusWindow.OnSettingsChanged();
        }
    }
}
