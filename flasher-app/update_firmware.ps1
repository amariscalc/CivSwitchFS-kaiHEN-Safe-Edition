# Build a fresh SWITCH2 SAFE feeder firmware from s8n's latest CivSwitchFS-kaiHEN.
#
# - downloads the current slop branch head
# - rebuilds the persistent image (tools/persist-build.mjs --chain)
# - regenerates the baked payload header (tools/gen_payloads.py)
# - compiles the ESP32-S3 and ESP32-WROOM merged images
# - writes firmware-s3.bin, firmware-esp32.bin and manifest.json to OutDir
#
# The flasher app picks those files up automatically; the embedded images stay
# as the fallback.
#
# Requires on this PC: node + npm, python, arduino-cli with the esp32 core.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File update_firmware.ps1
#   powershell -ExecutionPolicy Bypass -File update_firmware.ps1 -Force

param(
    [string]$Root = "",
    [string]$OutDir = (Join-Path $env:LOCALAPPDATA "SWITCH2Flasher\fw"),
    [switch]$Force,
    [string]$ArduinoCli = ""
)

$ErrorActionPreference = "Stop"
$repo = "s8n/CivSwitchFS-kaiHEN"
$branch = "slop"

if (-not $Root) {
    $Root = $PSScriptRoot
    if (-not (Test-Path (Join-Path $Root "civswitch-pico")) -and
        -not (Test-Path (Join-Path $Root "source"))) {
        $Root = Split-Path $PSScriptRoot -Parent
    }
}

function Info($message) { Write-Host ("[update] " + $message) }

