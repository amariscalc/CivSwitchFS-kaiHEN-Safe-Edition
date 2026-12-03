# CivSwitchFS-kaiHEN Safe Edition

One-click Windows app that installs the CivSwitchFS-kaiHEN persistent payload on a Switch 2 and prepares the kaiHEN SD card.

- ESP32 firmware feeder (S3 / S2 / WROOM, 4 MB layout, works on 4-32 MB flash): downloads s8n's latest payload from the app, feeds it to the stock loader on :9026, writes the trigger save.
- SD card writer for kaiHEN 20261201: explicit drive selection, manifest SHA-256 verified.
- Pico flasher for Gezine's PicoSwitch UF2s (Pico 1 / Pico 2, US / JIS) via BOOTSEL.
- Setup button downloads Node.js, Python, arduino-cli, the ESP32 core and USB drivers.
- Update button rebuilds the firmware from s8n's latest source and refreshes the SD payload.

## Build

The exe is a .NET Framework WinForms binary compiled with `csc` from `flasher-app/app.cs`; resource list is in the build command in the README. Firmware source is under `esp32-bridge`.

## Credits

Gezine, ItsNerisma, s8n, Ave, Kurumuz, Alula, Slapah, Pepsipu, Netflix-N-Hack, Element2424.

MIT for the original code; upstream projects keep their own licences.
