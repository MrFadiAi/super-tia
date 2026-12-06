# Publishes the worker for the installer: a host that needs no .NET runtime on the computer of the user (the
# .NET 8 runtime is inside SuperTia.McpServer.exe), the stable starter and the three version folders, never a
# Siemens.Engineering DLL (those come from the installed TIA Portal).
#
#   powershell -ExecutionPolicy Bypass -File worker\scripts\publish.ps1            # .\publish\win-x64
#   powershell -ExecutionPolicy Bypass -File worker\scripts\publish.ps1 -Arm64     # .\publish\win-arm64
#
# Build the solution first (dotnet build SuperTia.Worker.sln -c Release): the starter and the three version
# folders of the publish are the ones of that ordinary build (worker\bin\Release); only the host is published,
# into worker\bin\Publish, so the ordinary build is left as it is. The starter is the same file as the one of
# the ordinary build (same sources, no debug data, fixed version). TIA Portal's allow list names a path: a worker
# at a new path is asked for once, until "Approve in TIA Portal" names it.
param(
  [switch] $Arm64
)
$ErrorActionPreference = "Stop"
$worker = Split-Path -Parent $PSScriptRoot
$rid = if ($Arm64) { "win-arm64" } else { "win-x64" }
$out = Join-Path $worker "publish\$rid"
# Ends with a forward slash: MSBuild wants the separator, and a backslash before the closing quote would escape
# it on the command line of dotnet.
$layout = (Join-Path $worker "bin\Publish") + "/"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

# The layout that is published comes from the ordinary build folder; a running worker keeps its files locked.
$running = Get-Process -Name "SuperTia*" -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$worker\bin\*" }
if ($running) {
  throw ("Super Tia's worker is running from the build folder, so its files cannot be replaced. Close Super Tia (the app, its server and its terminals) and try again. Processes: " + (($running | ForEach-Object { "$($_.ProcessName) ($($_.Id))" }) -join ", "))
}

# -p:OutputPath names the folder of the host of this publish, so the ordinary build stays as it is (the project
# drops that property when it builds the starter and the version assemblies).
& dotnet publish (Join-Path $worker "src\SuperTia.McpServer\SuperTia.McpServer.csproj") `
  -c Release -r $rid --self-contained true `
  -p:PublishSingleFile=true -p:PublishTrimmed=false -p:EnableCompressionInSingleFile=true `
  "-p:OutputPath=$layout" -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish ended with exit code $LASTEXITCODE" }

# Nobody debugs the shipped worker.
# No -p:Version: the host and the starter keep the assembly version of the ordinary build, which the doctor
# compares (the starter is pinned at 1.0.0.0 so that it stays byte-identical between releases).
Get-ChildItem $out -Recurse -Filter *.pdb | Remove-Item -Force

$required = @("SuperTia.McpServer.exe", "SuperTia.Worker.exe", "SuperTia.Worker.exe.config",
  "v16\SuperTia.Openness.dll", "v18\SuperTia.Openness.dll", "v21\SuperTia.Openness.dll")
foreach ($file in $required) {
  if (-not (Test-Path (Join-Path $out $file))) { throw "The published worker has no $file" }
}
$siemens = Get-ChildItem $out -Recurse -Filter "Siemens.Engineering*.dll"
if ($siemens) { throw "The published worker must not ship a Siemens DLL: $($siemens.FullName -join ', ')" }

$host_exe = Get-Item (Join-Path $out "SuperTia.McpServer.exe")
$starter = Get-Item (Join-Path $out "SuperTia.Worker.exe")
$starterHash = (Get-FileHash $starter.FullName -Algorithm SHA256).Hash
Write-Host ""
Write-Host "Published worker: $out"
Write-Host ("  host    {0:N1} MB, .NET runtime included" -f ($host_exe.Length / 1MB))
Write-Host ("  starter {0} bytes, SHA-256 {1}, written {2:yyyy-MM-dd HH:mm:ss}" -f $starter.Length, $starterHash.ToLower(), $starter.LastWriteTime)
Write-Host "The host runs without a .NET runtime on the computer: check with"
Write-Host "  `"$out\SuperTia.McpServer.exe`" doctor"