function Find-Tool($name, $fallbacks) {
    foreach ($candidate in $fallbacks) {
        if ($candidate -and (Test-Path $candidate)) { return $candidate }
    }
    $cmd = Get-Command $name -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

try {
    # A packaged copy keeps the source trees under "source"; the workspace
    # layout has them at the root.
    if (-not (Test-Path (Join-Path $Root "civswitch-pico\vendor\CivSwitchFS-kaiHEN-slop")) -and
        (Test-Path (Join-Path $Root "source\civswitch-pico\vendor\CivSwitchFS-kaiHEN-slop"))) {
        $Root = Join-Path $Root "source"
    }

    $vendor = Join-Path $Root "civswitch-pico\vendor\CivSwitchFS-kaiHEN-slop"
    $bridge = Join-Path $Root "CivSwitch-SerialBridge\esp32-bridge"
    $gen = Join-Path $bridge "tools\gen_payloads.py"
    if (-not (Test-Path $vendor)) {
        Info "no local vendor tree; creating $vendor"
        New-Item -ItemType Directory -Force $vendor | Out-Null
    }
    if (-not (Test-Path $gen)) { throw "Payload generator missing: $gen" }

    if (-not $ArduinoCli) {
        $ArduinoCli = Find-Tool "arduino-cli" @(
            "C:\Program Files\Arduino IDE\resources\app\lib\backend\resources\arduino-cli.exe",
            (Join-Path $env:LOCALAPPDATA "Programs\Arduino IDE\resources\app\lib\backend\resources\arduino-cli.exe")
        )
    }
    $node = Find-Tool "node" @()
    $npm = Find-Tool "npm" @()
    $python = Find-Tool "python" @()
    if (-not $ArduinoCli) { throw "arduino-cli not found; pass -ArduinoCli <path>" }
    if (-not $node) { throw "node not found in PATH" }
    if (-not $npm) { throw "npm not found in PATH" }
    if (-not $python) { throw "python not found in PATH" }

    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $portableArduino = Join-Path $Root "tools\arduino15"
    if (Test-Path $portableArduino) {
        $env:ARDUINO_DIRECTORIES_DATA = $portableArduino
        $env:ARDUINO_DIRECTORIES_USER = $portableArduino
    }
    $portableTmp = Join-Path $Root "tools\tmp"
    if (Test-Path $portableTmp) { $env:TEMP = $portableTmp; $env:TMP = $portableTmp }
    $statePath = Join-Path $OutDir "upstream.json"

    Info "querying $repo@$branch"
    $headers = @{ "User-Agent" = "switch2-safe-updater" }
    $commit = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$repo/commits/$branch" -TimeoutSec 60
    $sha = $commit.sha
    $short = $sha.Substring(0, 7)
    Info ("head " + $short + " " + ($commit.commit.message -split "`n")[0])

    if (-not $Force -and (Test-Path $statePath)) {
        $state = Get-Content $statePath -Raw | ConvertFrom-Json
        if ($state.upstreamSha -eq $sha) {
            $s3 = Join-Path $OutDir "firmware-s3.bin"
            $wroom = Join-Path $OutDir "firmware-esp32.bin"
            if ((Test-Path $s3) -and (Test-Path $wroom)) {
                Info "already up to date ($short)"
                exit 0
            }
        }
    }

    $work = Join-Path ([IO.Path]::GetTempPath()) ("switch2-update-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $work | Out-Null
    $zip = Join-Path $work "src.zip"
    Info "downloading $short"
    Invoke-WebRequest -UseBasicParsing -Uri "https://codeload.github.com/$repo/zip/$sha" -OutFile $zip -TimeoutSec 180
    Expand-Archive -Path $zip -DestinationPath $work -Force
    $source = Get-ChildItem $work -Directory | Where-Object { $_.Name -like "CivSwitchFS-kaiHEN-*" } | Select-Object -First 1
    if (-not $source) { throw "unexpected archive layout" }

    Info "syncing source tree"
    Get-ChildItem $source.FullName -Recurse -File |
        Where-Object { $_.FullName -notmatch "\\node_modules\\|\\\.git\\" } |
        ForEach-Object {
            $rel = $_.FullName.Substring($source.FullName.Length + 1)
            $target = Join-Path $vendor $rel
            New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
            Copy-Item $_.FullName $target -Force
        }

    Info "npm install (esbuild)"
    Push-Location $vendor
    try {
        & $npm install --no-audit --no-fund 2>&1 | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) { throw "npm install failed ($LASTEXITCODE)" }

        Info "building persistent chain image"
        & $node "tools/persist-build.mjs" --chain 2>&1 | ForEach-Object { Write-Host $_ }
        if ($LASTEXITCODE -ne 0) { throw "persist-build failed ($LASTEXITCODE)" }
    }
    finally {
        Pop-Location
    }

    $imageMeta = Get-Content (Join-Path $vendor "dist\persist\install-image.json") -Raw | ConvertFrom-Json
    Info ("image " + $imageMeta.version + " " + $imageMeta.bytes + " bytes")

    Info "regenerating baked payload header"
    & $python $gen 2>&1 | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "gen_payloads failed ($LASTEXITCODE)" }

    $s3Build = Join-Path $work "build-s3"
    $s2Build = Join-Path $work "build-s2"
    $wroomBuild = Join-Path $work "build-wroom"
    $s3Fqbn = "esp32:esp32:esp32s3:FlashSize=16M,PSRAM=opi,PartitionScheme=app3M_fat9M_16MB,USBMode=hwcdc,CDCOnBoot=cdc"
    $s2Fqbn = "esp32:esp32:esp32s2:FlashSize=4M,PartitionScheme=huge_app,CPUFreq=240,FlashFreq=80,FlashMode=qio,PSRAM=enabled,CDCOnBoot=cdc"
    $wroomFqbn = "esp32:esp32:esp32:FlashSize=4M,PartitionScheme=huge_app,CPUFreq=240,FlashFreq=80,FlashMode=qio"

    Info "compiling ESP32-S3 image"
    & $ArduinoCli compile --fqbn $s3Fqbn --build-path (Join-Path $work "arduino-s3") --output-dir $s3Build $bridge 2>&1 | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "S3 compile failed ($LASTEXITCODE)" }

    Info "compiling ESP32-S2 image"
    & $ArduinoCli compile --fqbn $s2Fqbn --build-path (Join-Path $work "arduino-s2") --output-dir $s2Build $bridge 2>&1 | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "S2 compile failed ($LASTEXITCODE)" }

    Info "compiling ESP32-WROOM image"
    & $ArduinoCli compile --fqbn $wroomFqbn --build-path (Join-Path $work "arduino-wroom") --output-dir $wroomBuild $bridge 2>&1 | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0) { throw "WROOM compile failed ($LASTEXITCODE)" }

    $s3Merged = Join-Path $s3Build "esp32-bridge.ino.merged.bin"
    $s2Merged = Join-Path $s2Build "esp32-bridge.ino.merged.bin"
    $wroomMerged = Join-Path $wroomBuild "esp32-bridge.ino.merged.bin"
    if (-not (Test-Path $s3Merged)) { throw "S3 merged image missing" }
    if (-not (Test-Path $s2Merged)) { throw "S2 merged image missing" }
    if (-not (Test-Path $wroomMerged)) { throw "WROOM merged image missing" }

    # Keep a copy so a broken build never replaces a working pair.
    $s3Out = Join-Path $OutDir "firmware-s3.bin"
    $s2Out = Join-Path $OutDir "firmware-s2.bin"
    $wroomOut = Join-Path $OutDir "firmware-esp32.bin"
    $s3Tmp = $s3Out + ".new"
    $s2Tmp = $s2Out + ".new"
    $wroomTmp = $wroomOut + ".new"
    Copy-Item $s3Merged $s3Tmp -Force
    Copy-Item $s2Merged $s2Tmp -Force
    Copy-Item $wroomMerged $wroomTmp -Force
    Move-Item $s3Tmp $s3Out -Force
    Move-Item $s2Tmp $s2Out -Force
    Move-Item $wroomTmp $wroomOut -Force

    $s3Hash = (Get-FileHash $s3Out -Algorithm SHA256).Hash
    $s2Hash = (Get-FileHash $s2Out -Algorithm SHA256).Hash
    $wroomHash = (Get-FileHash $wroomOut -Algorithm SHA256).Hash
    $manifest = [ordered]@{
        upstreamSha   = $sha
        upstreamShort = $short
        subject       = ($commit.commit.message -split "`n")[0]
        payloadVersion = $imageMeta.version
        payloadBytes  = $imageMeta.bytes
        s3Sha256      = $s3Hash
        s2Sha256      = $s2Hash
        esp32Sha256   = $wroomHash
        s3Bytes       = (Get-Item $s3Out).Length
        s2Bytes       = (Get-Item $s2Out).Length
        esp32Bytes    = (Get-Item $wroomOut).Length
        builtAt       = (Get-Date).ToString("o")
    }
    $manifest | ConvertTo-Json | Set-Content -Encoding ASCII (Join-Path $OutDir "manifest.json")
    $manifest | ConvertTo-Json | Set-Content -Encoding ASCII $statePath

    Info "refreshing SD card files from the latest s8n release"
    try {
        $rel = Invoke-RestMethod -Headers @{ "User-Agent" = "switch2-safe-updater" } -Uri "https://api.github.com/repos/s8n/CivSwitchFS-kaiHEN/releases/latest" -TimeoutSec 60
        $asset = $rel.assets | Where-Object { $_.name -like "*civswitchfs*.zip" } | Select-Object -First 1
        if ($asset) {
            $sdZip = Join-Path $work "sd.zip"
            Invoke-WebRequest -UseBasicParsing -Uri $asset.browser_download_url -OutFile $sdZip -TimeoutSec 300
            $sdTmp = Join-Path $work "sd"
            Expand-Archive $sdZip -DestinationPath $sdTmp -Force
            $sdDst = Join-Path $Root "sd"
            if (Test-Path $sdDst) { Remove-Item $sdDst -Recurse -Force }
            New-Item -ItemType Directory -Force $sdDst | Out-Null
            $root = Get-ChildItem $sdTmp -Directory | Select-Object -First 1
            $base = if ($root) { $root.FullName } else { $sdTmp }
            Copy-Item (Join-Path $base "sdcard\*") $sdDst -Recurse -Force
            $boot = Join-Path $base "bootstrap.bin"
            if (Test-Path $boot) {
                New-Item -ItemType Directory -Force (Join-Path $sdDst "kaihen\bin") | Out-Null
                Copy-Item $boot (Join-Path $sdDst "kaihen\bin\bootstrap.bin") -Force
            }
            $lines = @()
            Get-ChildItem $sdDst -Recurse -File | Where-Object { $_.Name -ne "manifest.txt" -and $_.Name -ne "source.json" } | ForEach-Object {
                $relPath = $_.FullName.Substring($sdDst.Length + 1)
                $lines += ((Get-FileHash $_.FullName -Algorithm SHA256).Hash + "|" + $_.Length + "|" + $relPath)
            }
            $lines | Set-Content (Join-Path $sdDst "manifest.txt") -Encoding ASCII
            ('{"tag":"' + $rel.tag_name + '"}') | Set-Content (Join-Path $sdDst "source.json") -Encoding ASCII
            Info ("SD refreshed to " + $rel.tag_name)
        }
    } catch { Info ("SD refresh skipped: " + $_.Exception.Message) }
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue

    Info "DONE $short $($imageMeta.version)"
    Info ("s3   " + $s3Hash)
    Info ("s2   " + $s2Hash)
    Info ("wroom " + $wroomHash)
    exit 0
}
catch {
    Write-Host ("[update] FAILED: " + $_.Exception.Message)
    exit 1
}


