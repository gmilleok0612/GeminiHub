Gemini Power & Data Hubs Advanced 3 - native ASCOM driver
=========================================================

An ASCOM Switch driver and an ASCOM ObservingConditions driver for the Gemini AstroPower & Data Hubs
Advanced 3. NINA (or any ASCOM program) loads the driver directly; the COM port opens when you Connect and
closes when you Disconnect. There is no background program or service.

Switch: USB A-F, DC1-DC5, both dew heaters (Auto/Manual and 0-100 %), voltage, current, power,
        lens temperature and dew margin.
Conditions: ambient temperature, humidity and dew point from the hub's AHT20 sensor.

Requirements
  * Windows 10 or 11 (64-bit)
  * ASCOM Platform 6.6 or later  (https://ascom-standards.org)
  * Hub connected by USB (it appears as a COM port)

Using it in NINA
  1. Equipment > Switch > choose "Gemini Power & Data Hubs Advanced 3 (native driver)".
  2. Click the gear icon, choose the hub's COM port (or press "Find hub"), OK, then Connect.
  3. Optional: Equipment > Weather > "Gemini Power & Data Hubs Advanced 3 Conditions (native driver)".

When connected, a live status window shows voltage, current, temperatures, outputs and heaters.
You can switch units (C/F), double-click an output to switch it, and drag a heater bar when it is in Manual.

DewSmart (new in 2.9.0) - PID dew heater control
  Settings > AUTO tab (called DewSmart before 2.9.24), one mode per heater:
    Off      hub's own Auto/Manual as set (default).
    Monitor  does not touch the heater. It only calculates what DewSmart would command and writes it to the CSV
             log (Pid columns). Use this for your first logging night.
    Active   DewSmart drives the heater (hub Manual mode) to keep the lens N degrees C above the dew point,
             with a maximum power cap.
  DewSmart learns the power usually needed (baseline) and saves it. Each start is cautious for 20 minutes
  (extra 0.5 C margin, 75 % of the power cap). "Reset learning" starts over. A mismatch warning shows in the
  status window if the learned baseline no longer fits (scope or probe position changed).
  Safety: if hub data goes stale (60 s), a sensor is missing, you disconnect or exit, the heater returns to the
  hub's Auto mode. Setting a heater by hand turns Active off for it.
  2.9.1: defaults retuned from a real heater step test (Kp 20, Ti 600 s, no derivative term, power cap 80 %;
  the first 20 minutes after a start are capped at 60 %). Saved gains that were still the old 2.9.0
  defaults are updated automatically. The power cap you saved is kept: set it in the DewSmart tab.
  2.9.4: the target is one value with a choice of what it is measured above: the dew point (default) or the air
    temperature. Example: "Keep the lens at least 2 F above the air temperature". The value, the choice, the power
    cap and the ceiling below are greyed out while the heater mode is Off (hub Auto/Manual) and available in Monitor
    and Active. Shown in the C/F unit chosen on the Connection tab. If the strap cannot reach the target it stays
    at the power cap and the "cannot reach target" notice shows.
  2.9.5: for hub firmware 310 or newer (the safeguard firmware) the driver arms the hub's dead-man timer (120 s) and
    sends a keepalive every 30 s; if the PC or driver stops talking, the hub puts both heaters back in Auto. The timer
    is disarmed when the driver disconnects normally. Older firmware is not sent these commands.
  2.9.6: new "Bench test" tab in Settings: a bench simulation for testing the hub with no sky and no sensors. Set the
    starting air temperature, how fast it falls, the humidity (and how fast it rises), how much clear sky cools the
    lens, how strongly the strap warms it, the lens response time, and a speed-up (1-120x) so a whole night runs in
    minutes. While it runs, the lens, air, humidity and dew point readings are SIMULATED for everything using the
    driver (including NINA and the CSV log); the heater and port outputs stay real, and the heater percent the hub
    really outputs drives the simulated lens, so DewSmart can be tested on the actual board. It is always off after a
    restart, and the live window shows "BENCH SIMULATION". The hub's own Auto mode still uses the hub's real sensors:
    test DewSmart Active (or Manual).
  2.9.7: the Dew Margin gauge now reads: DEW RISK (red) when the lens is less than 1 F above the dew point, CLOSE (orange)
    from 1 F up to your DewSmart target, SAFE (green) above the target (the lowest target set above the dew point; 4.5 F
    by default). The old WATCH band is gone, and the gauge colours follow the same limits.
  2.9.31: fixed the window freezing for several seconds after OK in Settings (for example when changing a heater from DewSmart to hub firmware Auto): the hub commands behind OK waited for the hub on the window thread; they now run in the background.
  2.9.30: the alarm beep now plays off the window thread, so a slow audio device can no longer freeze the window (and stop the flashing). A beep that takes over half a second is written to the log.
  2.9.29: the heater badge now reads MANUAL when the NO SENSOR fallback has switched a heater to Manual. A heater on hub firmware Auto keeps the NO SENSOR warning and falls back to Manual even while the bench simulation is on (the bench no longer hides probes that are really missing).
  2.9.28: missing temperature sensor: the heater row now reads "NO SENSOR - SWITCHING TO MANUAL" (then "NO SENSOR - HEATER IN MANUAL"), flashes and sounds the same alarm as DEW RISK; the sound checkbox on the Connection tab covers both. DewSmart with a missing sensor now also falls back to Manual (after the fallback delay) instead of leaving the hub in its hold-last-power Auto.
  2.9.27: the heater-row warning "SENSOR FALLBACK" now reads "NO SENSOR".
  2.9.26: the AUTO / MANUAL / SWITCH badge text is white (the tinted text looked disabled).
  2.9.25: the "AUTO uses" list on the AUTO tab is wider so its second choice is no longer cut off.
  2.9.24: the Settings tab "DewSmart" is now called "AUTO".
  2.9.23: heater badge is AUTO / MANUAL / SWITCH again (double-click cycles them). New setting on the DewSmart tab, "AUTO uses": hub firmware Auto, hub firmware Auto with DewSmart only monitoring, or DewSmart. The AUTO badge, the right-click menu, the Dew heaters tab and an ASCOM Auto request all follow it. Older settings files keep what DewSmart was set to.
  2.9.22: code clean-up (unused code and parameters removed); equipment profile: Save as keeps the power of the profile chosen in the same window.
  2.9.21: equipment profiles now hold only what depends on the equipment: the learned power, the max power and the absolute lens limit. Target, reference and the cut-off above the air stay as set on the tab.
  2.9.20: equipment profiles (DewSmart tab, per heater): save the target, reference, power cap, ceilings and the power DewSmart learned under a name (e.g. a scope + strap), and reload it when the equipment changes so DewSmart starts from the learned power instead of from scratch. The active profile keeps its learned power up to date; Reset learning clears it.
  2.9.19: dew gauge: the middle state is now CAUTION (was CLOSE); SAFE is at or above the target set (compared to 0.1 F). DewSmart aims 0.1 F above the target so the gauge sits on SAFE.
  2.9.18: bench simulation: when DewSmart is turned off, the heater is handed back in hub Manual at the power last chosen there (0 % if none) instead of hub Auto.
    The hub has no real sensors on a bench, so its Auto just held the last DewSmart power and the bar never changed.
  2.9.17: bench simulation: DewSmart learning is reset whenever a simulated night starts or the simulation is turned off. Before, the power DewSmart
    learned at the end of one night was used at the start of the next (a 2 minute burst of heat at 58 %) and could even be saved for real use.
  2.9.16: DewSmart tuning is now Kp 30 / Ti 300 s (was 20 / 600 s). In the bench night the lens held 0.1 C under the target on average instead of 0.25 C.
    Saved settings that still have the old defaults are moved to the new ones automatically.
  2.9.15: the heater badge is usable again while DewSmart is on. Double-click cycles DewSmart -> Manual -> Switch -> DewSmart and the
    right-click menu offers all of them; choosing Manual or Switch is what hands the heater back from DewSmart (it turns DewSmart
    off, as the DewSmart tab does). The power bar still cannot be dragged while DewSmart sets the power: switch the badge to Manual first.
  2.9.14: bench simulation speed is limited to 30x. DewSmart can only step about once a second, so at 60x and 120x each step covered
    2-4 times more simulated time than the controller was given, which is not a fair test. Use 10x for a normal night.
  2.9.13: the log (Trace/debug level) now has one "DewSmart heater N eval" line per DewSmart step: lens, air, humidity, dew point, margin
    (C and F), target, output, P/I terms, cap, and in the bench simulation the simulated minute and heater power the lens felt.
  2.9.12: new absolute lens limit on the DewSmart tab: "Cut the heater to 0 % if the lens reaches N" (0 = off, the default).
    Works alongside the limit above the air: either one cuts the heater to 0 % (hub Manual) until the lens is 1 C / 2 F
    lower, then DewSmart resumes. To try it on the bench, set it just above the lens temperature the simulation reaches.
  2.9.11: the Settings window is taller and every tab ends with a little room, so the last line is no longer cut off.
  2.9.10: DewSmart replaces Auto on the heater badge. While DewSmart is Active the badge reads DEWSMART and the badge, the
    right-click mode menu and the power bar are locked, so nothing in the window can override it (turn DewSmart off on
    the DewSmart tab of Settings to change the mode). Double-click now cycles Manual -> Switch -> DewSmart; the hub's own
    Auto is no longer offered, it stays only as DewSmart's fallback. ASCOM clients (NINA) can still set the heater,
    which turns DewSmart off, as before.
  2.9.9: the status line under the title (DewSmart notices, link text) no longer runs past its area: it shrinks slightly,
    then ends with "...", and the full text shows when you hover over it.
  2.9.8: Dew Margin exactly as specified: DEW RISK (red) below 1 F, CLOSE (orange) from 1 F up to but not including the
    DewSmart target, SAFE (green) at or above the target. DEW RISK now flashes the gauge red and sounds an alarm every
    few seconds; the sound can be turned off on the DewSmart tab (the flashing stays). The DewSmart target is limited to
    2-8 F (1.1-4.5 C; default 4.5 F) and a note appears under 3 F, where sensor error alone can leave the lens wet.
    "Cut the heater to 0 % if the lens is N above the air" (0 = off, default about 10 F): checked every second,
    independent of the PID. The heater is held at 0 % (hub Manual, not Auto, because Auto could heat) until the lens
    cools about 1 C / 2 F, then DewSmart resumes. A notice shows in the status window. Enforced in Active only.
  2.9.2: automatic recovery. If the learned power stops fitting for about 15 minutes (new strap, scope or probe position),
  DewSmart forgets it by itself ONCE and starts cautious again; no button press needed. If it happens again before
  things settle, the warning stays on. If the heater sits at its power cap for 10 minutes and the margin is still
  below target, the status window says so (strap too weak for the conditions); it keeps heating at the cap.

Renaming outputs
  Right-click a USB / DC output or a heater name in the status window > Rename... (up to 14 characters).
  Right-click an output > Locked: the window then ignores double-clicks on it (a padlock replaces the dot).
  Locks only affect the window, not ASCOM / NINA switching.
  Or type the names in Settings > "Switch names". Blank = default name. The same names are used by NINA
  (NINA reads switch names when it connects, so reconnect to see a change) and by the Gemini Hub Control app.

Dew ports as plain switches
  Two extra switches, "DEW6 Switch" and "DEW7 Switch" (ids 20 and 21): ON = Switch mode and on, OFF = Switch mode and
  off. Setting "DEWn Auto" ON, or setting "DEWn Power %", returns the port to heater use. In the status window:
  right-click the DEW badge > Switch (plain on/off); double-click the ON/OFF pill to switch it (asks first).
  Right-click the DEW name > Locked stops changes from the window (ASCOM / NINA are not blocked).

Bringing the status window back
  While a program is connected the driver keeps a small starburst icon in the Windows notification area (next to the
  clock; it may be under the ^ arrow). The X on the status window only hides it. Double-click the icon, or right-click
  > Show status window, to bring it back; nothing disconnects. The icon menu also has Settings... and a C/F toggle.
  Settings > "Closing the live window hides it to the tray icon" (on by default): if switched off, X closes the window
  and the icon still brings it back. Unticking "Show the live status window" removes the window and the icon.

Settings
  Start menu > "Gemini Hub Driver Settings", or the gear icon in NINA / the ASCOM Chooser's Properties button.
  Settings and logs are kept in %LOCALAPPDATA%\GeminiHubAscom.

Data log (CSV)
  Settings > "Data log (CSV): one line every N seconds" (off by default) writes ambient temperature, humidity, dew point,
  lens temperature, lens minus dew point, lens minus ambient, both heaters' values, and volts/amps/watts to a CSV file in
  the log folder (Settings > Open log folder). One new file, hub-data-<date>-<time>.csv, per connection. Excel can open it;
  copy the file first if it is still being written. Use it to see what the hub's own Auto mode does over a night.
  Heater columns: Dew1/Dew2Mode (0 = Auto, 1 = Manual, 2 = ON/OFF), Dew1/Dew2Enabled (1 = heater on), Dew1/Dew2OutputPct
  (the actual heater power in percent, in every mode). Version 2.8.2 renamed these; files from 2.8.0/2.8.1 used the old
  headers Dew*Flag, Dew*AutoValue (= Enabled) and Dew*ManualPct (= OutputPct).

Updating
  Close NINA, run the new installer. It replaces the old version in place and keeps your settings.

Uninstalling
  Windows Settings > Apps > "Gemini Hub Advanced 3 ASCOM Driver" > Uninstall.
  (Delete %LOCALAPPDATA%\GeminiHubAscom as well for a full reset.)

Troubleshooting
  * The hub is not in the COM port list: check the USB cable and the Windows Device Manager.
  * "Access denied" on connect: another program (the vendor tool, another NINA instance) has the port open.
  * Send the newest file from %LOCALAPPDATA%\GeminiHubAscom\logs when reporting a problem.

License
  Released under the MIT License (also installed as LICENSE.txt next to the program).

  MIT License

  Copyright (c) 2026 Gerald R. Miller

  Permission is hereby granted, free of charge, to any person obtaining a copy
  of this software and associated documentation files (the "Software"), to deal
  in the Software without restriction, including without limitation the rights
  to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
  copies of the Software, and to permit persons to whom the Software is
  furnished to do so, subject to the following conditions:

  The above copyright notice and this permission notice shall be included in all
  copies or substantial portions of the Software.

  THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
  IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
  FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
  AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
  LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
  OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
  SOFTWARE.
