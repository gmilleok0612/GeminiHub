# Hub wire protocol (recovered from vendor driver v3.0.2, firmware 3.0.5+)

Serial 19200 8N1, DTR and RTS asserted. Commands are `>…#` followed by `\n`. Replies are `*<type><payload>#`.
The vendor driver waits 2 s after opening the port (the hub reboots).

## Commands
| Command | Meaning | Reply | Confidence |
|---|---|---|---|
| `>H#` | identify | `*HGeminiPowerBoxPlusAdv3#` | high (string compared in vendor code) |
| `>V#` | firmware | `*V308#` style (int, vendor requires ≥ 308) | high |
| `>G#` | status | `*G…#` | high that it exists; **layout inferred, see below** |
| `>O{n}#` / `>C{n}#` | channel on / off. n: DC1–5 = 1–5, USB A–F = 6–11 | none | high |
| `>M{h}{m}#` | heater h (1,2) mode m: 0 Auto, 1 Manual, 2 Switch | none | high |
| `>X{p}#` / `>Y{p}#` | heater 1 / 2 manual percent | none | high |
| `>Z{h}{0\|1}#` | heater h off/on (Auto and Switch modes) | none | high |

The hub also appears to push `*G` frames on its own (the vendor UI timer only reads, never requests).
The server handles both pushed and polled frames.

## Status frame `*G…#`
The vendor driver strips `*G` and splits the rest on any of `D U A T M B C S H V P`. Field order (index → meaning):

| idx | field | idx | field |
|---|---|---|---|
| 0 | DC2–DC5 states, 4 chars of 0/1 | 9 | heater 2 manual % |
| 1 | USB A–F states, 6 chars | 10 | lens temp (DS18B20) °C |
| 2 | AHT20 attached (1/0) | 11 | ambient temp °C |
| 3 | DS18B20 attached | 12 | humidity % |
| 4 | heater 1 value in Auto/Switch | 13 | dew point °C |
| 5 | heater 1 mode flag (0 = Auto) | 14 | input volts |
| 6 | heater 2 value in Auto/Switch | 15 | amps |
| 7 | heater 2 mode flag | 16 | watts |
| 8 | heater 1 manual % | | |

**Inferred, unverified on hardware:** that the delimiter letters are labels in the real frame (the code only needs the
split to yield these 17 tokens), that mode-flag values for Manual/Switch are 1/2, and that the Auto/Switch "value"
(idx 4, 6) is 0/1. Run `probe.cmd` and compare against the real frame before relying on those.
Set commands get no reply, so confirmation is by the next status frame (only for outputs and manual percent, where
the meaning is unambiguous).
