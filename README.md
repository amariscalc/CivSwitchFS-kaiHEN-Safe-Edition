# CivSwitchFS-kaiHEN Safe Edition

A one-click Windows app that puts CivSwitchFS-kaiHEN on your Switch 2, and gets the kaiHEN files onto your SD card.

You do this once with a PC. After that the console does the work by itself.

## Why "Safe Edition"

Because everything runs on an **offline network**. The ESP32 creates its own isolated Wi-Fi access point with no internet uplink. The console joins that network, and the only thing it can reach is the ESP32.

- No NAT, no router uplink, no forwarding, so the console cannot talk to Nintendo while it is on `SWITCH2`.
- DNS answers only the connectivity-check hosts the console insists on, with the reply it expects, so it joins without a captive-portal popup.
- The payloads, the save template and the SD files are either baked into the app or downloaded **by the PC**, never by the console.
- The PC only touches the network for its own downloads during setup and updates.

So "Safe Edition" does not mean the exploit is risk-free; it means the console never sits on a network that reaches the internet while the exploit is being fed.

## What you need

- A Switch 2 with Civilization VII 1.0.0 (physical cart)
- One ESP32 board: ESP32-S3, ESP32-S2 (LOLIN S2 Mini) or ESP32-WROOM. Any flash size from 4 MB up.
- Optional: a Raspberry Pi Pico or Pico 2 if you want the Pico to type the chat payload for you
- A microSD card
- A Windows 10 or 11 PC for the first setup

## Step 1 - install the prerequisites yourself

The app no longer installs these for you. Install them once on the PC, in this order.

1. **Node.js 20 or newer** - https://nodejs.org/en/download - take the LTS Windows installer. Check with `node -v`.
2. **Python 3.10 or newer** - https://www.python.org/downloads/windows/ - tick "Add python.exe to PATH" during install. Check with `python --version`.
3. **arduino-cli** - https://arduino.github.io/arduino-cli/latest/installation/ - download the Windows 64-bit zip, unpack it anywhere, add that folder to PATH. Check with `arduino-cli version`.
4. **ESP32 core for arduino-cli** - run once in a terminal:
   ```powershell
   arduino-cli core update-index
   arduino-cli core install esp32:esp32
   ```
   That is the ~1.5 GB download. Check with `arduino-cli core list` and look for `esp32:esp32`.

5. **USB serial drivers, only if the board is not detected**

   | board | driver | where |
   |---|---|---|
   | ESP32-S3, ESP32-S2 boards with CH343/CH340 | WCH CH343SER / CH341SER | https://www.wch-ic.com/downloads/category/30.html |
   | boards with CP210x | Silicon Labs CP210x VCP | https://www.silabs.com/developers/usb-to-uart-bridge-vcp-drivers |
   | boards with FTDI | FTDI VCP | https://ftdichip.com/drivers/vcp-drivers/ |

   These install kernel drivers and need administrator rights. Picos need nothing; BOOTSEL shows up as a normal USB drive.

The app needs `csc.exe`, which ships with Windows (.NET Framework). Nothing to install.

## Step 2 - flash the ESP32

1. Plug the ESP32 into the PC.
2. Pick the firmware in the dropdown: **CivSwitchFS-kaiHEN**.
3. Press **FLASH FIRMWARE** and wait for `DONE`.

The ESP32 now creates its own Wi-Fi network called `SWITCH2`, password `12345678`, page `http://192.168.4.1` unless you changed the address.

> The ESP32's address is **192.168.4.1 by default**. If you changed it, use your own address everywhere this guide says `192.168.4.1`: the web page, the console's gateway and the DHCP leases. The console must sit in the same subnet as the ESP32, otherwise it will not see the page or the payload feed.

## Step 3 - put the kaiHEN files on the SD card

1. Put the microSD card in the PC.
2. Press **SD CIV7 FILES**.
3. Pick the card in the list. Make sure it is the SD card, not a hard drive.
4. Press **INJECT**.

Every file is checked with a hash before and after the copy. If a check fails, nothing is left half-written. You only repeat this step when the app tells you a new release is out.

