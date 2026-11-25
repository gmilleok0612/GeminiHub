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
