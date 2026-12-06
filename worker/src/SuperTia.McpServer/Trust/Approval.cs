using System.Globalization;
using System.Text.RegularExpressions;
using SuperTia.Merge;
using SuperTia.Merge.Window;

namespace SuperTia.McpServer.Trust;

public enum ApprovalKind
{
    /// <summary>An entry names exactly this file: nothing to do.</summary>
    Current,

    /// <summary>An entry names this path with another hash or date: it gets the file's.</summary>
    Refresh,

    /// <summary>No entry names this path: one is added.</summary>
    Add
}

/// <summary>What "Approve in TIA Portal" does, or found, for one list of TIA Portal: the version key for the list of one version,
/// or <see cref="Approval.SharedList"/> for the list every TIA Portal from V21 on reads.</summary>
public sealed record ApprovalStep(string Version, string EntryName, ApprovalKind Kind, string? EntryHash);

public sealed record ApprovalOutcome(int Added, int Refreshed, int Current, bool DryRun);

/// <summary>What the TIA Portal of a version does when this program file connects.</summary>
public enum TrustState
{
    /// <summary>An entry of a list counts for exactly this file: TIA Portal connects without its question.</summary>
    Trusted,

    /// <summary>The version is installed, but no entry counts for this file: TIA Portal asks, and the connect waits for the answer.</summary>
    Asks,

    /// <summary>The version is not installed: nothing asks.</summary>
    NotInstalled
}

/// <summary>
/// "Approve in TIA Portal" (the old "Approve Always"): puts the worker starter into the lists of TIA Portal, so TIA
/// Portal attaches to it without its Openness question. What TIA Portal asks of a program is exactly one file (see
/// <see cref="PortalTrust"/>); this writes what it would write itself. TIA Portal up to V20 has one list per version,
/// from V21 on every version reads one list for all of them (<see cref="SharedListFromVersion"/>).
/// </summary>
public static partial class Approval
{
    /// <summary>How TIA Portal writes the modification date: the file's last write time in UTC.</summary>
    public const string WriteTimeFormat = "yyyy/MM/dd HH:mm:ss.fff";

    /// <summary>
    /// The major version from which on every TIA Portal reads one allow list for all versions instead of a list per
    /// version. Siemens, readme of Openness V21: "The AllowList is version-independent from TIA Portal V21 onwards."
    /// Seen in the registry too: V16 and V18 write under Openness\&lt;version&gt;\Whitelist, V21 under Openness\AllowList.
    /// </summary>
    public const int SharedListFromVersion = 21;

    /// <summary>What names the shared list in the lines of the report (a plan step never carries a version key for it).</summary>
    public const string SharedList = "V21 and later";

    [GeneratedRegex(@"^Entry \((\d+)\)$")]
    private static partial Regex EntryNumber();

    public static string DateModified(DateTime lastWriteUtc) => lastWriteUtc.ToString(WriteTimeFormat, CultureInfo.InvariantCulture);