## Step 4 - first run

1. Put the SD card back in the console.
2. On the console, join the `SWITCH2` Wi-Fi.
3. Start Civilization VII. When the game is sitting at the stock loader, the ESP32 sends it the persistent payload by itself. Watch `http://192.168.4.1` if you want to see progress.
4. When it says **installed**, reboot the console and choose **Load Game**.

You now have CivSwitchFS-kaiHEN running from the save.

## After that: no PC needed for new saves

Once the ESP32 is flashed and the SD card is prepared, the PC is not part of the loop any more.

- Making a new save, or loading an old one, happens on the console alone.
- The ESP32 only carries the payload; the console pulls it from the save when you load the game.
- Keep the ESP32 plugged in or nearby if you want it to feed a fresh console, but a console that already has the payload does not need it.

Two things can still send you back to the PC:

1. **Updating the SD card.** When kaiHEN gets a new release, press **UPDATE FROM S8N**, then **SD CIV7 FILES** and **INJECT** again. That is the only routine reason to use the PC.
2. **A stale save.** Sometimes the trigger save goes bad: the game hangs on load, or the exploit stops firing. When that happens, remake the save with the ESP32 again and flash the SD card fresh. Both together, not one at a time.

## Pico (optional)

If you use the Pico method instead of a save, press **FLASH PICO (BOOTSEL)**:

1. Hold **BOOTSEL**, plug the Pico in, release.
2. Pick Pico 1 or Pico 2 and US or JIS.
3. Press **FLASH**.

The status next to the button shows `pico: BOOTSEL X:` when the board is ready.

## Notes

- The ESP32 firmware works on 4-32 MB boards. Extra flash is unused.
- SD files are checked against a manifest; the app downloads the latest release itself.
- kaiHEN gives homebrew full system access, including NAND. Use it on your own console and read the upstream warnings.

## Credits

**Exploit and loader**

- **Gezine** - CivSwitch, the Remote JS Loader and the save-XSS trigger installer this app drives
- **ItsNerisma** - CivSwitchFS: the fsp-srv promotion and the persistent image research
- **s8n** - CivSwitchFS-kaiHEN: kaiHEN integration, the persistent chain and the tooling this app rebuilds
- **Ave** - kaiHEN compatibility updates and release packaging

**Filesystem groundwork**

- **Kurumuz** - kaiHEN and the improved ns2jb fork that laid the filesystem groundwork
- **Slapah** - ns2jb filesystem port to CivSwitch
- **Pepsipu** - ns2jb fork

**kaiHEN files shipped on the SD card**

- **ouncebrew** - kaiHEN releases, libounce and OunceShell
- **kurumuz** - OunceShell
- **switchbrew** - service documentation

**Launcher**

- **Alula** - switch-artemis-launcher, the Seedsow launcher save and its HTTP server

**Testing**

- **Dr Yenyen**
- **Anonymous**

**Earlier references**

- Netflix-N-Hack and ufm42 - the chat-XSS core this chain descends from
- Element2424 - Pico-Switch-Controller, the base of the Pico firmware

The original code in this repository is MIT. Every upstream project keeps its own licence and terms; see their repositories before redistributing binaries.

## Tested hardware

Only the **ESP32-S3** build has actually been flashed and used on hardware.

- ESP32-S2 and ESP32-WROOM images compile, but nobody has run them yet.
- Pico flashing was not tested on a real Pico.
- Everything else in this README was exercised on the S3 board.

If you run the S2 or WROOM build, please open an issue with what happened.


## Building from source

See [BUILD.md](BUILD.md) for every file, its location and the exact build commands for the app, the ESP32 firmware, the SD payload and the release zip.



## Third-party bundle

Everything external lives in two places: endor/sources.json (pinned commits, versions, SHA-256, refreshed daily by GitHub Actions) and the [endor-latest](https://github.com/soniciso1/CivSwitchFS-kaiHEN-Safe-Edition/releases/tag/vendor-latest) release, which holds endor-bundle.zip with the actual s8n source, esptool and Gezine source. ootstrap_sources.ps1 rebuilds the same layout locally.








