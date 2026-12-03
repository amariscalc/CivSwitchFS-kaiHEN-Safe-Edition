# CivSwitchFS-kaiHEN Safe Edition

A one-click Windows app for flashing the CivSwitchFS-kaiHEN Safe Edition firmware to an
ESP32-S3 or an ESP32-WROOM-32E. The firmware images and esptool are built into
the EXE. There is no file picker, no baud setting, and no board menu.

Version 1.1 carries the automatic CivSwitchFS installer: when a console joins
the board's Wi-Fi with Gezine's stock Remote JS Loader on `:9026`, the board
installs the persistent image by itself.

## Requirements

- Windows 10 or Windows 11, 64-bit
- One supported board:
  - ESP32-S3 with 16 MB flash (recommended)
  - ESP32-S2 (LOLIN S2 Mini and other 4 MB S2 boards)
  - ESP32-WROOM-32E with 4 MB flash (or larger)
- USB data cable
- The board connected to the PC

The app does not need administrator rights. It uses the .NET Framework that
ships with Windows.

## How to flash

1. Plug the board into the PC with a USB data cable.
2. Double-click `SWITCH2-SAFE-Flasher.exe`.
3. Wait for the board name and port to appear.
4. Click **FLASH SWITCH2 SAFE**.
5. Confirm the warning. The board is erased and rewritten.
6. Wait for **DONE - SWITCH2 SAFE**. Do not unplug the board while the
   progress bar is moving.

The app reads the chip type and picks the correct built-in image:

- ESP32-S3 uses the 16 MB image.
- ESP32-S2 uses the 4 MB S2 image (`huge_app`, PSRAM enabled).
- ESP32-WROOM-32E uses the 4 MB image.

The first run may show a Windows "Unknown Publisher" warning because the app
is unsigned. Click **Run** once. The app has no installer and makes no network
connections.

## After flashing

The board starts its own isolated Wi-Fi network:

- SSID: `SWITCH2`
- Password: `12345678`
- Security: WPA2
- Homepage: `http://192.168.4.1`
- No internet path, no router uplink, no NAT

The homepage shows the console count plus the installer panel: state, target
console, progress, log, and buttons for `Feed now`, auto-feed toggle, and
`Re-arm`.

Auto-feed: the board probes the stock loader with a small JS eval, then sends
the CivSwitchFS persistence bootstrap (206 KB) and the pristine Civ VII save
template (four base64 chunks), then `installFromTemplate()` writes the trigger
save. Retries every 60 s for 40 minutes. One install per console MAC per board
boot.

The install wipes all Civ7 single-player saves and needs the loader session to
stay alive; do not power the console off while the progress bar on the board's
page is moving.

On the ESP32-S3, the serial relay runs over the native USB CDC port. On the
WROOM-32E it runs over the board's USB-UART bridge, normally CH340 or CP210x.

## SD card files (kaiHEN 20261201)

`SD CARD FILES` (top right) opens a drive picker. Ready drives are listed,
removable first, with label, type, size, free space and file system.

**No drive is preselected and nothing is written automatically.** You select
the card, the summary shows its free space against the 59 MB payload, and only
then does `INJECT` become clickable. It asks once more, naming the drive.

