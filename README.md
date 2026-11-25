# Gemini Hub: native ASCOM driver and Hub Control app (driver 2.8.1, app 1.5.1)

An unofficial replacement ASCOM driver and standalone control app for the **Gemini AstroPower & Data Hubs Advanced 3**.
Not affiliated with or endorsed by the hub's manufacturer.

## Download
Get the installers from the [Releases page](../../releases/latest):
- `GeminiHubAdv3_Setup_ASCOM_2.8.1.exe` - ASCOM driver for NINA and other ASCOM programs (needs ASCOM Platform 6.6+)
- `GeminiHubControl_Setup_App_1.5.1.exe` - standalone Hub Control app (no ASCOM needed)
- Files with `CN` in the name are the Chinese-language versions.

Windows may warn "Windows protected your PC" because the installers are unsigned: click More info, then Run anyway.

- **ASCOM driver** (Switch + ObservingConditions): USB A-F, DC1-DC5, both dew heaters (Auto / Manual, 0-100 %), voltage, current, power, lens temperature, dew margin, and the hub's AHT20 air temperature / humidity / dew point. For NINA and other ASCOM programs.
- **Hub Control app**: the same status window and settings as a standalone Windows program.
- Chinese-language builds (`*.CN` projects) are included.
- Wire protocol notes: [PROTOCOL.md](PROTOCOL.md). Driver guide: [docs/DRIVER_GUIDE.md](docs/DRIVER_GUIDE.md).

## Build
Windows, or Linux with the .NET 8 SDK (targets .NET Framework 4.8):

    dotnet build src/GeminiHub.Driver -c Release     # ASCOM driver DLL
    dotnet build src/GeminiHub.App -c Release        # Hub Control app
    dotnet test  tests/GeminiHub.Tests               # unit tests

Installers are built with Inno Setup from the `.iss` files in `installer/` (driver) and `installer-app/` (app); copy the built DLL / EXE next to the `.iss` first. Prebuilt installers are on the Releases page.

## Safety
Heaters keep their last power if the app or driver closes. Use at your own risk; see [LICENSE](LICENSE) (MIT).
