using System.IO.Ports;
using System.Text.Json;
using GeminiHub.Core;

namespace GeminiHub.Server;

/// <summary>Small local control/setup page plus its JSON API (separate from the Alpaca API).</summary>
public static class WebUi
{
    private static readonly string[] Default =
    {
        "USB A","USB B","USB C","USB D","USB E","USB F","DC1","DC2","DC3","DC4","DC5","DEW6","DEW7"
    };

    public static void Map(WebApplication app, HubService hub, SettingsStore store)
    {
        app.MapGet("/", () => Results.Content(Html, "text/html; charset=utf-8"));

        app.MapGet("/ui/ports", () => SerialPort.GetPortNames().OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray());

        app.MapGet("/ui/status", () =>
        {
            var s = hub.Status; var cfg = hub.Settings;
            string Nm(int id) => cfg.Names.TryGetValue(id, out var n) && !string.IsNullOrWhiteSpace(n) ? n : Default[id];
            var outputs = new List<object>();
            for (int id = 0; id <= 10; id++)
            {
                int ch = id <= 5 ? 6 + id : id - 5;
                outputs.Add(new { id, ch, name = Nm(id), on = s == null ? (bool?)null : HubService.ChannelOn(s, ch), canWrite = id != 6 });
            }
            return new
            {
                link = hub.LinkUp, running = hub.Running, port = cfg.Port, firmware = hub.Firmware, error = hub.LastError,
                outputs,
                heaters = new[] { 1, 2 }.Select(h => new
                {
                    heater = h, id = 10 + h, name = Nm(10 + h),
                    mode = (int)hub.GetDewMode(h),
                    value = s == null ? (double?)null : hub.GetDewValue(h, s),
                    fallback = hub.DewFallbackActive(h),
                }),
                sensors = s == null ? null : new
                {
                    aht = s.AhtPresent, ds = s.DsPresent,
                    ambient = Num(s.AmbientTempC), humidity = Num(s.HumidityPct), dewPoint = Num(s.DewPointC), lens = Num(s.LensTempC),
                    volts = s.Volts, amps = s.Amps, watts = s.Watts, ageSec = (DateTime.UtcNow - s.ReceivedUtc).TotalSeconds,
                },
                settings = new
                {
                    cfg.Port, cfg.HttpPort, cfg.AllowRemote, cfg.Fahrenheit, cfg.HoldPortOpen, cfg.RestoreOnReconnect,
                    cfg.DewSensorFallback, cfg.DewFallbackDelaySec, cfg.DewFallbackPercent,
                },
            };
        });

        app.MapPost("/ui/channel", (ChannelBody b) =>
        {
            if (b.Ch < 2 || b.Ch > 11) return Results.BadRequest("channel 2..11");
            try { hub.SetChannel(b.Ch, b.On); return Results.Ok(); }
            catch (Exception ex) { return Results.Problem(ex.Message); }
        });

        app.MapPost("/ui/dew", (DewBody b) =>
        {
            if (b.Heater is < 1 or > 2) return Results.BadRequest("heater 1..2");
            try
            {
                if (b.Mode is int m) hub.SetDewMode(b.Heater, (DewMode)Math.Clamp(m, 0, 2));
                if (b.Value is double v) hub.SetDewValue(b.Heater, Math.Clamp(v, 0, 100));
                return Results.Ok();
            }
            catch (Exception ex) { return Results.Problem(ex.Message); }
        });

        app.MapPost("/ui/unit", (UnitBody b) =>
        {
            hub.Settings.Fahrenheit = b.Fahrenheit;
            store.Save();
            return Results.Ok();
        });

        app.MapPost("/ui/name", (NameBody b) =>
        {
            if (b.Id is < 0 or > 19) return Results.BadRequest("id 0..19");
            if (string.IsNullOrWhiteSpace(b.Name)) hub.Settings.Names.Remove(b.Id);
            else hub.Settings.Names[b.Id] = b.Name.Trim();
            store.Save();
            return Results.Ok();
        });

        app.MapPost("/ui/settings", (SettingsBody b) =>
        {
            var c = hub.Settings;
            bool relink = c.Port != b.Port;
            c.Port = (b.Port ?? "").Trim();
            c.AllowRemote = b.AllowRemote; c.HoldPortOpen = b.HoldPortOpen; c.RestoreOnReconnect = b.RestoreOnReconnect;
            c.DewSensorFallback = b.DewSensorFallback;
            c.DewFallbackDelaySec = Math.Clamp(b.DewFallbackDelaySec, 5, 600);
            c.DewFallbackPercent = Math.Clamp(b.DewFallbackPercent, -1, 100);
            store.Save();
            if (relink) hub.Restart(); else if (c.HoldPortOpen) hub.StartIfHolding();
            return Results.Ok();
        });
    }

