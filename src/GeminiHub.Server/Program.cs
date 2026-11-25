using System.Text;
using GeminiHub.Core;
using GeminiHub.Server;
using Microsoft.Extensions.Logging;

// ---- CLI helpers that don't start the server -------------------------------------------------
if (args.Contains("--list-ports"))
{
    foreach (var p in System.IO.Ports.SerialPort.GetPortNames()) Console.WriteLine(p);
    return;
}
int pi = Array.IndexOf(args, "--probe");
if (pi >= 0)
{
    try { Probe.Run(pi + 1 < args.Length ? args[pi + 1] : "", !args.Contains("--no-dtr")); }
    catch (Exception ex) { Console.WriteLine($"Probe failed: {ex.Message}"); }
    return;
}

string Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : ""; }

var store = new SettingsStore();
if (Arg("--port") is { Length: > 0 } cliPort) store.Current.Port = cliPort;
if (int.TryParse(Arg("--http-port"), out var cliHttp)) store.Current.HttpPort = cliHttp;
if (args.Contains("--allow-remote")) store.Current.AllowRemote = true;
if (args.Contains("--no-dtr")) { store.Current.Dtr = false; store.Current.Rts = false; }

SimulatedHub? sim = null;
if (args.Contains("--simulate"))
{
    sim = new SimulatedHub { BootMs = 0 };
    store.Current.Port = sim.Url;
    Console.WriteLine($"Simulated hub at {sim.Url}");
}

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWindowsService(o => o.ServiceName = "GeminiHubAscom");
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
builder.Logging.AddProvider(new FileLogProvider(Path.Combine(store.Dir, "logs")));
builder.WebHost.ConfigureKestrel(k =>
{
    // Always listen on every interface: Alpaca clients connect to the address the discovery reply came from,
    // which is this PC's LAN address, not loopback. Remote machines are refused in middleware unless AllowRemote.
    k.ListenAnyIP(store.Current.HttpPort);
});
builder.Services.AddSingleton(store);
builder.Services.AddSingleton<HubService>(sp => new HubService(sp.GetRequiredService<SettingsStore>(),
    new LoggerAdapter(sp.GetRequiredService<ILoggerFactory>().CreateLogger("Hub"))) { NoPortMessage = $"No COM port configured. Open http://localhost:{store.Current.HttpPort}/ and choose the hub's port." });
builder.Services.AddSingleton<SwitchDevice>();
builder.Services.AddSingleton<ObservingConditionsDevice>();
builder.Services.AddHostedService<DiscoveryService>();

var app = builder.Build();
app.Use(async (ctx, next) =>
{
    if (!store.Current.AllowRemote && !LocalOnly.IsLocal(ctx.Connection.RemoteIpAddress))
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsync("Remote access is disabled (Settings > Allow other computers).");
        return;
    }
    await next();
});
var hub = app.Services.GetRequiredService<HubService>();
var devices = new List<AlpacaDevice>
{
    Alpaca.ForSwitch(app.Services.GetRequiredService<SwitchDevice>(), store.Current.SwitchUniqueId),
    Alpaca.ForConditions(app.Services.GetRequiredService<ObservingConditionsDevice>(), store.Current.ConditionsUniqueId),
};
Alpaca.Map(app, devices, store);
WebUi.Map(app, hub, store);

try { hub.StartIfHolding(); } catch (Exception ex) { app.Logger.LogWarning("{Msg}", ex.Message); }
app.Lifetime.ApplicationStopping.Register(() => { hub.Dispose(); sim?.Dispose(); });
app.Logger.LogInformation("Gemini Hub server on port {P} ({Scope}); config {Dir}", store.Current.HttpPort,
    store.Current.AllowRemote ? "all interfaces" : "localhost only", store.Dir);
app.Run();

// ------------------------------------------------------------------------------------------------
static class Probe
{
    /// <summary>Raw dump of what the hub says, independent of the parser. Send the output back if anything misbehaves.</summary>
    public static void Run(string port, bool dtr = true)
    {
        if (string.IsNullOrWhiteSpace(port)) { Console.WriteLine("usage: GeminiHubServer --probe COM5 [--no-dtr]"); return; }
        Console.WriteLine($"Opening {port} at {HubProtocol.BaudRate} 8N1 (DTR+RTS {(dtr ? "on" : "off")}) …");
        using var t = TransportFactory.Open(port, dtr, dtr);
        Console.WriteLine("Waiting 2.5 s for the hub to boot …");
        Dump(t, 2500, "(boot)");
        foreach (var cmd in new[] { HubProtocol.CmdIdentify, HubProtocol.CmdVersion, HubProtocol.CmdStatus, HubProtocol.CmdStatus })
        {
            Console.WriteLine($"\n> {cmd}");
            t.Write(Encoding.ASCII.GetBytes(cmd + "\n"));
            Dump(t, 1500, "<");
        }
        Console.WriteLine("\nListening 8 s for unsolicited frames …");
        Dump(t, 8000, "<");
    }

    private static void Dump(ITransport t, int ms, string label)
    {
        var end = Environment.TickCount64 + ms; var buf = new byte[256]; var sb = new StringBuilder();
        while (Environment.TickCount64 < end)
        {
            int n = t.Read(buf);
            for (int i = 0; i < n; i++)
            {
                char c = (char)buf[i];
                if (c == '#') { sb.Append('#'); Console.WriteLine($"{label} {Escape(sb.ToString())}"); sb.Clear(); }
                else sb.Append(c);
            }
        }
        if (sb.Length > 0) Console.WriteLine($"{label} (partial) {Escape(sb.ToString())}");
    }

    private static string Escape(string s) =>
        string.Concat(s.Select(c => c is >= ' ' and < '\x7f' ? c.ToString() : $"\\x{(int)c:x2}"));
}

sealed class FileLogProvider : ILoggerProvider
{
    private readonly string _dir; private readonly object _lk = new();
    public FileLogProvider(string dir) { _dir = dir; try { Directory.CreateDirectory(dir); } catch { } }
    public ILogger CreateLogger(string c) => new L(this, c);
    public void Dispose() { }
    private sealed class L : ILogger
    {
        private readonly FileLogProvider _p; private readonly string _c;
        public L(FileLogProvider p, string c) { _p = p; _c = c; }
        public IDisposable? BeginScope<T>(T s) where T : notnull => null;
        public bool IsEnabled(LogLevel l) => l >= LogLevel.Information;
        public void Log<T>(LogLevel l, EventId e, T s, Exception? ex, Func<T, Exception?, string> f)
        {
            if (!IsEnabled(l)) return;
            try
            {
                lock (_p._lk)
                    File.AppendAllText(Path.Combine(_p._dir, $"hub-{DateTime.Now:yyyyMMdd}.log"),
                        $"{DateTime.Now:HH:mm:ss.fff} {l,-11} {_c.Split('.').Last()}: {f(s, ex)}{(ex != null ? " " + ex.Message : "")}\n");
            }
            catch { }
        }
    }
}

sealed class LoggerAdapter : GeminiHub.Core.IHubLog
{
    private readonly ILogger _l; public LoggerAdapter(ILogger l) => _l = l;
    public void Debug(string m) => _l.LogDebug("{M}", m);
    public void Info(string m) => _l.LogInformation("{M}", m);
    public void Warn(string m) => _l.LogWarning("{M}", m);
}
