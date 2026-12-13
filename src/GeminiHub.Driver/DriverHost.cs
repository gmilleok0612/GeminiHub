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
                double Dbl(string k, double d) => kv.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && !double.IsNaN(n) && !double.IsInfinity(n) ? n : d;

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
                c.DewRiskSound = B("DewRiskSound", true);
                c.ShowEnvGraph = B("ShowEnvGraph", false);
                c.EnvGraphHidden = I("EnvGraphHidden", 0);
                c.EnvGraphSpanMin = I("EnvGraphSpanMin", 60);
                c.RedMode = B("RedMode", false);
                c.WindowX = I("WindowX", int.MinValue); c.WindowY = I("WindowY", int.MinValue);
                c.Dtr = B("Dtr", true); c.Rts = B("Rts", true);
                c.RestoreOnReconnect = B("RestoreOnReconnect", true);
                c.DewWarnMarginC = Math.Max(0.1, Math.Min(5.0, Dbl("DewWarnMarginC", 1.0 / 1.8)));
                c.DewSensorFallback = B("DewSensorFallback", true);
                c.DewFallbackDelaySec = Math.Max(1, I("DewFallbackDelaySec", 20));
                c.DewFallbackPercent = I("DewFallbackPercent", -1);
                c.DewModes = new[] { Num(I("DewMode1", 0)), Num(I("DewMode2", 0)) };
                c.DewManual = new[] { Math.Max(-1, Math.Min(100, I("DewManual1", -1))), Math.Max(-1, Math.Min(100, I("DewManual2", -1))) };
                c.DewSmartMode = new[] { Math.Max(0, Math.Min(2, I("DewSmartMode1", 0))), Math.Max(0, Math.Min(2, I("DewSmartMode2", 0))) };
                c.DewAutoEngine = new[] { kv.ContainsKey("DewAutoEngine1") ? Math.Max(0, Math.Min(2, I("DewAutoEngine1", 0))) : c.DewSmartMode[0], kv.ContainsKey("DewAutoEngine2") ? Math.Max(0, Math.Min(2, I("DewAutoEngine2", 0))) : c.DewSmartMode[1] };   // older files: AUTO uses what DewSmart was set to
                c.DewSmartTarget = new[] { Math.Max(0, Math.Min(15, Dbl("DewSmartTarget1", 2.5))), Math.Max(0, Math.Min(15, Dbl("DewSmartTarget2", 2.5))) };
                c.DewSmartMaxPct = new[] { Math.Max(0, Math.Min(100, I("DewSmartMax1", 80))), Math.Max(0, Math.Min(100, I("DewSmartMax2", 80))) };
                c.DewSmartRef = new[] { Math.Max(0, Math.Min(1, I("DewSmartRef1", 0))), Math.Max(0, Math.Min(1, I("DewSmartRef2", 0))) };
                c.DewSmartCeilAbsC = new[] { Math.Max(0, Math.Min(80, Dbl("DewSmartAbs1", 0))), Math.Max(0, Math.Min(80, Dbl("DewSmartAbs2", 0))) };
                c.DewSmartCeilAboveAmbC = new[] { Math.Max(0, Math.Min(40, Dbl("DewSmartCeil1", 5.5))), Math.Max(0, Math.Min(40, Dbl("DewSmartCeil2", 5.5))) };
                c.DewSmartPending = new[] { Math.Max(-1, Math.Min(100, Dbl("DewSmartPending1", -1))), Math.Max(-1, Math.Min(100, Dbl("DewSmartPending2", -1))) };
                c.DewSmartBaseline = new[] { Math.Max(0, Math.Min(100, Dbl("DewSmartBaseline1", 0))), Math.Max(0, Math.Min(100, Dbl("DewSmartBaseline2", 0))) };
                c.DewProfileActive = new[] { S("DewProfileActive1", "").Trim(), S("DewProfileActive2", "").Trim() };
                for (int n = 1; n <= 40; n++)
                {
                    var raw = S("Profile." + n, ""); if (raw.Length == 0) continue;
                    var f = raw.Split('|'); if (f.Length < 7 || f[0].Trim().Length == 0) continue;
                    double D(int k, double d) { double v; return double.TryParse(f[k], NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : d; }
                    c.DewProfiles.Add(new DewProfile { Name = f[0].Trim(), Target = Math.Max(0, Math.Min(15, D(1, 2.5))), Ref = D(2, 0) >= 1 ? 1 : 0, MaxPct = (int)Math.Max(0, Math.Min(100, D(3, 80))),
                        CeilAboveAmbC = Math.Max(0, Math.Min(40, D(4, 5.5))), CeilAbsC = Math.Max(0, Math.Min(80, D(5, 0))), Baseline = Math.Max(0, Math.Min(100, D(6, 0))), Frozen = f.Length > 7 && f[7].Trim() == "1" });
                }
                c.DewSmartKp = Math.Max(0.5, Math.Min(100, Dbl("DewSmartKp", 30)));
                c.DewSmartTiSec = Math.Max(60, Math.Min(36000, Dbl("DewSmartTiSec", 300)));
                c.DewSmartTdSec = Math.Max(0, Math.Min(1800, Dbl("DewSmartTdSec", 0)));
                if (c.DewSmartKp == 10 && c.DewSmartTiSec == 1200 && c.DewSmartTdSec == 120) { c.DewSmartKp = 20; c.DewSmartTiSec = 600; c.DewSmartTdSec = 0; }   // 2.9.0 untuned defaults -> 2.9.1 tuned
                if (c.DewSmartKp == 20 && c.DewSmartTiSec == 600 && c.DewSmartTdSec == 0) { c.DewSmartKp = 30; c.DewSmartTiSec = 300; }   // 2.9.1 defaults -> 2.9.16 (smaller shortfall below the target while the night worsens)
                c.DewSmartIntervalSec = Math.Max(10, Math.Min(300, I("DewSmartIntervalSec", 30)));
                c.DewSmartStaleSec = Math.Max(20, Math.Min(600, I("DewSmartStaleSec", 60)));
                c.BenchAmbientC = Math.Max(-40, Math.Min(50, Dbl("BenchAmbientC", 10)));
                c.BenchFallCPerHour = Math.Max(-5, Math.Min(15, Dbl("BenchFallCPerHour", 1.7)));
                c.BenchFloorC = Math.Max(-60, Math.Min(50, Dbl("BenchFloorC", 2.2)));
                c.BenchHumidity = Math.Max(5, Math.Min(100, Dbl("BenchHumidity", 70)));
                c.BenchHumidityRisePerHour = Math.Max(-20, Math.Min(20, Dbl("BenchHumidityRise", 7.65)));
                c.BenchSpeed = Math.Max(1, Math.Min(60, Dbl("BenchSpeed", 10)));
                c.BenchHumiditySensor = B("BenchHumiditySensor", true); c.BenchLensSensor = B("BenchLensSensor", true);
                c.BenchLensBelowAirC = Math.Max(0, Math.Min(15, Dbl("BenchLensBelowAirC", 1.7)));
                c.BenchStrapRiseC = Math.Max(0, Math.Min(30, Dbl("BenchStrapRiseC", 4)));
                c.BenchGlassBelowProbeC = Math.Max(0, Math.Min(10, Dbl("BenchGlassBelowProbeC", 0)));
                c.BenchLagMinutes = Math.Max(0.5, Math.Min(60, Dbl("BenchLagMinutes", 6)));
                c.BenchDeadTimeSec = Math.Max(0, Math.Min(300, Dbl("BenchDeadTimeSec", 30)));
                c.BenchHeater = Math.Max(1, Math.Min(2, I("BenchHeater", 1)));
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
                    sb.AppendLine("DewRiskSound=" + (c.DewRiskSound ? 1 : 0));
                    sb.AppendLine("ShowEnvGraph=" + (c.ShowEnvGraph ? 1 : 0));
                    sb.AppendLine("EnvGraphHidden=" + c.EnvGraphHidden);
                    sb.AppendLine("EnvGraphSpanMin=" + c.EnvGraphSpanMin);
                    sb.AppendLine("RedMode=" + (c.RedMode ? 1 : 0));
                    if (c.WindowX != int.MinValue) { sb.AppendLine("WindowX=" + c.WindowX.ToString(CultureInfo.InvariantCulture)); sb.AppendLine("WindowY=" + c.WindowY.ToString(CultureInfo.InvariantCulture)); }
                    sb.AppendLine("Dtr=" + (c.Dtr ? 1 : 0));
                    sb.AppendLine("Rts=" + (c.Rts ? 1 : 0));
                    sb.AppendLine("RestoreOnReconnect=" + (c.RestoreOnReconnect ? 1 : 0));
                    sb.AppendLine("DewWarnMarginC=" + c.DewWarnMarginC.ToString("0.###", CultureInfo.InvariantCulture));
                    sb.AppendLine("DewSensorFallback=" + (c.DewSensorFallback ? 1 : 0));
                    sb.AppendLine("DewFallbackDelaySec=" + c.DewFallbackDelaySec.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewFallbackPercent=" + c.DewFallbackPercent.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewMode1=" + c.DewModes[0].ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewMode2=" + c.DewModes[1].ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewManual1=" + c.DewManual[0].ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewManual2=" + c.DewManual[1].ToString(CultureInfo.InvariantCulture));
                    for (int h = 0; h < 2; h++)
                    {
                        sb.AppendLine("DewAutoEngine" + (h + 1) + "=" + c.DewAutoEngine[h].ToString(CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartMode" + (h + 1) + "=" + c.DewSmartMode[h].ToString(CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartTarget" + (h + 1) + "=" + c.DewSmartTarget[h].ToString("0.0#", CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartMax" + (h + 1) + "=" + c.DewSmartMaxPct[h].ToString(CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartRef" + (h + 1) + "=" + c.DewSmartRef[h].ToString(CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartAbs" + (h + 1) + "=" + c.DewSmartCeilAbsC[h].ToString("0.0#", CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartCeil" + (h + 1) + "=" + c.DewSmartCeilAboveAmbC[h].ToString("0.0#", CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartPending" + (h + 1) + "=" + c.DewSmartPending[h].ToString("0.0", CultureInfo.InvariantCulture));
                        sb.AppendLine("DewSmartBaseline" + (h + 1) + "=" + c.DewSmartBaseline[h].ToString("0.0", CultureInfo.InvariantCulture));
                    }
                    sb.AppendLine("DewProfileActive1=" + (c.DewProfileActive[0] ?? ""));
                    sb.AppendLine("DewProfileActive2=" + (c.DewProfileActive[1] ?? ""));
                    for (int n = 0; n < c.DewProfiles.Count && n < 40; n++)
                    {
                        var pr = c.DewProfiles[n]; var ic = CultureInfo.InvariantCulture;
                        sb.AppendLine("Profile." + (n + 1) + "=" + pr.Name.Replace("|", " ").Replace("\r", " ").Replace("\n", " ") + "|" + pr.Target.ToString("0.0#", ic) + "|" + pr.Ref + "|" + pr.MaxPct + "|" + pr.CeilAboveAmbC.ToString("0.0#", ic) + "|" + pr.CeilAbsC.ToString("0.0#", ic) + "|" + pr.Baseline.ToString("0.0", ic) + "|" + (pr.Frozen ? "1" : "0"));
                    }
                    sb.AppendLine("DewSmartKp=" + c.DewSmartKp.ToString("0.0##", CultureInfo.InvariantCulture));
                    sb.AppendLine("DewSmartTiSec=" + c.DewSmartTiSec.ToString("0", CultureInfo.InvariantCulture));
                    sb.AppendLine("DewSmartTdSec=" + c.DewSmartTdSec.ToString("0", CultureInfo.InvariantCulture));
                    sb.AppendLine("DewSmartIntervalSec=" + c.DewSmartIntervalSec.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("DewSmartStaleSec=" + c.DewSmartStaleSec.ToString(CultureInfo.InvariantCulture));
                    foreach (var kv in new (string, double)[] { ("BenchAmbientC", c.BenchAmbientC), ("BenchFallCPerHour", c.BenchFallCPerHour), ("BenchFloorC", c.BenchFloorC), ("BenchHumidity", c.BenchHumidity), ("BenchHumidityRise", c.BenchHumidityRisePerHour), ("BenchSpeed", c.BenchSpeed), ("BenchLensBelowAirC", c.BenchLensBelowAirC), ("BenchStrapRiseC", c.BenchStrapRiseC), ("BenchGlassBelowProbeC", c.BenchGlassBelowProbeC), ("BenchLagMinutes", c.BenchLagMinutes), ("BenchDeadTimeSec", c.BenchDeadTimeSec) })
                        sb.AppendLine(kv.Item1 + "=" + kv.Item2.ToString("0.0##", CultureInfo.InvariantCulture));
                    sb.AppendLine("BenchHeater=" + c.BenchHeater.ToString(CultureInfo.InvariantCulture));
                    sb.AppendLine("BenchHumiditySensor=" + (c.BenchHumiditySensor ? "1" : "0")); sb.AppendLine("BenchLensSensor=" + (c.BenchLensSensor ? "1" : "0"));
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
        /// <summary>True while the process was started by COM for an ASCOM client and no user has opened the window yet.</summary>
        public static bool Embedded;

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
            if (s.BenchSimEnabled) return;   // the simulated hub needs no COM port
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
            if (Hub.Running && (!string.Equals(oldPort, s.EffectivePort, StringComparison.OrdinalIgnoreCase) || oldDtr != s.Dtr || oldRts != s.Rts))
                Hub.Restart();
            StatusWindow.OnSettingsChanged();
        }
    }
}
