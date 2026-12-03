# Fetches every external this project needs into vendor\ and pins it by hash.
# Run once after cloning; then build offline.
param([string]$Root = $PSScriptRoot, [switch]$Force)

$ErrorActionPreference = "Stop"
$vendor = Join-Path $Root "vendor"
New-Item -ItemType Directory -Force $vendor | Out-Null
$manifest = [ordered]@{}

function Info($m) { Write-Host ("[vendor] " + $m) }

function Get-File($url, $out) {
    if ((Test-Path $out) -and -not $Force) { Info ("have " + (Split-Path $out -Leaf)); return }
    Info ("download " + $url)
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $out -TimeoutSec 600
}

# 1. s8n CivSwitchFS-kaiHEN (slop), pinned to a commit so builds are repeatable.
$sha = "c493222ec9b7cb7f8b02980140ad68b52ece6ecc"
$s8nZip = Join-Path $vendor "CivSwitchFS-kaiHEN-$($sha.Substring(0,7)).zip"
Get-File "https://codeload.github.com/s8n/CivSwitchFS-kaiHEN/zip/$sha" $s8nZip
$s8nDir = Join-Path $vendor "CivSwitchFS-kaiHEN"
if ($Force -or -not (Test-Path $s8nDir)) {
    if (Test-Path $s8nDir) { Remove-Item $s8nDir -Recurse -Force }
    $tmp = Join-Path $vendor "s8n-extract"
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    Expand-Archive $s8nZip $tmp -Force
    $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
    Move-Item $inner.FullName $s8nDir
    Remove-Item $tmp -Recurse -Force
    Push-Location $s8nDir
    & npm install --no-audit --no-fund | Out-Host
    Pop-Location
}
$manifest["civswitchfs-kaihen"] = @{ url = "https://github.com/s8n/CivSwitchFS-kaiHEN"; commit = $sha; sha256 = (Get-FileHash $s8nZip -Algorithm SHA256).Hash }

# 2. esptool (flasher backend)
$esptoolZip = Join-Path $vendor "esptool-windows-amd64.zip"
Get-File "https://github.com/espressif/esptool/releases/download/v5.6.0/esptool-v5.6.0-windows-amd64.zip" $esptoolZip
$esptoolDir = Join-Path $vendor "esptool"
if ($Force -or -not (Test-Path (Join-Path $esptoolDir "esptool.exe"))) {
    if (Test-Path $esptoolDir) { Remove-Item $esptoolDir -Recurse -Force }
    Expand-Archive $esptoolZip $esptoolDir -Force
}
$manifest["esptool"] = @{ version = "5.6.0"; sha256 = (Get-FileHash $esptoolZip -Algorithm SHA256).Hash }

# 3. Gezine CivSwitch PicoSwitch source (UF2s are built from it, not shipped)
$gzZip = Join-Path $vendor "CivSwitch-main.zip"
Get-File "https://codeload.github.com/Gezine/CivSwitch/zip/refs/heads/main" $gzZip
$gzDir = Join-Path $vendor "CivSwitch"
if ($Force -or -not (Test-Path $gzDir)) {
    if (Test-Path $gzDir) { Remove-Item $gzDir -Recurse -Force }
    $tmp = Join-Path $vendor "gezine-extract"
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    Expand-Archive $gzZip $tmp -Force
    $inner = Get-ChildItem $tmp -Directory | Select-Object -First 1
    Move-Item $inner.FullName $gzDir
    Remove-Item $tmp -Recurse -Force
}
$manifest["civswitch-gezine"] = @{ url = "https://github.com/Gezine/CivSwitch"; sha256 = (Get-FileHash $gzZip -Algorithm SHA256).Hash }

$manifest | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $vendor "sources.json") -Encoding ASCII
Info "vendor ready. Build Pico UF2s from vendor\CivSwitch\PicoSwitch\build_all.sh, then run BUILD.md step 2-5."
