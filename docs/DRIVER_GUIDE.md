# Gemini Power & Data Hubs Advanced 3 - native ASCOM driver (v2.0)

A classic in-process ASCOM COM driver, built the same way as the vendor's: NINA (or any ASCOM program) loads the
DLL, the COM port opens when you **Connect** and closes when you **Disconnect**, and there is no background
program. Settings open in a normal Windows window from the ASCOM Chooser's **Properties** button (or NINA's gear icon).

| ASCOM device | Chooser name | What you get |
|---|---|---|
| Switch (ISwitchV2) | Gemini Power & Data Hubs Advanced 3 (native driver) | USB A-F, DC1-DC5, both dew heaters 0-100 %, heater modes, V / A / W, lens temp, dew margin |
| ObservingConditions | Gemini Power & Data Hubs Advanced 3 Conditions (native driver) | AHT20 temperature, humidity, dew point (the stock driver never exposed these) |

## Install
1. Install ASCOM Platform 6.6 or 7 if it is not already there. Close NINA.
2. Extract the whole zip, open the `driver` folder, **double-click `Install.cmd`** and accept the administrator prompt.
   It copies the driver to `C:\Program Files\GeminiHubAscom\Driver`, registers it (32- and 64-bit), tests that COM can create it,
   and writes `install-log.txt`. If anything fails it says so in red; send me that log.
3. **Retire the Alpaca preview** if you ran it: the installer stops its service if there is one, but also close `GeminiHubServer.exe`
   and remove "Gemini" from your Alpaca device list in NINA so you don't get two entries.
4. Start NINA > Equipment > Switch > pick the native driver > gear icon > choose the hub's COM port > OK > Connect.
   Do the same under Weather (ObservingConditions) if you want the sensor readings.

`Setup.cmd` opens the settings window on its own (handy for first-time setup without NINA). `Uninstall.cmd` removes it.

## The Setup window
- **Connection**: COM port list + *Refresh*, *Find hub* (asks every port "are you a Gemini hub?"), optional *search all ports each time you connect*
  (off by default: it opens other serial devices, which can reset Arduino-type boards), trace logging, live status window on/off, **degC / degF** for what
  the driver shows on screen.
- **Dew heaters**: mode for DEW6 / DEW7 (Auto, Manual, Switch), sensor-loss fallback (delay and optional percent), restore-outputs-after-reset.
- **Switch names**: rename any of the 20 switches (blank = default). Names are what NINA shows.

While connected, a small status window (bottom-right, never steals focus) shows outputs, heaters, temperatures (with a degF checkbox), V / A / W.
ASCOM itself always reports temperatures in degC; the degC/degF choice only affects this driver's own windows.

## Switch ids
Ids 0-17 are **identical to the vendor driver**, so existing NINA sequences keep working.

| id | name | notes |
|---|---|---|
| 0-5 | USB A-F | 0/1 |
| 6 | DC1 | always on, read-only |
| 7-10 | DC2-DC5 | 0/1 |
| 11, 12 | DEW6, DEW7 | Manual: 0-100 %. Auto/Switch: 0 = off, >0 = on (reads back 0 or 100) |
| 13, 14 | DEW6/7 Mode is | 0 Auto (PID), 1 Manual, 2 Switch. **Writable** (read-only in the stock driver) |
| 15-17 | Voltage / Current / Power | read-only |
| 18 | Lens Temp(C) | new |
| 19 | Dew Margin(C) | new, lens minus dew point |

## Better than the stock driver
- Boolean API works (`GetSwitch`/`SetSwitch` threw "not implemented"); `SetSwitchName` works and persists.
- Writes are confirmed against the hub's next status frame and retried once; a failure is reported to the program instead of silently ignored.
- No modal message boxes that can stall an unattended session.
- Locale-safe number parsing (the stock driver uses the PC's regional format).
- Auto-reconnect if the USB cable blips; outputs the program had switched are re-applied after a hub reset.
- Dew sensor-loss fallback is debounced (default 20 s) and returns to Auto by itself; the stock driver flips to Manual instantly and saves that permanently.
- Deliberate change: DEW6/7 are 0-100 in every mode (the stock range changed with the mode).
- Switch and Conditions share one port opening inside the program.

## Files
Settings: `%LOCALAPPDATA%\GeminiHubAscom\settings.ini`. Logs: `%LOCALAPPDATA%\GeminiHubAscom\logs` (Setup > *Open log folder*).

## Limits
- One program at a time can own the COM port. Close the vendor's tools while NINA is connected. Two ASCOM programs at once (e.g. NINA and a second app) cannot both connect; that is a property of an in-process driver and why the Alpaca version existed.
- Opening the port may reset the hub (DTR toggling); the driver waits for it to boot.

## What has and has not been verified
Tested here (Linux): protocol parser, link/reconnect, confirm-and-retry, restore, dew fallback (27 unit tests), and the actual driver DLL
loaded and driven against the hub simulator (ids, ranges, error types, connect/disconnect sharing, name persistence).
The protocol against a **real hub** was confirmed earlier on your COM5 with the Alpaca build.
**Not verifiable here, needs your PC:** COM registration, how the Setup and status windows render, and behaviour inside NINA.
Please run ASCOM's *Conform Universal* on both devices before trusting it in a sequence.

## Build
`dotnet build src/GeminiHub.Driver -c Release` (Linux or Windows; targets .NET Framework 4.8, ASCOM interfaces come from the Platform's GAC at run time).
`dotnet test` runs 28 tests (including loading the driver DLL).