    private static double? Num(double d) => double.IsNaN(d) ? null : Math.Round(d, 1);

    public sealed record ChannelBody(int Ch, bool On);
    public sealed record DewBody(int Heater, int? Mode, double? Value);
    public sealed record UnitBody(bool Fahrenheit);
    public sealed record NameBody(int Id, string? Name);
    public sealed record SettingsBody(string? Port, bool AllowRemote, bool HoldPortOpen, bool RestoreOnReconnect,
        bool DewSensorFallback, int DewFallbackDelaySec, int DewFallbackPercent);

    private const string Html = """
<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Gemini Hub</title>
<style>
:root{--bg:#f4f5f7;--card:#fff;--fg:#1b1f24;--mut:#667085;--line:#d9dde3;--acc:#2563eb;--ok:#15803d;--bad:#b42318;--warn:#b54708}
@media(prefers-color-scheme:dark){:root{--bg:#0f1318;--card:#171c23;--fg:#e6e9ee;--mut:#9aa4b2;--line:#2a323d;--acc:#5b8def;--ok:#4ade80;--bad:#f97066;--warn:#fdb022}}
*{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.45 system-ui,Segoe UI,sans-serif}
main{max-width:920px;margin:0 auto;padding:16px}
header{display:flex;align-items:center;gap:12px;flex-wrap:wrap;margin-bottom:12px}
h1{font-size:18px;margin:0}h2{font-size:13px;margin:0 0 10px;color:var(--mut);text-transform:uppercase;letter-spacing:.05em}
.pill{padding:2px 10px;border-radius:99px;border:1px solid var(--line);font-size:12px}
.up{color:var(--ok);border-color:var(--ok)}.down{color:var(--bad);border-color:var(--bad)}
.card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:14px;margin-bottom:12px}
.grid{display:grid;gap:8px;grid-template-columns:repeat(auto-fill,minmax(130px,1fr))}
.m{display:flex;flex-direction:column}.m b{font-size:20px;font-variant-numeric:tabular-nums}.m span{color:var(--mut);font-size:12px}
button,select,input{font:inherit;color:inherit}
.t{padding:10px;border-radius:8px;border:1px solid var(--line);background:var(--bg);cursor:pointer;text-align:left}
.t.on{border-color:var(--ok);box-shadow:inset 3px 0 0 var(--ok)}.t[disabled]{opacity:.6;cursor:default}
.t small{display:block;color:var(--mut)}
.row{display:flex;gap:10px;align-items:center;flex-wrap:wrap;margin:6px 0}
.btn{padding:6px 12px;border-radius:8px;border:1px solid var(--acc);background:var(--acc);color:#fff;cursor:pointer}
select,input[type=number],input[type=text]{padding:5px 8px;border-radius:8px;border:1px solid var(--line);background:var(--bg)}
.warn{color:var(--warn)}.mut{color:var(--mut)}
</style></head><body><main>
<header><h1>Gemini Power &amp; Data Hub</h1><span id="link" class="pill down">connecting…</span><span id="meta" class="mut"></span><label class="mut" style="margin-left:auto">Units <select id="unit"><option value="C">°C</option><option value="F">°F</option></select></label></header>
<div id="err" class="card warn" hidden></div>
<section class="card"><h2>Power &amp; environment</h2><div class="grid" id="sens"></div></section>
<section class="card"><h2>Outputs <span class="mut" style="text-transform:none">(double-click a name to rename)</span></h2><div class="grid" id="outs"></div></section>
<section class="card"><h2>Dew heaters</h2><div id="dew"></div></section>
<section class="card"><h2>Settings</h2>
 <div class="row"><label>COM port <select id="port"></select></label><button class="btn" id="rescan" type="button">Rescan</button>
 <input id="portText" type="text" placeholder="or tcp://host:port" size="18"></div>
 <div class="row"><label><input type="checkbox" id="hold"> Keep port open with no client connected</label></div>
 <div class="row"><label><input type="checkbox" id="restore"> Restore outputs after the hub resets</label></div>
 <div class="row"><label><input type="checkbox" id="fb"> Dew sensor-loss fallback to Manual after
   <input type="number" id="fbs" min="5" max="600" style="width:70px"> s at <input type="number" id="fbp" min="-1" max="100" style="width:70px">% (-1 = hub's stored value)</label></div>
 <div class="row"><label><input type="checkbox" id="remote"> Allow other computers (no authentication; restart required)</label></div>
 <div class="row"><button class="btn" id="save" type="button">Save</button><span id="saved" class="mut"></span></div>
</section>
<p class="mut" id="foot"></p>
</main>
<script>
const $=id=>document.getElementById(id);
const post=(u,b)=>fetch(u,{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify(b)}).then(async r=>{if(!r.ok){const t=await r.text();throw new Error(t||r.status)}});
let busy=false, formLoaded=false, F=false;
const tv=v=>v==null?null:(F?v*9/5+32:v).toFixed(1), td=v=>(F?v*9/5:v).toFixed(1), tu=()=>F?' °F':' °C';
function metric(l,v,u){const d=document.createElement('div');d.className='m';const b=document.createElement('b');b.textContent=v==null?'—':v+(u||'');const s=document.createElement('span');s.textContent=l;d.append(b,s);return d}
function tile(o,fn){const b=document.createElement('button');b.className='t'+(o.on?' on':'');b.type='button';b.disabled=!o.canWrite||o.on==null;
 const n=document.createElement('span');n.textContent=o.name;const s=document.createElement('small');s.textContent=o.on==null?'—':(o.on?'ON':'off')+(o.canWrite?'':' (always)');
 b.append(n,s);b.onclick=()=>fn(o);n.ondblclick=e=>{e.stopPropagation();const v=prompt('Name for '+o.name,o.name);if(v!==null)post('/ui/name',{id:o.id,name:v})};return b}
async function act(f){if(busy)return;busy=true;try{await f()}catch(e){alert(e.message)}finally{busy=false;poll()}}
function render(s){
 F=!!s.settings.fahrenheit; if(document.activeElement!==$('unit'))$('unit').value=F?'F':'C';
 $('link').className='pill '+(s.link?'up':'down');$('link').textContent=s.link?'hub connected':(s.running?'reconnecting…':'not connected');
 $('meta').textContent=(s.port||'no port set')+(s.firmware?' · firmware '+s.firmware:'');
 const e=$('err');e.hidden=!(s.error&&!s.link)&&!!s.port;if(!e.hidden)e.textContent=s.error||'';
 if(!s.port){e.hidden=false;e.textContent='Choose the hub\'s COM port under Settings.'}
 const q=$('sens');q.replaceChildren();const x=s.sensors;
 if(x){q.append(metric('Input voltage',x.volts.toFixed(2),' V'),metric('Output current',x.amps.toFixed(2),' A'),metric('Power',x.watts.toFixed(1),' W'),
  metric('Ambient',tv(x.ambient),tu()),metric('Humidity',x.humidity,' %'),metric('Dew point',tv(x.dewPoint),tu()),metric('Lens',tv(x.lens),tu()),
  metric('Lens − dew point',x.lens!=null&&x.dewPoint!=null?td(x.lens-x.dewPoint):null,tu()),
  metric('AHT20',x.aht?'attached':'missing'),metric('DS18B20',x.ds?'attached':'missing'))}
 const o=$('outs');o.replaceChildren(...s.outputs.map(t=>tile(t,t=>act(()=>post('/ui/channel',{ch:t.ch,on:!t.on})))));
 const d=$('dew');d.replaceChildren();
 for(const h of s.heaters){const r=document.createElement('div');r.className='row';
  const n=document.createElement('b');n.textContent=h.name;n.ondblclick=()=>{const v=prompt('Name for '+h.name,h.name);if(v!==null)post('/ui/name',{id:h.id,name:v})};
  const m=document.createElement('select');for(const [v,l] of [[0,'Auto (PID)'],[1,'Manual'],[2,'Switch']]){const op=new Option(l,v);op.selected=h.mode==v;m.append(op)}
  m.onchange=()=>act(()=>post('/ui/dew',{heater:h.heater,mode:+m.value}));
  r.append(n,m);
  if(h.mode==1){const i=document.createElement('input');i.type='number';i.min=0;i.max=100;i.style.width='70px';i.value=h.value??0;const g=document.createElement('button');g.className='btn';g.textContent='Set %';g.onclick=()=>act(()=>post('/ui/dew',{heater:h.heater,value:+i.value}));r.append(i,g)}
  else{const g=document.createElement('button');g.className='t'+(h.value>0?' on':'');g.textContent=h.value>0?'Enabled':'Disabled';g.onclick=()=>act(()=>post('/ui/dew',{heater:h.heater,value:h.value>0?0:100}));r.append(g)}
  if(h.fallback){const w=document.createElement('span');w.className='warn';w.textContent='sensor lost — running Manual fallback';r.append(w)}
  d.append(r)}
 if(!formLoaded){formLoaded=true;const c=s.settings;$('hold').checked=c.holdPortOpen;$('restore').checked=c.restoreOnReconnect;$('fb').checked=c.dewSensorFallback;
  $('fbs').value=c.dewFallbackDelaySec;$('fbp').value=c.dewFallbackPercent;$('remote').checked=c.allowRemote;$('portText').value=c.port.startsWith('tcp://')?c.port:'';loadPorts(c.port);
  $('foot').textContent='Alpaca server on port '+c.httpPort+' (Switch #0, ObservingConditions #0). In NINA, pick the Alpaca devices from the ASCOM list.'}}
async function loadPorts(cur){const l=await (await fetch('/ui/ports')).json();const p=$('port');p.replaceChildren(new Option('— select —',''));
 for(const n of l)p.append(Object.assign(new Option(n,n),{selected:n===cur}))}
$('unit').onchange=()=>post('/ui/unit',{fahrenheit:$('unit').value==='F'}).then(poll);
$('rescan').onclick=()=>loadPorts($('port').value);
$('save').onclick=async()=>{try{await post('/ui/settings',{port:$('portText').value.trim()||$('port').value,allowRemote:$('remote').checked,holdPortOpen:$('hold').checked,
 restoreOnReconnect:$('restore').checked,dewSensorFallback:$('fb').checked,dewFallbackDelaySec:+$('fbs').value,dewFallbackPercent:+$('fbp').value});
 $('saved').textContent='saved';setTimeout(()=>$('saved').textContent='',2500)}catch(e){alert(e.message)}};
async function poll(){try{render(await (await fetch('/ui/status')).json())}catch(e){$('link').className='pill down';$('link').textContent='server unreachable'}}
poll();setInterval(()=>{if(!busy&&!document.activeElement?.matches('input,select'))poll()},2000);
</script></body></html>
""";
}
