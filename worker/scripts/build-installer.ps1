# Builds the installer of Super Tia for Windows x64 from the sources, in one go:
#
#   powershell -ExecutionPolicy Bypass -File worker\scripts\build-installer.ps1 -Version 2.4.4
#
#   worker   dotnet build, then the published worker with the .NET runtime inside
#   CLI      supertia.exe for windows-x64-baseline, the web UI embedded
#   app      the desktop app around that CLI and the worker, unpacked
#   installer  SuperTia-Setup-<version>-win-x64.exe in dist\ of the repository
#
# Close Super Tia first when it runs from this repository (a server from source, the unpacked app in the dist
# folder): a running worker keeps the files of the build folder locked. The installed app runs its server and its
# worker from copies, so it may stay open while this builds; close it to install.
# -SkipWorker and -SkipCli leave those parts as they were built before.
param(
  [string] $Version = "2.4.4",
  [switch] $SkipWorker,
  [switch] $SkipCli
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$channel = "latest"   # The release: the background service of the CLI registers where the app looks for it.

function Step($name) { Write-Host ""; Write-Host "=== $name" -ForegroundColor Cyan }
function Run($command, $arguments, $directory) {
  Push-Location $directory
  try {
    & $command @arguments
    if ($LASTEXITCODE -ne 0) { throw "$command $($arguments -join ' ') ended with exit code $LASTEXITCODE" }
  } finally { Pop-Location }
}

$running = Get-Process -Name "Super Tia*", "supertia-cli*", "SuperTia*" -ErrorAction SilentlyContinue |
  Where-Object { $_.Path -and $_.Path.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) }
if ($running) {
  throw ("Super Tia is running from this repository, so its files cannot be replaced: " + (($running | ForEach-Object { "$($_.ProcessName) ($($_.Id))" }) -join ", "))
}

if (-not $SkipWorker) {
  Step "worker: dotnet build"
  Run dotnet @("build", "SuperTia.Worker.sln", "-c", "Release") (Join-Path $root "worker")
  Step "worker: publish"
  Run powershell @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", (Join-Path $root "worker\scripts\publish.ps1")) $root
}

$env:OPENCODE_CHANNEL = $channel
$env:OPENCODE_VERSION = $Version

if (-not $SkipCli) {
  Step "CLI"
  $env:OPENCODE_TARGET = "windows-x64-baseline"
  Run bun @("run", "build") (Join-Path $root "packages\cli")
}

Step "desktop app"
$env:OPENCODE_TARGET = "windows-x64"
$desktop = Join-Path $root "packages\desktop"
Remove-Item (Join-Path $desktop "resources\worker") -Recurse -Force -ErrorAction SilentlyContinue
Run bun @("run", "build") $desktop
Run bun @("run", "pack") $desktop

Step "installer"
# The pack script empties dist\desktop before it builds the installer, so the app comes from a copy beside it.
$app = Join-Path $root "dist\supertia-app"
if (Test-Path $app) { Remove-Item $app -Recurse -Force }
Copy-Item (Join-Path $root "dist\desktop\app") $app -Recurse
Remove-Item (Join-Path $desktop "dist") -Recurse -Force -ErrorAction SilentlyContinue
$env:OPENCODE_DESKTOP_APP = $app
Run bun @("run", "script/pack.ts") $desktop

$name = "SuperTia-Setup-$Version-win-x64.exe"
$built = Join-Path $desktop "dist\$name"
if (-not (Test-Path $built)) { throw "The installer was not built: $built is missing" }
$out = Join-Path $root "dist\$name"
Copy-Item $built $out -Force
Remove-Item Env:\OPENCODE_DESKTOP_APP, Env:\OPENCODE_TARGET -ErrorAction SilentlyContinue

$size = (Get-Item $out).Length / 1MB
Write-Host ""
Write-Host ("Installer: {0} ({1:N0} MB)" -f $out, $size)
Write-Host "Close Super Tia, start the installer, then start Super Tia: the project picker opens by itself."
