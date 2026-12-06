# Approve the Super Tia worker starter in TIA Portal: thin wrapper around the host's own command.
#
#   SuperTia.McpServer.exe approve            writes the starter (next to the host) into TIA Portal's allow list for
#                                             every installed version; asks for administrator rights itself (UAC)
#   SuperTia.McpServer.exe approve --dry-run  only tells what would change
#
# The allow list entries carry the starter's path, its write time in UTC and its SHA-256 -- exactly what TIA Portal
# writes when the user answers its Openness question with "Yes to all". See worker\README.md.
param(
    [string]$Config = "Release",
    [switch]$DryRun
)
$host_exe = Join-Path (Split-Path -Parent $PSScriptRoot) "bin\$Config\SuperTia.McpServer.exe"
if (-not (Test-Path $host_exe)) {
    Write-Host "Host not found: $host_exe -- build worker\SuperTia.Worker.sln first." -ForegroundColor Red
    exit 1
}
$approveArgs = @('approve')
if ($DryRun) { $approveArgs += '--dry-run' }
& $host_exe @approveArgs
exit $LASTEXITCODE
