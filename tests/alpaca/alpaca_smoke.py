#!/usr/bin/env python3
"""End-to-end check of the Alpaca endpoints against a running server (use --simulate, or real hardware).
usage: alpaca_smoke.py [base_url]   (default http://localhost:11111)"""
import json, sys, urllib.request, urllib.parse, urllib.error

BASE = (sys.argv[1] if len(sys.argv) > 1 else "http://localhost:11111").rstrip("/")
fails = 0

def call(method, path, **params):
    url = f"{BASE}{path}"
    data = None
    if method == "GET" and params:
        url += "?" + urllib.parse.urlencode(params)
    if method == "PUT":
        data = urllib.parse.urlencode(params).encode()
    req = urllib.request.Request(url, data=data, method=method,
                                 headers={"Content-Type": "application/x-www-form-urlencoded"} if data is not None else {})
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, json.loads(r.read() or b"null")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode()

def sw(m, p, **kw): return call(m, f"/api/v1/switch/0/{p}", **kw)
def oc(m, p, **kw): return call(m, f"/api/v1/observingconditions/0/{p}", **kw)

def check(name, cond, detail=""):
    global fails
    print(("PASS " if cond else "FAIL ") + name + ("" if cond else f"   -> {detail}"))
    if not cond: fails += 1

def val(resp):
    s, b = resp
    assert s == 200 and isinstance(b, dict), resp
    return b.get("Value"), b["ErrorNumber"]

# --- management
s, b = call("GET", "/management/v1/configureddevices")
check("configureddevices has DeviceNumber/UniqueID", s == 200 and all("DeviceNumber" in d and d["UniqueID"] for d in b["Value"]), b)
check("apiversions == [1]", call("GET", "/management/apiversions")[1]["Value"] == [1])

# --- not connected yet
v, e = val(sw("GET", "getswitchvalue", Id=0))
check("getswitchvalue before connect -> NotConnected 0x407", e == 0x407, (v, e))

# --- connect (legacy style)
check("switch connect", val(sw("PUT", "connected", Connected="True"))[1] == 0)
check("oc connect", val(oc("PUT", "connected", Connected="true"))[1] == 0)
check("connected reads True", val(sw("GET", "connected"))[0] is True)
check("interfaceversion switch=3 oc=2", val(sw("GET", "interfaceversion"))[0] == 3 and val(oc("GET", "interfaceversion"))[0] == 2)

# --- metadata
n = val(sw("GET", "maxswitch"))[0]
check("maxswitch == 20", n == 20, n)
for i in range(n):
    r = [val(sw("GET", p, Id=i)) for p in ("getswitchname", "getswitchdescription", "canwrite", "minswitchvalue", "maxswitchvalue", "switchstep")]
    if any(e for _, e in r): check(f"metadata id {i}", False, r)
check("metadata readable for all ids", True)
check("stock ids preserved (0='USB A', 6='DC1', 11='DEW6', 15='Voltage(V)')",
      [val(sw("GET", "getswitchname", Id=i))[0] for i in (0, 6, 11, 15)] == ["USB A", "DC1", "DEW6", "Voltage(V)"])
check("DC1 read-only", val(sw("GET", "canwrite", Id=6))[0] is False)
check("invalid id -> InvalidValue 0x401", val(sw("GET", "getswitchname", Id=99))[1] == 0x401)

# --- outputs: boolean API (stock driver threw NotImplemented here)
check("USB B on initially", val(sw("GET", "getswitch", Id=1))[0] is True)
check("setswitch USB B false", val(sw("PUT", "setswitch", Id=1, State="False"))[1] == 0)
check("getswitch USB B false", val(sw("GET", "getswitch", Id=1))[0] is False)
check("getswitchvalue USB B == 0", val(sw("GET", "getswitchvalue", Id=1))[0] == 0)
check("setswitchvalue USB B 1", val(sw("PUT", "setswitchvalue", Id=1, Value="1"))[1] == 0 and val(sw("GET", "getswitch", Id=1))[0] is True)
check("lower-case param names accepted", val(sw("PUT", "setswitch", id=8, state="false"))[1] == 0 and val(sw("GET", "getswitch", id=8))[0] is False)
sw("PUT", "setswitch", Id=8, State="True")
check("write DC1 -> NotImplemented 0x400", val(sw("PUT", "setswitch", Id=6, State="False"))[1] == 0x400)
check("out-of-range value -> InvalidValue", val(sw("PUT", "setswitchvalue", Id=1, Value="5"))[1] == 0x401)
s, b = sw("PUT", "setswitch", Id=1)
check("missing param -> HTTP 400", s == 400, (s, b))

