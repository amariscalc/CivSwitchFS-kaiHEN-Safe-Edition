# SWITCH2 SAFE feeder - automatic CivSwitchFS persistence install

ESP32-S3 firmware that keeps the air-gapped `SWITCH2` AP and the Nintendo
connectivity-check spoof, and adds one thing: **the moment a console connects
with Gezine's stock Remote JS Loader running on `:9026`, the ESP32 installs the
CivSwitchFS persistent image by itself.**

No PC, no serial script. The console joins the AP, the loader comes up (Pico
chat payload, or a save that already carries the stock loader), the ESP32 feeds
it, and after a reboot the console runs CivSwitchFS from the trigger save.

## What gets sent

Exactly the same sequence `tools/persist-install.mjs` sends from a PC, against
the **unmodified Gezine loader**:

| # | message | size |
|---|---|---|
| 1 | `persist-bootstrap.js` (creates `__cfsPersistInstaller`) | 206,370 B |
| 2-5 | save template as 4 x 400,000-char base64 chunks (`stageChunk`) | 1,546,308 chars |
| 6 | `installFromTemplate()` - writes `XSTRIG.Civ7Save` + commit | ~350 B |

The loader limit is 512,000 bytes per connection; the biggest message is
400,310 bytes.

Both payloads are baked into `payloads.h` at build time and streamed out of
flash, so the firmware needs no SD card, no LittleFS, and no upload step.

## Requirements

- ESP32-S3, 16 MB flash, 8 MB PSRAM (the one already on `COM12`)
- Console on the `SWITCH2` AP, Gezine stock loader up on `:9026`
- Free save space for the ~1.5 MB trigger save
- Do not power off the console while the install is writing

A 4 MB WROOM build cannot hold the baked template; it needs a custom partition
table and a smaller app, or the template left out (then it only works on a
console that already has a Gezine trigger).

## Build

`payloads.h` is generated, not edited:

```powershell
python CivSwitch-SerialBridge\esp32-bridge\tools\gen_payloads.py
```

It reads `civswitch-pico\vendor\CivSwitchFS-kaiHEN-slop\dist\persist\`
(`persist-bootstrap.js` + `save-template.bin`, template SHA-256 checked) and
refuses to run on a fingerprint mismatch.

```powershell
& 'C:\Program Files\Arduino IDE\resources\app\lib\backend\resources\arduino-cli.exe' compile `
  --fqbn 'esp32:esp32:esp32s3:FlashSize=16M,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,USBMode=hwcdc,CDCOnBoot=cdc' `
  --output-dir build-cfs CivSwitch-SerialBridge\esp32-bridge
```

Current image: 2,689,675 bytes of 3,145,728 (85%).

## Flash

```powershell
esptool --port COM12 --baud 460800 write-flash -z 0x0 build-cfs\esp32-bridge.ino.merged.bin
```

## Use

1. Console joins `SWITCH2` (WPA2, `12345678`), no captive-portal popup.
2. Start the stock loader as usual (Pico chat payload or an existing trigger).
3. The ESP32 retries every 60 s for up to 40 minutes, so a loader that appears
   20 minutes into the Pico macro is still picked up.
4. Serial log shows `[FEED] sending bootstrap`, then four template chunks, then
   `Installed. Restart the game, then open Load Game menu.`
5. Reboot the console, `Load Game` -> the CivSwitchFS save runs.

## Web UI

`http://192.168.4.1/` - consoles, installer state, progress, last log, and:

| endpoint | action |
|---|---|
| `GET /status.json` | machine-readable state |
| `GET /feed?ip=192.168.4.2` | feed now, manual |
| `GET /auto` | toggle auto-feed |
| `GET /rearm` | clear the fed/failed ledger |
| `GET /log` | recent log text |

Serial commands: `STATUS`, `SCAN`, `SEND <ip> <port> <len>`, `FEED`, `REARM`,
`AUTO ON|OFF`.

## Safety notes

- Auto-feed fires once per console MAC per ESP32 boot, and only after a real JS
  probe (`esp32-probe`) answers, so a random TCP service is never fed.
- The install replaces the trigger save and disables the intro cinematics,
  same as the PC installer. All single-player Civ7 saves are wiped by the
  template install - back them up first.
- The image baked here is the `civswitchfs-0.1.0+kaihen` chain. The kaiHEN half
  needs `/kaihen/...` files on the console SD card; without them the promotion
  still takes effect and kaiHEN reports missing files.
- The FS payload's race carries the brick risk documented in
  `CivSwitchFS-kaiHEN-slop/BRICK_RISKS.md`. Booting into it automatically
  means every boot runs the race. Read that file before leaving this armed.

## Not tested on hardware yet

The firmware compiles and the protocol/chunk math matches the PC installer, but
no console or ESP32 was available for this build. First run should be watched on
the serial monitor with `AUTO OFF`, then a manual `FEED`.
