<#
.SYNOPSIS
  Rebuild the Super Tia worker AND approve the stable starter in TIA Portal in one shot -- the dev loop after
  editing the C# worker.

.DESCRIPTION
  1. Build worker\SuperTia.Worker.sln -> regenerates the whole layout in worker\bin\<Config>\ (host, starter,
     v16\v18\v21 version assemblies).
  2. Run <Config>\SuperTia.McpServer.exe approve -> puts the starter of that folder into TIA Portal's allow list
     for every installed version (path, UTC write time, SHA-256). The command asks for administrator rights itself
     (UAC).

  The starter SuperTia.Worker.exe is byte-identical between releases, so a code change in the version assemblies
  does not change its approval. Approve again when the starter itself changed or was moved.

.PARAMETER Config
  Build configuration (Debug/Release). Default Release.

.PARAMETER DryRun
  Build for real, but only preview what approve would change.

.PARAMETER NoBuild
  Do not build; only approve.
#>
param(
    [string]$Config = "Release",
    [switch]$DryRun,
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$sln       = Join-Path $repoRoot 'SuperTia.Worker.sln'
$host      = Join-Path $repoRoot "bin\$Config\SuperTia.McpServer.exe"

$running = @(Get-Process -Name 'SuperTia.McpServer','SuperTia.Worker' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0 -and -not $NoBuild) {
    Write-Host "ABORTING: Super Tia worker processes are running (PID $($running.Id -join ', '))." -ForegroundColor Yellow
    Write-Host "Their files in bin\$Config are locked, so the build would fail. Close Super Tia, then re-run." -ForegroundColor Yellow
    exit 1
}

if (-not $NoBuild) {
    Write-Host "[1/2] Building $sln ($Config)..." -ForegroundColor Yellow
    & dotnet build $sln -c $Config --nologo 2>&1 | Select-Object -Last 6
    if ($LASTEXITCODE -ne 0) {
        Write-Host "BUILD FAILED (exit $LASTEXITCODE). Fix the errors, then re-run." -ForegroundColor Red
        exit 1
    }
}

if (-not (Test-Path $host)) {
    Write-Host "Host not found: $host" -ForegroundColor Red
    exit 1
}
Write-Host "[2/2] Approving the worker starter in TIA Portal..." -ForegroundColor Yellow
$approveArgs = @('approve')
if ($DryRun) { $approveArgs += '--dry-run' }
& $host @approveArgs
exit $LASTEXITCODE
