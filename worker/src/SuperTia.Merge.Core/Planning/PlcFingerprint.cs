using System.Text;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>
/// One hash over every object of one PLC, independent of the order of the manifest rows and of the device
/// name. A plan records it per target; sync computes it again from a fresh export before the first write and
/// refuses the plan when it differs. Objects are compared with their logical hash, so a block that was
/// restored by an import (other statement ids, same content) does not make a plan stale.
/// </summary>
public static class PlcFingerprint
{
    /// <summary>Object key ("Block|group|name"), sorted, to its logical hash, its status and the reason when it has no export.</summary>
    internal static SortedDictionary<string, (string Hash, ExportStatus Status, string Reason)> Lines(Snapshot snapshot, string plc)
    {
        var lines = new SortedDictionary<string, (string, ExportStatus, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in snapshot.EntriesOf(plc))
            lines[e.Kind + "|" + e.GroupPath + "|" + e.Name] = (e.EqualityHash, e.Status, ExportReasons.Describe(e));
        return lines;
    }

    public static string Compute(Snapshot snapshot, string plc) =>
        Hashing.Sha256Hex(Encoding.UTF8.GetBytes(string.Join("\n",
            Lines(snapshot, plc).Select(line => line.Key + "|" + line.Value.Hash + "|" + line.Value.Status))));
}

/// <summary>Decides whether a plan may still be carried out.</summary>
public static class PlanStaleness
{
    /// <summary>
    /// Objects of the PLC that are not as in the snapshot the plan was made from, as lines for the user:
    /// "~ Block: FC_TEST (changed)", "+ Block: G1/FC_NEW (added since the plan)", "- Block: FC_X (removed since the plan)".
    /// </summary>
    public static List<string> ChangedObjects(Snapshot planned, string plc, Snapshot current)
    {
        var before = PlcFingerprint.Lines(planned, plc);
        var after = PlcFingerprint.Lines(current, plc);
        var result = new List<string>();
        foreach (var key in before.Keys.Concat(after.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            var had = before.TryGetValue(key, out var was);
            var has = after.TryGetValue(key, out var isNow);
            if (had && has && was.Hash == isNow.Hash && was.Status == isNow.Status) continue;
            var parts = key.Split('|');
            var name = parts[0] + ": " + (parts[1].Length > 0 ? parts[1] + "/" : "") + parts[2];
            result.Add(!had ? "+ " + name + " (added since the plan)"
                : !has ? "- " + name + " (removed since the plan)"
                : "~ " + name + " (" + Describe(was, isNow) + ")");
        }
        return result;
    }

    /// <summary>
    /// Lines for the case that the PLC whose changes the plan rolls out is not as when the plan was made; else an
    /// empty list. The sync does not write that PLC, but its changes are imported as they were in the snapshot:
    /// when it was edited since the plan, what was reviewed is not what would be imported.
    /// </summary>
    public static List<string> SourceChanged(Snapshot planned, SyncPlan plan, Snapshot current)
    {
        if (plan.SourceFingerprint.Length == 0
            || string.Equals(PlcFingerprint.Compute(current, plan.SourcePlc), plan.SourceFingerprint, StringComparison.Ordinal))
            return new List<string>();
        var lines = new List<string>
        {
            plan.SourcePlc + " (the PLC whose changes are rolled out) changed since the plan was made:"
                + " what was reviewed is not what would be imported."
        };
        lines.AddRange(ChangedObjects(planned, plan.SourcePlc, current).Select(line => "    " + line));
        return lines;
    }

    private static string Describe((string Hash, ExportStatus Status, string Reason) was, (string Hash, ExportStatus Status, string Reason) isNow)
    {
        if (was.Hash == isNow.Hash) return "status " + was.Reason + " -> " + isNow.Reason;
        return was.Status == ExportStatus.Ok ? "changed" : "changed; was " + was.Reason;
    }
}