# --- dew heaters
check("DEW6 mode default Auto(0)", val(sw("GET", "getswitchvalue", Id=13))[0] == 0)
check("set DEW6 mode Manual", val(sw("PUT", "setswitchvalue", Id=13, Value="1"))[1] == 0 and val(sw("GET", "getswitchvalue", Id=13))[0] == 1)
check("set DEW6 40%", val(sw("PUT", "setswitchvalue", Id=11, Value="40"))[1] == 0)
check("read DEW6 == 40", val(sw("GET", "getswitchvalue", Id=11))[0] == 40, val(sw("GET", "getswitchvalue", Id=11)))
check("getswitch DEW6 (40%) false, 100% true",
      val(sw("GET", "getswitch", Id=11))[0] is False and
      (sw("PUT", "setswitch", Id=11, State="True") and val(sw("GET", "getswitch", Id=11))[0] is True))
check("DEW6 back to 0%", val(sw("PUT", "setswitchvalue", Id=11, Value="0"))[1] == 0)
check("set DEW6 mode Auto", val(sw("PUT", "setswitchvalue", Id=13, Value="0"))[1] == 0 and val(sw("GET", "getswitchvalue", Id=13))[0] == 0)

# --- power / sensors as switches
v = val(sw("GET", "getswitchvalue", Id=15))[0]; check("voltage ~12.4", abs(v - 12.4) < 0.01, v)
check("lens temp ~11.0", abs(val(sw("GET", "getswitchvalue", Id=18))[0] - 11.0) < 0.05)
check("dew margin = lens - dewpoint", abs(val(sw("GET", "getswitchvalue", Id=19))[0] - (11.0 - val(oc("GET", "dewpoint"))[0])) < 0.11)

# --- names
check("rename USB A", val(sw("PUT", "setswitchname", Id=0, Name="Main camera"))[1] == 0 and val(sw("GET", "getswitchname", Id=0))[0] == "Main camera")
sw("PUT", "setswitchname", Id=0, Name="USB A")

# --- async not offered
check("canasync false", val(sw("GET", "canasync", Id=0))[0] is False)
check("setasync -> NotImplemented", val(sw("PUT", "setasync", Id=0, State="True"))[1] == 0x400)

# --- observing conditions
t = val(oc("GET", "temperature")); h = val(oc("GET", "humidity")); d = val(oc("GET", "dewpoint"))
check("OC temp 12.0", t == (12.0, 0), t); check("OC humidity 60", h == (60.0, 0), h); check("OC dewpoint plausible", 3 < d[0] < 6, d)
check("OC pressure NotImplemented", val(oc("GET", "pressure"))[1] == 0x400)
check("OC sensordescription", "AHT20" in val(oc("GET", "sensordescription", SensorName="Temperature"))[0])
check("OC timesincelastupdate small", 0 <= val(oc("GET", "timesincelastupdate", SensorName="Humidity"))[0] < 5)
check("OC averageperiod 0", val(oc("GET", "averageperiod"))[0] == 0)
check("OC set averageperiod 5 rejected", val(oc("PUT", "averageperiod", AveragePeriod="5"))[1] == 0x401)
check("OC bad sensor name -> InvalidValue", val(oc("GET", "sensordescription", SensorName="Bogus"))[1] == 0x401)

# --- devicestate
ds = val(sw("GET", "devicestate"))[0]
check("switch devicestate has TimeStamp + values", any(x["Name"] == "TimeStamp" for x in ds) and any(x["Name"] == "GetSwitchValue11" for x in ds), ds[:3])
ds = val(oc("GET", "devicestate"))[0]
check("oc devicestate has Temperature", any(x["Name"] == "Temperature" for x in ds), ds)

# --- platform 7 connect/connecting
sw("PUT", "disconnect")
check("disconnect -> Connected false", val(sw("GET", "connected"))[0] is False)
sw("PUT", "connect")
import time
for _ in range(100):
    if not val(sw("GET", "connecting"))[0]: break
    time.sleep(0.1)
check("connect() then connecting false & connected true", val(sw("GET", "connected"))[0] is True)

# --- ui api
s, b = call("GET", "/ui/status")
check("ui status link up", s == 200 and b["link"] is True and len(b["outputs"]) == 11, b if s != 200 else "")

print(f"\n{'ALL PASSED' if not fails else str(fails) + ' FAILED'}")
sys.exit(1 if fails else 0)
