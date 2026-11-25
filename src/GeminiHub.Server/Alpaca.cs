using GeminiHub.Core;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using ASCOM;
using ASCOM.Common.DeviceInterfaces;

namespace GeminiHub.Server;

public sealed class BadRequest : Exception { public BadRequest(string m) : base(m) { } }

/// <summary>Case-insensitive view of the query string (GET) or form body (PUT).</summary>
public sealed class Req
{
    private readonly Dictionary<string, string> _p = new(StringComparer.OrdinalIgnoreCase);
    public Req(IEnumerable<KeyValuePair<string, Microsoft.Extensions.Primitives.StringValues>> kv)
    {
        foreach (var k in kv) _p[k.Key] = k.Value.ToString();
    }
    public string Str(string n) => _p.TryGetValue(n, out var v) ? v : throw new BadRequest($"Missing parameter '{n}'");
    public short Id() => short.TryParse(Str("Id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : throw new BadRequest("Id is not an integer");
    public double Dbl(string n) => double.TryParse(Str(n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : throw new BadRequest($"{n} is not a number");
    public bool Bool(string n) => bool.TryParse(Str(n), out var v) ? v : throw new BadRequest($"{n} must be True or False");
    public uint ClientTx => _p.TryGetValue("ClientTransactionID", out var s) && uint.TryParse(s, out var v) ? v : 0;
}

public sealed class AlpacaDevice
{
    public required string Type { get; init; }
    public required int Number { get; init; }
    public required string Name { get; init; }
    public required Guid UniqueId { get; init; }
    public required Dictionary<string, Func<Req, object?>> Get { get; init; }
    public required Dictionary<string, Func<Req, object?>> Put { get; init; }
}

public static class Alpaca
{
    public static readonly object Void = new();
    private static long _serverTx;
    private static readonly JsonSerializerOptions J = new() { PropertyNamingPolicy = null };

    public static AlpacaDevice ForSwitch(SwitchDevice d, Guid uid)
    {
        var g = Common(d); var p = CommonPut(d);
        g["maxswitch"] = _ => d.MaxSwitch;
        g["canwrite"] = r => d.CanWrite(r.Id());
        g["getswitch"] = r => d.GetSwitch(r.Id());
        g["getswitchdescription"] = r => d.GetSwitchDescription(r.Id());
        g["getswitchname"] = r => d.GetSwitchName(r.Id());
        g["getswitchvalue"] = r => d.GetSwitchValue(r.Id());
        g["minswitchvalue"] = r => d.MinSwitchValue(r.Id());
        g["maxswitchvalue"] = r => d.MaxSwitchValue(r.Id());
        g["switchstep"] = r => d.SwitchStep(r.Id());
        g["canasync"] = r => d.CanAsync(r.Id());
        g["statechangecomplete"] = r => d.StateChangeComplete(r.Id());
        p["setswitch"] = r => { d.SetSwitch(r.Id(), r.Bool("State")); return Void; };
        p["setswitchvalue"] = r => { d.SetSwitchValue(r.Id(), r.Dbl("Value")); return Void; };
        p["setswitchname"] = r => { d.SetSwitchName(r.Id(), r.Str("Name")); return Void; };
        p["setasync"] = r => { d.SetAsync(r.Id(), r.Bool("State")); return Void; };
        p["setasyncvalue"] = r => { d.SetAsyncValue(r.Id(), r.Dbl("Value")); return Void; };
        p["cancelasync"] = r => { d.CancelAsync(r.Id()); return Void; };
        return new AlpacaDevice { Type = "switch", Number = 0, Name = d.Name, UniqueId = uid, Get = g, Put = p };
    }

    public static AlpacaDevice ForConditions(ObservingConditionsDevice d, Guid uid)
    {
        var g = Common(d); var p = CommonPut(d);
        g["averageperiod"] = _ => d.AveragePeriod;
        g["cloudcover"] = _ => d.CloudCover;
        g["dewpoint"] = _ => d.DewPoint;
        g["humidity"] = _ => d.Humidity;
        g["pressure"] = _ => d.Pressure;
        g["rainrate"] = _ => d.RainRate;
        g["skybrightness"] = _ => d.SkyBrightness;
        g["skyquality"] = _ => d.SkyQuality;
        g["skytemperature"] = _ => d.SkyTemperature;
        g["starfwhm"] = _ => d.StarFWHM;
        g["temperature"] = _ => d.Temperature;
        g["winddirection"] = _ => d.WindDirection;
        g["windgust"] = _ => d.WindGust;
        g["windspeed"] = _ => d.WindSpeed;
        g["sensordescription"] = r => d.SensorDescription(r.Str("SensorName"));
        g["timesincelastupdate"] = r => d.TimeSinceLastUpdate(r.Str("SensorName"));
        p["averageperiod"] = r => { d.AveragePeriod = r.Dbl("AveragePeriod"); return Void; };
        p["refresh"] = _ => { d.Refresh(); return Void; };
        return new AlpacaDevice { Type = "observingconditions", Number = 0, Name = d.Name, UniqueId = uid, Get = g, Put = p };
    }

    private static Dictionary<string, Func<Req, object?>> Common(HubDeviceBase d) => new()
    {
        ["connected"] = _ => d.Connected,
        ["connecting"] = _ => d.Connecting,
        ["description"] = _ => d.Description,
        ["devicestate"] = _ => d.DeviceState.Select(s => new { s.Name, s.Value }).ToList(),
        ["driverinfo"] = _ => d.DriverInfo,
        ["driverversion"] = _ => d.DriverVersion,
        ["interfaceversion"] = _ => (int)d.InterfaceVersion,
        ["name"] = _ => d.Name,
        ["supportedactions"] = _ => d.SupportedActions,
    };

    private static Dictionary<string, Func<Req, object?>> CommonPut(HubDeviceBase d) => new()
    {
        ["connected"] = r => { d.Connected = r.Bool("Connected"); return Void; },
        ["connect"] = _ => { d.Connect(); return Void; },
        ["disconnect"] = _ => { d.Disconnect(); return Void; },
        ["action"] = r => d.Action(r.Str("Action"), r.Str("Parameters")),
        ["commandblind"] = r => { d.CommandBlind(r.Str("Command"), r.Bool("Raw")); return Void; },
        ["commandbool"] = r => d.CommandBool(r.Str("Command"), r.Bool("Raw")),
        ["commandstring"] = r => d.CommandString(r.Str("Command"), r.Bool("Raw")),
    };

    public static async Task Respond(HttpContext ctx, uint clientTx, Func<object?> work)
    {
        var body = new Dictionary<string, object?>();
        int status = 200;
        try
        {
            var v = work();
            if (!ReferenceEquals(v, Void)) body["Value"] = v;
            body["ErrorNumber"] = 0;
            body["ErrorMessage"] = "";
        }
        catch (BadRequest b)
        {
            ctx.Response.StatusCode = 400;
            await ctx.Response.WriteAsync(b.Message);
            return;
        }
        catch (DriverException ex)
        {
            // ASCOM exceptions carry COM HRESULTs (0x80040400+); Alpaca error numbers are the low 16 bits (0x400+).
            body["ErrorNumber"] = (ex.Number & unchecked((int)0xFFFF0000)) == unchecked((int)0x80040000) ? ex.Number & 0xFFFF : ex.Number;
            body["ErrorMessage"] = ex.Message;
        }
        catch (HubNotConnectedException ex)
        {
            body["ErrorNumber"] = 0x407;
            body["ErrorMessage"] = ex.Message;
        }
        catch (Exception ex)
        {
            body["ErrorNumber"] = 0x500;
            body["ErrorMessage"] = ex.Message;
        }
        body["ClientTransactionID"] = clientTx;
        body["ServerTransactionID"] = Interlocked.Increment(ref _serverTx);
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json; charset=utf-8";
        await ctx.Response.WriteAsync(JsonSerializer.Serialize(body, J));
    }

    public static void Map(WebApplication app, IReadOnlyList<AlpacaDevice> devices, SettingsStore store)
    {
        app.MapGet("/management/apiversions", ctx => Respond(ctx, ClientTx(ctx), () => new[] { 1 }));
        app.MapGet("/management/v1/description", ctx => Respond(ctx, ClientTx(ctx), () => new
        {
            ServerName = "Gemini Power & Data Hubs Alpaca Server",
            Manufacturer = "Community",
            ManufacturerVersion = "1.0.0",
            Location = Environment.MachineName,
        }));
        app.MapGet("/management/v1/configureddevices", ctx => Respond(ctx, ClientTx(ctx), () =>
            devices.Select(d => new
            {
                DeviceName = d.Name,
                DeviceType = d.Type == "switch" ? "Switch" : "ObservingConditions",
                DeviceNumber = d.Number,
                UniqueID = d.UniqueId.ToString(),
            }).ToList()));

        app.MapMethods("/api/v1/{type}/{num:int}/{method}", new[] { "GET", "PUT" },
            async (HttpContext ctx, string type, int num, string method) =>
            {
                var dev = devices.FirstOrDefault(d => d.Type == type.ToLowerInvariant() && d.Number == num);
                if (dev == null) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsync("Unknown device"); return; }
                bool put = HttpMethods.IsPut(ctx.Request.Method);
                Req req = put && ctx.Request.HasFormContentType
                    ? new Req((await ctx.Request.ReadFormAsync()).Select(kv => kv))
                    : new Req(ctx.Request.Query);
                var table = put ? dev.Put : dev.Get;
                if (!table.TryGetValue(method.ToLowerInvariant(), out var fn))
                { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsync("Unknown method"); return; }
                await Respond(ctx, req.ClientTx, () => fn(req));
            });

        // Alpaca requires per-device setup pages; they all lead to the single setup UI.
        app.MapGet("/setup", ctx => { ctx.Response.Redirect("/"); return Task.CompletedTask; });
        app.MapGet("/setup/v1/{type}/{num:int}/setup", ctx => { ctx.Response.Redirect("/"); return Task.CompletedTask; });
    }

    private static uint ClientTx(HttpContext c) =>
        uint.TryParse(c.Request.Query["ClientTransactionID"], out var v) ? v : 0;
}

/// <summary>Answers Alpaca UDP discovery ("alpacadiscovery1" on port 32227).</summary>
public sealed class DiscoveryService : BackgroundService
{
    private readonly SettingsStore _store;
    private readonly ILogger<DiscoveryService> _log;
    public DiscoveryService(SettingsStore s, ILogger<DiscoveryService> l) { _store = s; _log = l; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        UdpClient udp;
        try
        {
            udp = new UdpClient(AddressFamily.InterNetwork) { ExclusiveAddressUse = false };
            udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            udp.Client.Bind(new IPEndPoint(IPAddress.Any, 32227));
        }
        catch (Exception ex)
        {
            _log.LogWarning("Alpaca discovery unavailable (UDP 32227): {Msg}", ex.Message);
            return;
        }
        using (udp)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var r = await udp.ReceiveAsync(ct);
                    var text = Encoding.ASCII.GetString(r.Buffer).Trim();
                    if (!text.StartsWith("alpacadiscovery1", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!_store.Current.AllowRemote && !LocalOnly.IsLocal(r.RemoteEndPoint.Address)) continue;
                    var reply = Encoding.ASCII.GetBytes($"{{\"AlpacaPort\":{_store.Current.HttpPort}}}");
                    await udp.SendAsync(reply, reply.Length, r.RemoteEndPoint);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { _log.LogDebug("Discovery: {Msg}", ex.Message); }
            }
        }
    }
}

/// <summary>True for loopback and for any address that belongs to this machine.</summary>
public static class LocalOnly
{
    public static bool IsLocal(IPAddress? a)
    {
        if (a == null) return true;
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        try
        {
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
                foreach (var u in nic.GetIPProperties().UnicastAddresses)
                {
                    var l = u.Address.IsIPv4MappedToIPv6 ? u.Address.MapToIPv4() : u.Address;
                    if (l.Equals(a)) return true;
                }
        }
        catch { }
        return false;
    }
}
