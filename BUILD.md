# Build instructions

Everything needed to rebuild the app, the ESP32 firmware, the SD payload and the release zip, with the exact file each part comes from.

## Layout

```
README.md                     user instructions
BUILD.md                      this file
flasher-app/app.cs            the whole Windows app (WinForms, C# 5)
flasher-app/app.ico           window icon
flasher-app/app.manifest      app manifest (DPI, asInvoker)
flasher-app/README-FLASHER.md in-app help text
flasher-app/install_prerequisites.ps1   one-click setup (node, python, arduino-cli, core, drivers)
flasher-app/update_firmware.ps1         rebuilds firmware from s8n source, refreshes sd\
esp32-bridge/esp32-bridge.ino           ESP32 feeder firmware (loader on :9026)
esp32-bridge/bridge_types.h             shared types for the sketch
esp32-bridge/tools/gen_payloads.py      bakes persist-bootstrap.js + save-template.bin into payloads.h
esp32-bridge/README-FEEDER.md           firmware notes
tools/gzip_new.py             turns merged firmware images into the .gz resources
tools/build_sd_sets.py        builds sd\ and writes manifest.txt + source.json
tools/seed_s3_patch.py        patches the seed image hash into app.cs (legacy, harmless)
tools/chunk_check.js          verifies the 400,000-char save-template chunking
```

Not in the repo, downloaded or built: `payloads.h` (generated), `*.ino.merged.bin` (built), `firmware-*.bin.gz` (built), `sd\` (downloaded), `pico\*.uf2` (upstream build), `source\` (mirrors this repo).

## 1. Build the app

Needs Windows with the .NET Framework compiler (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).

Resources are firmware gzip files, esptool, and the embedded bridge sources. Build from the repo root after making the `flasher-app` working copy contain the resource files:

```powershell
csc /nologo /target:winexe /platform:anycpu /out:SWITCH2-SAFE-Flasher.exe `
  /win32icon:app.ico /win32manifest:app.manifest `
  /resource:firmware-s3.bin.gz,firmware-s3.bin.gz `
  /resource:firmware-s2.bin.gz,firmware-s2.bin.gz `
  /resource:firmware-esp32.bin.gz,firmware-esp32.bin.gz `
  /resource:esptool.exe,esptool.exe `
  /resource:bridge.ino,bridge.ino `
  /resource:bridge_types.h,bridge_types.h `
  /resource:gen_payloads.py,gen_payloads.py `
  /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
  /r:System.Management.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
  flasher-app/app.cs
```

`esptool.exe` comes from https://github.com/espressif/esptool/releases (5.6.0 used here).

## 2. Build the ESP32 firmware

Prerequisite: the arduino-cli + `esp32:esp32` core installed by `install_prerequisites.ps1`, in `tools\`.

Both sketches need the shared `payloads.h`, generated from s8n's repo. The updater does the whole sequence; by hand:

```powershell
# fetch + build the persistent payload (needs node/npm)
npm install                                   # in the vendored CivSwitchFS-kaiHEN tree
node tools/persist-build.mjs --chain
python tools/gen_payloads.py                  # writes esp32-bridge\payloads.h
```

Then, from `esp32-bridge/`:

```powershell
arduino-cli compile --fqbn "esp32:esp32:esp32s3:FlashSize=4M,PartitionScheme=huge_app,PSRAM=disabled,CDCOnBoot=cdc" --output-dir build-s3 .
arduino-cli compile --fqbn "esp32:esp32:esp32s2:FlashSize=4M,PartitionScheme=huge_app,CPUFreq=240,FlashFreq=80,FlashMode=qio,PSRAM=enabled,CDCOnBoot=cdc" --output-dir build-s2 .
arduino-cli compile --fqbn "esp32:esp32:esp32:FlashSize=4M,PartitionScheme=huge_app,CPUFreq=240,FlashFreq=80,FlashMode=qio" --output-dir build-wroom .
```

Each produces `*.ino.merged.bin` (4 MB, works on 4-32 MB flash). Convert to app resources:

```powershell
python tools/gzip_new.py    # firmware-s3.bin.gz, firmware-esp32.bin.gz
```

The S3 image maps to `firmware-s3.bin.gz`; edit the script paths for S2.

## 3. SD payload

`tools/build_sd_sets.py` downloads s8n's `kaiHEN-*-civswitchfs.zip`, extracts `sdcard/`, copies `bootstrap.bin` to `kaihen\bin\bootstrap.bin`, then writes `manifest.txt` (sha256|size|path) and `source.json`. Output goes next to the exe as `sd\`.

## 4. Pico UF2s

Built upstream from Gezine's CivSwitch repo: `PicoSwitch/` with `build_all.sh` produces `civ7-pico1.uf2`, `civ7-pico1-jis.uf2`, `civ7-pico2.uf2`, `civ7-pico2-jis.uf2`. Put them in `pico\` next to the exe. This app only copies them to the BOOTSEL drive.

## 5. Package the release

```powershell
Compress-Archive -Path .\package\* -DestinationPath CivSwitchFS-kaiHEN-Safe-Edition.zip -CompressionLevel Optimal
```

Package contents: exe, `install_prerequisites.ps1`, `update_firmware.ps1`, `sd\`, `pico\`, `source\`, `README-FLASHER.md`.

## One-command bootstrap (everything from outside this repo)

```powershell
powershell -ExecutionPolicy Bypass -File bootstrap_sources.ps1
```

Fetches into `vendor\` and pins by hash in `vendor\sources.json`:

- s8n CivSwitchFS-kaiHEN at a fixed commit (`c493222`), plus `npm install` for esbuild
- esptool 5.6.0 Windows build
- Gezine CivSwitch source, which contains `PicoSwitch/` for building the UF2s

Still manual after that, because they need a compiler: the ESP32 core (`install_prerequisites.ps1` does it) and the Pico UF2 build (`vendor\CivSwitch\PicoSwitch\build_all.sh`).
