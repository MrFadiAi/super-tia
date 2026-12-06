using System.Text.RegularExpressions;
using SuperTia.Contracts;
using SuperTia.Merge;
using SuperTia.Merge.Window;
using SuperTia.McpServer.Trust;

namespace SuperTia.McpServer.Diagnostics.Checks;

/// <summary>Whether TIA Portal trusts the worker starter: its Openness allow list must hold an entry that names
/// exactly the starter's file — its path, its modification date and the SHA-256 of its content, the three things TIA
/// Portal compares before it attaches (see <see cref="PortalTrust"/>). A starter that was rebuilt or replaced is asked
/// about again: the first cause of "TIA Portal asks whether Super Tia may connect". Up to V20 every version has a list of
/// its own; from V21 on every version reads one list for all of them. Host-side only: registry and file facts, no TIA
/// Portal contact.</summary>
public sealed partial class WhitelistCheck(
    IRegistryReader registry,
    IFileSystemProbe fileSystem,
    string repoRoot,
    string? hostDirectory) : IDiagnosticCheck
{
    public const string OpennessRootKey = @"SOFTWARE\Siemens\Automation\Openness";

    private static readonly Regex ExeName = new(
        @"^SuperTia\.Worker\.exe$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public string Id => "whitelist";

    public DiagnosticCheckResult Run()
    {
        var versions = registry
            .GetLocalMachineSubKeyNames(OpennessRootKey)
            .Where(IsOpennessVersionKey)
            .Order()
            .ToList();

        var exes = DiscoverExes(fileSystem, repoRoot, hostDirectory);

        var evidence = new List<string>
        {
            $"worker folder: {repoRoot}",
            $"tia versions: {string.Join(", ", versions)}",
            $"starters found: {exes.Count}"
        };

        if (versions.Count == 0)
        {
            return DiagnosticCheckResult.Create(
                Id,
                DiagnosticStatus.Warn,
                "No TIA Openness versions found in the registry — has TIA Portal ever run on this machine?",
                evidence);
        }

        if (exes.Count == 0)
        {
            return DiagnosticCheckResult.Create(
                Id,
                DiagnosticStatus.Warn,
                $"The worker starter {WorkerLayout.StarterExeName} was not found — Super Tia is not completely installed: reinstall Super Tia (close it first).",
                evidence);
        }

        var statuses = new List<DiagnosticStatus>();
        foreach (var exe in exes)
        {
            var currentHash = fileSystem.ComputeSha256Base64(exe);
            evidence.Add($"starter: {exe}");
            evidence.Add($"hash of the file: {Truncate(currentHash)}");

            if (currentHash is null)
            {
                statuses.Add(DiagnosticStatus.Warn);
                evidence.Add("hash of the file: UNREADABLE");
                continue;
            }

            var exeStatus = DiagnosticStatus.Ok;
            var exeName = Path.GetFileName(exe);
            var written = fileSystem.GetLastWriteTimeUtc(exe)?.UtcDateTime;
            foreach (var version in versions)
            {
                var entries = ReadEntries(registry, version, exeName);
                var verdict = EvaluateEntries(entries, exe, currentHash, written);
                if (Rank(verdict.Status) > Rank(exeStatus))
                {
                    exeStatus = verdict.Status;
                }

                evidence.Add($"v{version}: {verdict.Detail}" + (Approval.UsesSharedList(version) ? " (the list every TIA Portal from V21 on reads)" : ""));
            }

            statuses.Add(exeStatus);
        }

        var overall = statuses.Aggregate(DiagnosticStatus.Ok, (worst, s) => Rank(s) > Rank(worst) ? s : worst);
        var summary = overall switch
        {
            DiagnosticStatus.Fail =>
                "TIA Portal does not trust the worker starter (any more): it was rebuilt or replaced since it was approved. Run `supertia tia approve` (Approve in TIA Portal), then connect again.",
            DiagnosticStatus.Warn =>
                "TIA Portal has no entry for the worker starter yet: it asks whether Super Tia may connect at the first contact. Answer \"Yes to all\" there, or run `supertia tia approve` (Approve in TIA Portal) beforehand.",
            _ => "Every TIA Portal version trusts the worker starter (it attaches without asking)."
        };

        return DiagnosticCheckResult.Create(Id, overall, summary, evidence);
    }

    internal sealed record WhitelistEntry(string Path, string FileHash, string? DateModified = null);

    internal sealed record WhitelistVerdict(DiagnosticStatus Status, string Detail);

    /// <summary>Pure verdict for one (exe, version), by what TIA Portal compares: an entry with the file's path,
    /// hash and modification date → Ok; entries for this path whose hash or date differs → Fail (rebuilt or replaced
    /// since the approval, so TIA Portal asks again); otherwise (no entries, or only entries for other paths) → Warn
    /// (TIA Portal asks at the first contact).</summary>
    internal static WhitelistVerdict EvaluateEntries(IReadOnlyList<WhitelistEntry> entries, string exePath, string currentHash, DateTime? writtenUtc = null)
    {
        if (entries.Count == 0)
        {
            return new WhitelistVerdict(DiagnosticStatus.Warn, "no allow-list entry — TIA Portal asks at the first contact");
        }

        var forThisPath = entries.Where(e => PathUtil.SamePath(e.Path, exePath)).ToList();
        if (forThisPath.Count == 0)
        {
            return new WhitelistVerdict(DiagnosticStatus.Warn,
                $"the entries name other paths only ({entries.Count} {(entries.Count == 1 ? "entry" : "entries")}) — TIA Portal asks at the first contact from here");
        }

        foreach (var entry in forThisPath)
        {
            if (!string.Equals(entry.FileHash, currentHash, StringComparison.Ordinal)) continue;
            // The modification date counts when it is known: the same file with another date is asked about again.
            if (writtenUtc == null || (entry.DateModified != null && PortalTrust.SameWriteTime(entry.DateModified, writtenUtc.Value)))
                return new WhitelistVerdict(DiagnosticStatus.Ok, $"approved (hash {Truncate(currentHash)})");
            return new WhitelistVerdict(DiagnosticStatus.Fail,
                $"the file has the approved hash but was written on {Approval.DateModified(writtenUtc.Value)}; the entry says {entry.DateModified} — " +
                "TIA Portal asks again; run `supertia tia approve`");
        }

        return new WhitelistVerdict(DiagnosticStatus.Fail,
            $"hash mismatch (entry {Truncate(forThisPath[0].FileHash)} vs current {Truncate(currentHash)}) — the starter changed since it was approved; run `supertia tia approve` (Approve in TIA Portal)");
    }

    /// <summary>Pure: the exe-discovery name filter (same regex as the whitelist ps1) — the ONE
    /// stable starter exe that attaches to TIA Portal (the host loads no Siemens DLLs; the
    /// version DLLs are not exes), nothing else.</summary>
    internal static bool IsMonitoredExeName(string fileName)
        => ExeName.IsMatch(fileName);

    /// <summary>Pure: skip build intermediates (obj/, verify/) — same exclusion as the ps1.</summary>
    internal static bool IsExcludedBuildPath(string fullPath)
        => fullPath.Split('/', '\\')
            .Any(segment => segment.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                            segment.Equals("verify", StringComparison.OrdinalIgnoreCase));

    /// <summary>Pure: version sub-keys under the Openness root look like "16.0", "18.0", "21.0".</summary>
    internal static bool IsOpennessVersionKey(string keyName)
        => Regex.IsMatch(keyName, @"^\d+\.\d+$");

    /// <summary>Pure: whitelist Entry sub-keys look like "Entry", "Entry (1)", "Entry (2)".</summary>
    internal static bool IsEntryKeyName(string keyName)
        => Regex.IsMatch(keyName, @"^Entry( \(\d+\))?$");

    /// <summary>Exe discovery. The starter the host starts comes first: beside the host, else two folders above
    /// it (the stable copy of an installed Super Tia, see <see cref="WorkerLayout"/>). Then every monitored exe under
    /// the repo root and the host's own folder (a source checkout holds the Debug and the Release starter).
    /// Deduped, sorted.</summary>
    internal static IReadOnlyList<string> DiscoverExes(IFileSystemProbe fileSystem, string repoRoot, string? hostDirectory)
    {
        var roots = new List<string> { repoRoot };
        if (!string.IsNullOrEmpty(hostDirectory))
        {
            roots.Add(hostDirectory);
        }

        var started = string.IsNullOrEmpty(hostDirectory)
            ? null
            : WorkerLayout.FindStarter(hostDirectory, fileSystem.FileExists);

        return (started is null ? [] : new[] { started })
            .Concat(roots.SelectMany(root => fileSystem.FindFiles(root, "*.exe"))
                .Where(path => !IsExcludedBuildPath(path) && IsMonitoredExeName(Path.GetFileName(path))))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The entries of one version: up to V20 it has a list of its own, from V21 on it reads the list every version
    /// shares (<see cref="Approval.SharedListFromVersion"/>).</summary>
    private static IReadOnlyList<WhitelistEntry> ReadEntries(IRegistryReader registry, string version, string exeName)
    {
        var list = Approval.UsesSharedList(version) ? $@"{OpennessRootKey}\AllowList" : $@"{OpennessRootKey}\{version}\Whitelist";
        var exeKey = $@"{list}\{exeName}";
        var entries = new List<WhitelistEntry>();
        foreach (var entryName in registry.GetLocalMachineSubKeyNames(exeKey).Where(IsEntryKeyName))
        {
            var values = registry.GetLocalMachineStringValues($@"{exeKey}\{entryName}");
            var path = values.FirstOrDefault(kvp => kvp.Key.Equals("Path", StringComparison.OrdinalIgnoreCase)).Value;
            var hash = values.FirstOrDefault(kvp => kvp.Key.Equals("FileHash", StringComparison.OrdinalIgnoreCase)).Value;
            var date = values.FirstOrDefault(kvp => kvp.Key.Equals("DateModified", StringComparison.OrdinalIgnoreCase)).Value;
            if (!string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(hash))
            {
                entries.Add(new WhitelistEntry(path!, hash!, date));
            }
        }

        return entries;
    }

    private static string Truncate(string? value)
        => string.IsNullOrEmpty(value) ? "(null)" : value.Length <= 12 ? value : value[..12];

    private static int Rank(DiagnosticStatus status)
        => status switch
        {
            DiagnosticStatus.Ok => 0,
            DiagnosticStatus.Info => 1,
            DiagnosticStatus.Warn => 2,
            DiagnosticStatus.Fail => 3,
            _ => 0
        };
}
