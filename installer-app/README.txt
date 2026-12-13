Gemini Hub Control
==================

A Windows program for the Gemini AstroPower & Data Hubs Advanced 3. It shows the same live dashboard as the
ASCOM driver's status window, as a normal window, and needs neither NINA nor ASCOM.

What it shows and does
  * Input voltage, 12V load (A / W), dew margin and lens temperature gauges
  * USB A-F and DC1-DC5 output status (double-click an output to switch it; DC outputs ask first; DC1 is always on)
  * Both dew heaters: double-click the AUTO / MANUAL badge to switch, drag the bar to set the power in Manual,
    right-click the badge for Auto / Manual / Off
  * Air temperature, humidity and dew point from the hub's AHT20 sensor
  * C / F toggle (top right) and an always-on-top pin

Choosing the COM port and settings
  Click the menu button (three bars, top of the window):
    Settings...   COM port, "Find hub", C / F, dew heater modes and sensor-loss fallback, log folder
    COM port      quick list of the COM ports on this PC (the checked one is in use)
    Connect / Disconnect
    Exit
  On the first start, with no COM port chosen yet, the Settings window opens by itself.
  If the hub is unplugged, the program keeps retrying and reconnects when it comes back.

Renaming outputs
  Right-click a USB / DC output or a heater name > Rename... (up to 14 characters), or use Settings > "Switch names".
  Right-click an output > Locked: the window then ignores double-clicks on it (a padlock replaces the dot).
  Locks only affect the window, not ASCOM / NINA switching.
  Blank = default name. Long names are shortened with "..." on the buttons; hover for the full name.
  The names are shared with the ASCOM driver (same settings folder), where NINA reads them when it connects.

Dew ports as plain switches
  Right-click a DEW badge > Switch (plain on/off). The badge shows SWITCH and an ON/OFF pill replaces the power
  bar; double-click the pill to switch the port (asks first). Choose Auto or Manual to use it as a heater again
  (double-clicking the badge also returns to Auto). A port entered in Switch mode starts OFF. Right-click the
  DEW name > Locked stops changes to that port from this window. The sensor-loss fallback ignores Switch ports.

Hiding to the tray
  By default the X exits the program and releases the COM port. If you want it to keep running in a notification-area
  icon instead, tick Settings > "Closing the window keeps the app running in the tray" (double-click the icon, or
  right-click > Show status window / Exit). While it runs in the tray it still holds the COM port; Exit frees it.

Data log (CSV)
  Settings > "Data log (CSV): one line every N seconds" (off by default) writes ambient temperature, humidity, dew point,
  lens temperature, lens minus dew point, lens minus ambient, both heaters' values, and volts/amps/watts to a CSV file in
  the log folder (Settings > Open log folder). One new file, hub-data-<date>-<time>.csv, per connection. Excel can open it;
  copy the file first if it is still being written. Use it to see what the hub's own Auto mode does over a night.
  Heater columns: Dew1/Dew2Mode (0 = Auto, 1 = Manual, 2 = ON/OFF), Dew1/Dew2Enabled (1 = heater on), Dew1/Dew2OutputPct
  (the actual heater power in percent, in every mode). Version 1.5.2 renamed these; files from 1.5.0/1.5.1 used the old
  headers Dew*Flag, Dew*AutoValue (= Enabled) and Dew*ManualPct (= OutputPct).

Settings and logs
  %LOCALAPPDATA%\GeminiHubAscom  (the same place as the ASCOM driver, so the COM port, units and heater settings
  are shared; configure once).

Important: only one program can use the hub's COM port at a time. Close NINA (or disconnect its Gemini Switch
device) before using this program, and the other way round.

Requirements: Windows 10 or 11 and the .NET Framework 4.8 (included with current Windows).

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
