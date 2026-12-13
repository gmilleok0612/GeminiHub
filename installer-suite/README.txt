Gemini Hub Control 3.0 - app and ASCOM driver in ONE program
============================================================

One setup installs both:
  * Gemini Hub Control - the live dashboard for the Gemini AstroPower & Data Hubs Advanced 3
  * The native ASCOM drivers "Gemini Power & Data Hubs Advanced 3 (Switch)" and "(Conditions)" for NINA, SGP, scripts

They are the same program. NINA starts it by itself when you connect (it sits in the notification area, or shows the
dashboard if "show status window" is on); you can also start it yourself at any time. Either way there is ONE
program holding the hub's COM port, so the dashboard and NINA work at the same time.

First use
  1. Start Gemini Hub Control from the desktop icon. On the first start Settings opens: pick the hub's COM port.
  2. In NINA, choose "Gemini Power & Data Hubs Advanced 3 (Switch)" (and "(Conditions)") in the ASCOM chooser.

No board handy? Open Settings and choose the COM port "Simulator". The program then uses a built-in simulated hub
instead of the COM port: outputs switch, both heaters run Auto / Manual / Switch / DewSmart, and a make-believe night
plays out (air cools, humidity rises to 100 %, the lens cools below the air and warms when a heater runs). NINA and the
dashboard see it exactly like a real hub. The Simulation tab sets the night: start temperature, how fast it falls and
where it stops, humidity, lens and strap behaviour, a speed-up (1x, 10x or 60x; 60x is the maximum because faster runs make the controller test unfair), and tick boxes to "detach" the humidity or
lens sensor to try the NO SENSOR fallback. The Simulator choice stays until you pick a real COM port again.

Closing the window while NINA is connected only hides it to the tray; use Exit in the tray menu to really quit.
When NINA disconnects and you never opened the window yourself, the program quits and releases the COM port.

Upgrading: the setup removes the earlier separate "driver" and "app" installs (your settings and names are kept).
Settings and logs: %LOCALAPPDATA%\GeminiHubAscom (a new log file for every program start: logs\driver-date-time.log; logs older than 30 days are deleted)

DewSmart dew-risk boost
  When DewSmart is in control and the lens is closer to the dew point than the "Warn" margin (Dew heaters tab,
  default 1 F; the gauge shows DEW RISK and flashes below it), the heater goes straight to its Max power (the 20-minute
  cautious-start cap does not apply). It drops back to normal control as soon as the margin is at or above the Warn
  margin - not the DewSmart target, which would overheat the lens. The status line shows "DEW RISK BOOST" and the log records it.

Learned heater power - saved only when you confirm
  DewSmart keeps learning while it holds the target, but a newly learned power is only a proposal; nothing is saved while
  you work. When you exit the program and a new learned power is waiting, it asks, with the buttons in this order: Cancel (the program does not exit), Save As (the standard Windows Save As window: saves a new, named
  profile and writes it to a file you choose, .dewprofile; the AUTO tab has Import... to load such a file), Save (saves the learned power and
  updates the profile in use) or Exit without saving. If DewSmart restarts
  learning ("learned power no longer fits - relearning") the saved value is kept; nothing is offered until relearning is
  complete. When the program ran headless for NINA, the proposal is remembered and asked at the next exit from the window.
  Tick "Freeze learning" next to a profile (then Save) to stop a profile from learning or being reset at all.

Simulation: glass colder than the probe
  The lens probe sits on the tube, but dew forms on the front glass, which can be colder. On the Simulation tab, "The front
  glass is colder than the lens probe by" sets that difference (0 = same as the probe). It does not change any reading; it is
  only used to judge protection. Each DewSmart eval line in the log then shows "glass ... C above dew, glass below dew N min,
  probe below dew N min" (the minutes since the simulated night started), so two runs (hub firmware Auto against DewSmart)
  can be compared by how long the glass spent at or below the dew point. Each run's log also starts with a "Simulation
  settings" line listing every Simulation tab value, so a log identifies itself.

Environment graph
  Tick "Graph" on the ENVIRONMENT heading to show a graph inside that box: air temperature, dew point and lens temperature
  (left axis, in the unit you chose) and humidity (right axis, %). A point is added every 30 seconds (simulated seconds
  when the simulator runs fast) and the last 12 hours are kept, so the graph costs almost nothing. The - and + buttons under the graph make it show a shorter or longer time (10 min up to 12 h; default 1 h) and the setting is remembered. Un-tick it and the
  window shrinks back. The choice is remembered. The history starts when the window opens.
  The power of both dew heaters (in %) is drawn in red on the same right-hand axis as humidity. Click a label above the
  graph to switch that line off or on again; a switched-off label is dimmed. This is remembered too.
  A "Clear" button at the right end of the graph's first legend row clears the graph and starts collecting again.

Red display mode
  The moon button in the row of icons at the top (left of the pin button; the ? button is to its left) switches the whole dashboard to dim red only,
  to protect night vision; it is outlined in red while on. Lines on the
  graph then differ by dash pattern instead of colour. The choice is remembered.

Simulation: hub Auto mode
  In the simulator the hub's Auto mode is always the stock firmware's power ladder (steps by margin every 30 simulated
  seconds, no cap, as the real V309 hub). To compare the hub's own protection with DewSmart, run the same simulated night
  once with the heaters on "Hub firmware Auto, DewSmart only monitors" and once on DewSmart. Compare the two logs by the "glass below dew" minutes on the eval lines.
