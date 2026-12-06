# Smoke test of the installed Super Tia: starts the installed app with empty data folders and reports what the
# server's log says about the worker's stable copy (made, kept or carried), then stops the app and its service.
#   powershell -NoProfile -ExecutionPolicy Bypass -File script\supertia\start-installed.ps1 [-Keep] [-Data <folder>]
# -Keep leaves the app running. The data folders lie under tmp\pack-data unless -Data names another folder.
# Only the processes this start made are stopped: a Super Tia that was running before is left alone.
param([switch]$Keep, [string]$Data = "")

$ErrorActionPreference = "Stop"
$root = if ($Data) { $Data } else { Join-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) "tmp\pack-data" }
$exe = Join-Path $env:LOCALAPPDATA "Programs\ai.supertia.desktop\Super Tia.exe"
$log = Join-Path $root "data\supertia\log\supertia.log"
$workerHome = Join-Path $env:LOCALAPPDATA "SuperTia\worker"
$mine = "^Super Tia\.exe$|^supertia-cli\.exe$|^SuperTia\.^SuperTia\."

function Get-SuperTia {
    @(Get-CimInstance Win32_Process | Where-Object { $_.Name -match $mine } | ForEach-Object { [int]$_.ProcessId })
}

if (-not (Test-Path $exe)) { throw "Super Tia is not installed for this user: $exe" }
$runningBefore = Get-SuperTia
if ($runningBefore.Count -gt 0) { "already running before this start (left alone): " + ($runningBefore -join ", ") }
foreach ($name in "data", "config", "cache", "state") {
    New-Item -ItemType Directory -Force -Path (Join-Path $root $name) | Out-Null
}
$env:XDG_DATA_HOME = Join-Path $root "data"
$env:XDG_CONFIG_HOME = Join-Path $root "config"
$env:XDG_CACHE_HOME = Join-Path $root "cache"
$env:XDG_STATE_HOME = Join-Path $root "state"

function Read-Log {
    if (Test-Path $log) { @(Get-Content $log -Encoding UTF8) } else { @() }
}

$before = @(Get-ChildItem $workerHome -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName.Substring($workerHome.Length + 1) })
$linesBefore = (Read-Log).Count
$app = Start-Process -FilePath $exe -PassThru
"app pid " + $app.Id

$lines = @()
for ($i = 0; $i -lt 60; $i++) {
    Start-Sleep -Seconds 1
    $lines = @(Read-Log | Select-Object -Skip $linesBefore | Where-Object { $_ -match "stable copy|TIA Portal tools are off" })
    if ($lines.Count -gt 0) { break }
}
Start-Sleep -Seconds 3
"--- server log of this start (worker lines)"
$lines | ForEach-Object { $_ -replace '"password":"[^"]*"', '"password":"***"' } | Select-Object -First 12
"--- server log of this start (warnings and errors)"
Read-Log | Select-Object -Skip $linesBefore | Where-Object { $_ -match "level=(WARN|ERROR)" } | ForEach-Object { $_ -replace '"(password|token|secret)":"[^"]*"', '"$1":"***"' } | Select-Object -First 12

"--- stable copy"
$after = @(Get-ChildItem $workerHome -Recurse -File | ForEach-Object { $_.FullName.Substring($workerHome.Length + 1) })
"files before: $($before.Count), after: $($after.Count)"
$after | Where-Object { $_ -notmatch "^(builds\\[^\\]+\\)?v(16|18|21)\\" } | Sort-Object
Get-ChildItem $workerHome -Recurse -File | Where-Object { $_.Name -eq "SuperTia.Worker.exe" } | ForEach-Object { "{0}  {1} bytes  {2}" -f $_.FullName, $_.Length, $_.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss") + " UTC" }

if (-not $Keep) {
    "--- stopping what this start made"
    Get-SuperTia | Where-Object { $runningBefore -notcontains $_ } | ForEach-Object {
        $process = Get-CimInstance Win32_Process -Filter "ProcessId = $_"
        "{0} {1}" -f $_, $process.Name
        Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue
    }
}
