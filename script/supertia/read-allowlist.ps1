# What TIA Portal trusts on this computer (read-only): every entry of the Openness allow list in HKLM, next to the
# file it names. An entry counts only while the file still has the entry's hash and write time.
#   powershell -NoProfile -ExecutionPolicy Bypass -File script\supertia\read-allowlist.ps1 [-Only <regex for the exe name>]
# Without -Only the list holds the entries whose file still has the entry's hash, and the last line counts them by
# the time they hold: TIA Portal itself writes the file's write time in UTC, a hand-written or scripted entry may
# hold the local time.
param([string]$Only = "")

$root = "HKLM:\SOFTWARE\Siemens\Automation\Openness"
$sha = [Security.Cryptography.SHA256]::Create()
$counts = @{ UTC = 0; local = 0; other = 0; "file changed or missing" = 0 }
"time zone: {0}" -f [TimeZoneInfo]::Local.Id
foreach ($version in Get-ChildItem $root | Sort-Object Name) {
    $whitelist = Join-Path $version.PSPath "Whitelist"
    if (-not (Test-Path $whitelist)) { continue }
    foreach ($exe in Get-ChildItem $whitelist) {
        if ($Only -and $exe.PSChildName -notmatch $Only) { continue }
        foreach ($entry in Get-ChildItem $exe.PSPath) {
            $values = Get-ItemProperty $entry.PSPath
            $file = ([Environment]::ExpandEnvironmentVariables([string]$values.Path)) -replace '/', '\'
            $kind = "file changed or missing"
            $detail = ""
            if (Test-Path -LiteralPath $file -PathType Leaf) {
                $item = Get-Item -LiteralPath $file
                $hash = [Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes($file)))
                if ($hash -eq [string]$values.FileHash) {
                    $utc = $item.LastWriteTimeUtc.ToString("yyyy/MM/dd HH:mm:ss.fff")
                    $local = $item.LastWriteTime.ToString("yyyy/MM/dd HH:mm:ss.fff")
                    $kind = if ($values.DateModified -eq $utc) { "UTC" } elseif ($values.DateModified -eq $local) { "local" } else { "other" }
                    $detail = if ($kind -eq "other") { "  (entry {0}; file UTC {1}, local {2})" -f $values.DateModified, $utc, $local } else { "" }
                } else {
                    $detail = "  (the file was written again since: entry {0}, file UTC {1})" -f $values.DateModified, $item.LastWriteTimeUtc.ToString("yyyy/MM/dd HH:mm:ss.fff")
                }
            }
            $counts[$kind] = 1 + [int]$counts[$kind]
            if ($Only -or $kind -ne "file changed or missing") {
                "{0} | {1,-22} | {2} | {3}{4}" -f $version.PSChildName, $kind, $entry.PSChildName, $file, $detail
            }
        }
    }
}
"--- entries: " + (($counts.GetEnumerator() | Sort-Object Name | ForEach-Object { "{0} {1}" -f $_.Value, $_.Name }) -join ", ")