    /// <summary>The name of the next entry, as TIA Portal numbers them: "Entry", then "Entry (1)", "Entry (2)", ...</summary>
    public static string NextEntryName(IReadOnlyList<string> existing)
    {
        if (!existing.Contains("Entry")) return "Entry";
        var next = 1; // TIA Portal numbers from 1: Entry, Entry (1), Entry (2), ...
        var usedNumbers = new HashSet<int>(
            existing.Select(name => int.TryParse(EntryNumber().Match(name).Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0));
        while (usedNumbers.Contains(next)) next++;
        return "Entry (" + next + ")";
    }

    /// <summary>An entry counts for exactly this file when its path, its modification date and the hash of its content are the file's.</summary>
    public static bool IsCurrent(AllowListEntry entry, string exePath, string fileHash, DateTime writtenUtc) =>
        entry.Path is { Length: > 0 } path && PathUtil.SamePath(path, exePath)
        && entry.FileHash is { Length: > 0 } hash && string.Equals(hash, fileHash, StringComparison.Ordinal)
        && entry.DateModified is { Length: > 0 } date && PortalTrust.SameWriteTime(date, writtenUtc);

    /// <summary>Whether the TIA Portal of a major version reads the shared list (<see cref="SharedListFromVersion"/>).</summary>
    public static bool UsesSharedList(int majorVersion) => majorVersion >= SharedListFromVersion;

    /// <summary>Whether the TIA Portal of a version key ("16.0", "21.0") reads the shared list.</summary>
    public static bool UsesSharedList(string version) =>
        int.TryParse(version.Split('.')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) && UsesSharedList(major);

    /// <summary>The plan for the TIA Portal of a major version ("16.0" and "15.1" are 16 and 15); null when it is not installed.</summary>
    public static ApprovalStep? Step(IAllowList list, string exePath, string fileHash, DateTime writtenUtc, int majorVersion)
    {
        var major = majorVersion.ToString(CultureInfo.InvariantCulture);
        if (!list.Versions().Any(version => version.Split('.')[0] == major)) return null;
        return Plan(list, exePath, fileHash, writtenUtc).FirstOrDefault(step => Covers(step, major));
    }

    /// <summary>
    /// Whether the TIA Portal of a major version connects to the program file without its question. TIA Portal asks for
    /// every file that no entry names with its path, its modification date and the hash of its content, and it waits for
    /// the answer; a call that cannot wait reads this first (see <see cref="TrustQuestion"/>).
    /// </summary>
    public static TrustState TrustOf(IAllowList list, string exePath, string fileHash, DateTime writtenUtc, int majorVersion) =>
        Step(list, exePath, fileHash, writtenUtc, majorVersion) switch
        {
            null => TrustState.NotInstalled,
            { Kind: ApprovalKind.Current } => TrustState.Trusted,
            _ => TrustState.Asks
        };

    /// <summary>What has to be done for the program file: one step per installed version with a list of its own, and one
    /// for the shared list when any TIA Portal from V21 on is installed (one entry there counts for all of them).</summary>
    public static List<ApprovalStep> Plan(IAllowList list, string exePath, string fileHash, DateTime writtenUtc)
    {
        var exeName = Path.GetFileName(exePath);
        var versions = list.Versions();
        var steps = versions.Where(version => !UsesSharedList(version))
            .Select(version => StepFor(version, list.Entries(version, exeName), exePath, fileHash, writtenUtc)).ToList();
        if (versions.Any(UsesSharedList)) steps.Add(StepFor(SharedList, list.SharedEntries(exeName), exePath, fileHash, writtenUtc));
        return steps;
    }

    /// <summary>The plan for one list: an entry of this path is current, gets the file's hash and date, or is added with the first free number.</summary>
    private static ApprovalStep StepFor(string list, IReadOnlyList<AllowListEntry> entries, string exePath, string fileHash, DateTime writtenUtc)
    {
        var mine = entries.FirstOrDefault(e => e.Path is { Length: > 0 } path && PathUtil.SamePath(path, exePath));
        return mine == null
            ? new ApprovalStep(list, NextEntryName(entries.Select(e => e.Name).ToList()), ApprovalKind.Add, null)
            : new ApprovalStep(list, mine.Name, IsCurrent(mine, exePath, fileHash, writtenUtc) ? ApprovalKind.Current : ApprovalKind.Refresh, mine.FileHash);
    }

    /// <summary>Whether the list of a step is the one the TIA Portal of a major version reads.</summary>
    private static bool Covers(ApprovalStep step, string major) =>
        step.Version == SharedList ? UsesSharedList(major) : step.Version.Split('.')[0] == major;

    /// <summary>
    /// Carries the plan out (nothing is written with dryRun) and tells what happened, one line per list.
    /// </summary>
    public static ApprovalOutcome Apply(IAllowList list, string exePath, string fileHash, DateTime writtenUtc, bool dryRun, TextWriter output)
    {
        var exeName = Path.GetFileName(exePath);
        var outcome = new ApprovalOutcome(0, 0, 0, dryRun);
        var date = DateModified(writtenUtc);
        foreach (var step in Plan(list, exePath, fileHash, writtenUtc))
        {
            var version = step.Version == SharedList
                ? SharedList + " (one list for every TIA Portal from V21 on)"
                : "V" + step.Version.Split('.')[0];
            switch (step.Kind)
            {
                case ApprovalKind.Current:
                    output.WriteLine("  = already approved: " + version);
                    outcome = outcome with { Current = outcome.Current + 1 };
                    break;
                case ApprovalKind.Refresh:
                    output.WriteLine((dryRun ? "  [would refresh] " : "  ~ refreshed: ") + version + "  hash " + Short(step.EntryHash) + " -> " + Short(fileHash));
                    outcome = outcome with { Refreshed = outcome.Refreshed + 1 };
                    break;
                default:
                    output.WriteLine((dryRun ? "  [would approve] " : "  + approved: ") + version);
                    outcome = outcome with { Added = outcome.Added + 1 };
                    break;
            }

            if (dryRun || step.Kind == ApprovalKind.Current) continue;
            var entry = new AllowListEntry(step.EntryName, exePath, fileHash, date);
            if (step.Version == SharedList) list.WriteShared(exeName, entry);
            else list.Write(step.Version, exeName, entry);
        }

        return outcome;
    }

    private static string Short(string? hash) => string.IsNullOrEmpty(hash) ? "(none)" : hash.Length <= 12 ? hash : hash[..12];
}