It writes `hbmenu.nro`, `kaihen\…` (including `bin\attach\subsdk`, `lib\…`,
`system.json`, `kaihen-civswitch.json`, `payload.js`) and
`switch\ounceshell\ounceshell.nro`, using the `sd\` folder next to the app.
Every file is hashed against `sd\manifest.txt` before and after the copy; a
mismatch aborts and names the file. Existing kaihen/switch/hbmenu files are
overwritten, nothing else on the card is touched, no format and no partition
changes.

CLI test path: `SWITCH2-SAFE-Flasher.exe --sd-copy <empty folder>` copies and
verifies to that folder. It never picks a drive by itself.

## Updating the firmware from s8n

On launch the app asks GitHub for the current `slop` head and compares it with
the commit the active firmware was built from. Up to date: one log line.
Newer: the log shows `Update available: s8n <sha> (<subject>)` and the button
becomes red `UPDATE <sha>`.

`UPDATE FROM S8N` downloads that branch, rebuilds the persistent payload,
regenerates the baked header, compiles both merged images, then offers to flash
the board straight away when one is connected.

Set `SWITCH2_AUTO_UPDATE=1` to skip the click: when a newer commit is found the
build starts by itself at launch. Add `SWITCH2_AUTO_FLASH=1` to also flash the
board the moment the build finishes, without dialogs. Both need a board already
detected for the flash half; with none connected the app just reports that the
new firmware is ready.

What it needs on the PC, in PATH:

- `node` and `npm` (esbuild is installed by the updater)
- `python`
- `arduino-cli` with the ESP32 core 3.x (Arduino IDE's bundled copy is found
  automatically)

The text next to the flash log shows which firmware will be flashed:
`built-in v1.1` or `s8n <commit> / <payload version>`.

The updater writes `firmware-s3.bin`, `firmware-esp32.bin` and `manifest.json`
to the app data folder under `fw\`. Each file is checked against its manifest
SHA-256 before it is used, and the 16 MB / 4 MB sizes must match.

Command line equivalent:

```powershell
powershell -ExecutionPolicy Bypass -File update_firmware.ps1
powershell -ExecutionPolicy Bypass -File update_firmware.ps1 -Force
```

It exits 0 when the images are current or freshly built, and 1 with a message
when a tool is missing or a build fails. `-Force` rebuilds even when the
upstream commit did not change.

## Port detection

The app scans the serial ports and selects the board automatically. It
prefers CH343, native Espressif USB, CP210x, CH340, and FTDI adapters, in that
order. It then checks the chip type. A non-supported ESP32 variant is skipped.

If the board is not found, try another USB cable or port and wait a few
seconds; the app rescans by itself.

Close Arduino IDE, PlatformIO, PuTTY, or any serial monitor that may be holding
the port. WROOM-32E boards with a CH340 or CP210x bridge may need that USB-UART
driver installed once.

## Temporary files

On first launch the app extracts its built-in esptool and firmware to one of
these locations, whichever is writable:

1. `%LOCALAPPDATA%\SWITCH2Flasher`
2. `SWITCH2Flasher-data` beside the EXE
3. `%USERPROFILE%\SWITCH2Flasher`
4. `%TEMP%\SWITCH2Flasher`

The folder is about 50 MB, because both images now carry the baked installer.
It is reused on later launches and can be deleted when the app is not running.

## Firmware

ESP32-S3 image:

- 16 MB merged image
- SHA-256: `72F919CC34D50D0B71414B5FA39DD2BF1ED60C0375986FAC34C1D58A5C2063C8`
- For ESP32-S3 with 16 MB flash only
- Build: `app3M_fat9M_16MB`, 85% of the app partition

ESP32-WROOM-32E image:

- 4 MB merged image
- SHA-256: `83F030059B08D36B812DE77329CEE22426A7FBE16B4B5A42EDEDA0A7494CD967`
- For classic ESP32 boards with 4 MB flash
- Built with the `huge_app` partition table, 86% of the app partition

ESP32-S2 image:

- 4 MB merged image
- SHA-256: `9406F97FCA1268822A3AADC188E9DEDC82A25F659E328D7AD52A4B02226E4D47`
- For LOLIN S2 Mini and other 4 MB ESP32-S2 boards
- `huge_app` partition table, PSRAM enabled, CDC on boot

Baked payload: CivSwitchFS-kaiHEN `slop` HEAD `c493222` (2026-12-01),
payload version v6, stage 185,507 B, bootstrap 205,958 B.

Flashing erases the previous firmware, including any old PS5 autoloader.

The matching source is in `SWITCH2-SAFE-source.zip`. Regenerate the baked
payload with `esp32-bridge/tools/gen_payloads.py` after updating the vendored
CivSwitchFS-kaiHEN tree.

## Troubleshooting

- **No board found:** use a data cable, not a charge-only cable. Try a rear
  USB port. Install the CH340 or CP210x driver if Windows shows an unknown
  device.
- **Access denied or file in use:** close serial monitors and retry.
- **Flash failed:** reconnect the board, wait for it to be detected again, and
  press **TRY AGAIN**.
- **Windows blocks the EXE:** open File Properties and choose **Unblock**, or
  click **Run** on the SmartScreen prompt.

## Manual command line

The app has a hidden `--auto` mode for testing. It prints nothing to a console;
the result is written to `SWITCH2Flasher-data\auto.log` and the exit code is
`0` on success.

```powershell
.\SWITCH2-SAFE-Flasher.exe --auto
```

## Credits

- **Gezine** - CivSwitch, Remote JS Loader, save-XSS trigger installer
- **Nerisma** - CivSwitchFS fsp-srv promotion and persistence research
- **s8n** - CivSwitchFS-kaiHEN integration, persistent image, tooling
- **Ave** - kaiHEN compatibility updates and release packaging
- **Kurumuz** - improved ns2jb fork, filesystem groundwork
- **Alula** - thanks
- **Slapah** - ns2jb filesystem port to CivSwitch
- **Pepsipu** - ns2jb fork
- Netflix-N-Hack / ufm42 - chat-XSS core references
- Element2424 - Pico-Switch-Controller base

