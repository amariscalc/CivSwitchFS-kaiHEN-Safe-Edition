# Downloads portable Node.js, Python and arduino-cli into <Root>\tools and
# installs the ESP32 Arduino core for the firmware updater.
# Drivers are not installed here: they need admin and a vendor installer.

param(
    [string]$Root = $PSScriptRoot,
    [switch]$SkipCore,
    [switch]$Drivers,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$tools = Join-Path $Root "tools"
$tmp = Join-Path $tools "tmp"
New-Item -ItemType Directory -Force $tmp | Out-Null
$env:TEMP = $tmp
$env:TMP = $tmp
$env:TMPDIR = $tmp
New-Item -ItemType Directory -Force $tools | Out-Null

function Test-Exe($path, $arguments) {
    if (-not (Test-Path $path)) { return $false }
    try { & $path @arguments *> $null; return ($LASTEXITCODE -eq 0) } catch { return $false }
}
function Info($m) { Write-Host ("[setup] " + $m) }

function Fetch($url, $out) {
    Info ("download " + $url)
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $out -TimeoutSec 600
}

function Unpack($zip, $dest) {
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    New-Item -ItemType Directory -Force $dest | Out-Null
    Expand-Archive -Path $zip -DestinationPath $dest -Force
}

function StripSingleFolder($dest) {
    $items = Get-ChildItem $dest
    if ($items.Count -eq 1 -and $items[0].PSIsContainer) {
        $inner = $items[0].FullName
        Get-ChildItem $inner -Force | ForEach-Object { Move-Item $_.FullName $dest -Force }
        Remove-Item $inner -Recurse -Force
    }
}

$work = Join-Path $env:TEMP ("switch2-setup-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Force $work | Out-Null

try {
    # Node.js LTS (x64 zip)
    $nodeDir = Join-Path $tools "node"
    if ($Force -or -not (Test-Exe (Join-Path $nodeDir "node.exe") @("-v"))) {
        if (Test-Path $nodeDir) { Remove-Item $nodeDir -Recurse -Force }
        $index = Invoke-RestMethod -Uri "https://nodejs.org/dist/index.json" -TimeoutSec 120
        $lts = $index | Where-Object { $_.lts } | Select-Object -First 1
        $ver = $lts.version
        $zip = Join-Path $work "node.zip"
        Fetch ("https://nodejs.org/dist/$ver/node-$ver-win-x64.zip") $zip
        Unpack $zip $nodeDir
        StripSingleFolder $nodeDir
    }
    Info ("node " + (& (Join-Path $nodeDir "node.exe") -v))

    # Python embeddable
    $pyDir = Join-Path $tools "python"
    if ($Force -or -not (Test-Exe (Join-Path $pyDir "python.exe") @("--version"))) {
        if (Test-Path $pyDir) { Remove-Item $pyDir -Recurse -Force }
        $page = (Invoke-WebRequest -UseBasicParsing -Uri "https://www.python.org/downloads/windows/" -TimeoutSec 120).Content
        $versions = [regex]::Matches($page, "python-(\d+\.\d+\.\d+)-embed-amd64\.zip") | ForEach-Object { $_.Groups[1].Value } | Sort-Object { [version]$_ } -Unique
        if (-not $versions) { throw "no embeddable Python found on python.org" }
        $ver = $versions[-1]
        $zip = Join-Path $work "python.zip"
        Fetch ("https://www.python.org/ftp/python/$ver/python-$ver-embed-amd64.zip") $zip
        Unpack $zip $pyDir
    }
    Info ("python " + (& (Join-Path $pyDir "python.exe") --version))

    # arduino-cli
    $cliDir = Join-Path $tools "arduino-cli"
    $cli = Join-Path $cliDir "arduino-cli.exe"
    if ($Force -or -not (Test-Exe $cli @("version"))) {
        if (Test-Path $cliDir) { Remove-Item $cliDir -Recurse -Force }
        $zip = Join-Path $work "cli.zip"
        Fetch "https://downloads.arduino.cc/arduino-cli/arduino-cli_latest_Windows_64bit.zip" $zip
        Unpack $zip $cliDir
    }
    Info ("arduino-cli " + (& $cli version))

    if ($Drivers) {
        $elevated = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
        if (-not $elevated) { throw "Driver install needs admin: run setup again and accept the UAC prompt." }
        $drvDir = Join-Path $work "drivers"
        New-Item -ItemType Directory -Force $drvDir | Out-Null
        Info "installing USB drivers (CP210x, CH34x, FTDI)"
        try {
            $cp = Join-Path $drvDir "cp210x.zip"
            Fetch "https://www.silabs.com/documents/public/software/CP210x_Universal_Windows_Driver.zip" $cp
            Expand-Archive $cp (Join-Path $drvDir "cp210x") -Force
            Get-ChildItem (Join-Path $drvDir "cp210x") -Recurse -Filter *.inf | ForEach-Object { & pnputil /add-driver $_.FullName /install | Out-Host }
        } catch { Info ("CP210x driver skipped: " + $_.Exception.Message) }
        try {
            $ch = Join-Path $drvDir "ch34x.zip"
            Fetch "https://www.wch-ic.com/downloads/file/336.html" $ch
            Expand-Archive $ch (Join-Path $drvDir "ch34x") -Force
            $exe = Get-ChildItem (Join-Path $drvDir "ch34x") -Recurse -Filter *.exe | Select-Object -First 1
            if ($exe) { Start-Process $exe.FullName -ArgumentList "/S" -Wait }
        } catch { Info ("CH34x driver skipped: " + $_.Exception.Message) }
        try {
            $ft = Join-Path $drvDir "ftdi.exe"
            Fetch "https://ftdichip.com/wp-content/uploads/2021/08/CDM212364_Setup.exe" $ft
            Start-Process $ft -ArgumentList "/S" -Wait
        } catch { Info ("FTDI driver skipped: " + $_.Exception.Message) }
    }
    if (-not $SkipCore) {
        $haveCore = $false
        try { $haveCore = ((& $cli core list 2>$null | Out-String) -match "esp32:esp32") } catch { }
        if ($Force -or -not $haveCore) {
        Info "installing/repairing esp32:esp32 core"
        $env:ARDUINO_DIRECTORIES_DATA = Join-Path $tools "arduino15"
        $env:ARDUINO_DIRECTORIES_USER = Join-Path $tools "arduino15"
        Info "installing esp32:esp32 core (large, several minutes)"
        & $cli core update-index
        & $cli core install esp32:esp32
        if ($LASTEXITCODE -ne 0) { throw "arduino-cli core install failed ($LASTEXITCODE)" }
        }
    }

    Info "USB drivers are not touched. If the board shows as an unknown device,"
    Info "install CP210x, CH340/CH343 or FTDI drivers from the vendor with admin."
    Set-Content (Join-Path $tools ".setup-ok") (Get-Date -Format o)
    Info "DONE"
    exit 0
}
catch {
    Write-Host ("[setup] FAILED: " + $_.Exception.Message)
    try { Set-Content (Join-Path $tools ".setup-fail") $_.Exception.Message } catch { }
    exit 1
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}





