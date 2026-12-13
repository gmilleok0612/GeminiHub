> **3.0 (single package):** `installer-suite/` builds ONE setup that installs Gemini Hub Control and the ASCOM drivers together.
> The app is also the ASCOM local server, so NINA and the dashboard share the hub's COM port. Choose
> the COM port **Simulator** to run everything on a built-in simulated hub, no board needed.

# Gemini Hub: native ASCOM driver and Hub Control app

An unofficial replacement ASCOM driver and standalone control app for the **Gemini AstroPower & Data Hubs Advanced 3**.
Not affiliated with or endorsed by the hub's manufacturer.

- **ASCOM driver** (Switch + ObservingConditions): USB A-F, DC1-DC5, both dew heaters, V / A / W, lens temperature, dew margin, and the hub's AHT20 air temperature / humidity / dew point. For NINA and other ASCOM programs.
- **Hub Control app**: the same window and settings as a standalone Windows program.
- **DewSmart**: optional software dew controller (learned power, target margin above the dew point, per-equipment profiles), a heater AUTO / MANUAL / SWITCH badge per heater, DEW RISK and NO SENSOR warnings (flash + optional sound), and a bench simulator.
- Wire protocol notes: [PROTOCOL.md](PROTOCOL.md). Driver guide: [docs/DRIVER_GUIDE.md](docs/DRIVER_GUIDE.md).

## Build
Windows, or Linux with the .NET 8 SDK (targets .NET Framework 4.8):

    dotnet build src/GeminiHub.Driver -c Release     # ASCOM driver DLL
    dotnet build src/GeminiHub.App -c Release        # Hub Control app
    dotnet test  tests/GeminiHub.Tests               # unit tests

Installers are built with Inno Setup from the `.iss` files in `installer/` (driver) and `installer-app/` (app); copy the built DLL / EXE next to the `.iss` first. Prebuilt installers are on the Releases page.

## Safety
Heaters keep their last power if the app or driver closes. DewSmart hands a heater back to the hub's Auto if sensors go missing, and the NO SENSOR fallback puts it in Manual. Use at your own risk; see [LICENSE](LICENSE) (MIT).
