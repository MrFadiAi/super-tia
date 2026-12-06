using SuperTia.Merge.Model;

namespace SuperTia.Merge.Exports;

/// <summary>
/// Completes block exports that lack their "MemoryLayout" line. TIA Portal does not always write that line and
/// "AutoNumber" for a block that was not changed: in the real project the same OB1 came out of one reading with
/// both lines and out of an earlier reading without them, so it looked different from the same OB1 on the other
/// 22 PLCs although nothing in it differed. Such an export is completed with evidence that it is the same block:
/// a row of this reading, or of an earlier reading of the project, with the same block name, group and type,
/// exported with the lines and with everything else the same (the core hash). The row then gets that export's
/// hash, size and logical hash. Without evidence the row stays as it was exported.
/// </summary>
public static class BlockExportCompletion
{
    /// <summary>
    /// Completes the bare rows and returns the ones it completed. fileOf gives the export of a row of the new
    /// reading by its hash. earlier holds earlier readings of the project, the newest first; each is loaded only
    /// when a bare row needs it. bring copies the export of an earlier reading into the new reading and says
    /// whether that worked.
    /// </summary>
    public static IReadOnlyList<ManifestEntry> Complete(IReadOnlyList<ManifestEntry> rows, IReadOnlyList<ManifestEntry> bare,
        Func<string, string> fileOf, IEnumerable<Snapshot>? earlier = null, Func<Snapshot, string, bool>? bring = null)
    {
        var done = new List<ManifestEntry>();
        var core = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var hasLayout = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // The earlier readings that were loaded for an earlier bare row, and the rest, taken one by one when needed.
        var loaded = new List<Snapshot>();
        using var rest = earlier?.GetEnumerator();
        foreach (var group in bare.Where(IsBlock).GroupBy(row => row.Hash, StringComparer.OrdinalIgnoreCase))
        {
            var bareRow = group.First();
            var complete = SameBlock(bareRow, rows, fileOf, core, hasLayout);
            Snapshot? takenFrom = null;
            if (complete == null && rest != null)
            {
                // The block may come without its lines on every PLC: then only an earlier reading shows it with them.
                foreach (var reading in loaded)
                {
                    complete = SameBlock(bareRow, reading.Entries, reading.ObjectPath, core, hasLayout);
                    if (complete != null) { takenFrom = reading; break; }
                }
                while (complete == null && rest.MoveNext())
                {
                    var reading = rest.Current;
                    loaded.Add(reading);
                    complete = SameBlock(bareRow, reading.Entries, reading.ObjectPath, core, hasLayout);
                    if (complete != null) takenFrom = reading;
                }
                if (complete != null && bring != null && !bring(takenFrom!, complete.Hash)) complete = null;
            }
            if (complete == null) continue;
            foreach (var row in group)
            {
                row.Hash = complete.Hash;
                row.Bytes = complete.Bytes;
                // Recompute from the file this reading actually holds (completion may have brought it
                // in from an earlier reading): the evidence row's stored hash could carry an older
                // vocabulary or a stale value, and the file on disk is the truth.
                row.ContentHash = ContentHash(fileOf(complete.Hash));
                done.Add(row);
            }
        }
        return done;
    }

    /// <summary>The logical hash of a file of this reading; empty when it cannot be read as XML (same fallback as the snapshotter's content hash).</summary>
    private static string ContentHash(string path)
    {
        try { return ExportCanonical.Hash(path); }
        catch (Exception ex) when (ex is System.Xml.XmlException || ex is IOException || ex is UnauthorizedAccessException) { return ""; }
    }

    private static bool IsBlock(ManifestEntry row) =>
        row.Kind == ObjectKind.Block && row.Hash.Length > 0 && !string.Equals(row.BlockType, "InstanceDB", StringComparison.OrdinalIgnoreCase);

    /// <summary>The row of others that is the same block as the bare row, exported with its lines; or null.</summary>
    private static ManifestEntry? SameBlock(ManifestEntry bare, IEnumerable<ManifestEntry> others, Func<string, string> fileOf,
        Dictionary<string, string> core, Dictionary<string, bool> hasLayout)
    {
        if (!core.TryGetValue(bare.Hash, out var wanted)) core[bare.Hash] = wanted = ExportCanonical.CoreHash(fileOf(bare.Hash));
        foreach (var other in others)
        {
            if (ReferenceEquals(other, bare) || !IsBlock(other) || string.Equals(other.Hash, bare.Hash, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.Equals(other.Name, bare.Name, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(other.GroupPath, bare.GroupPath, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(other.BlockType, bare.BlockType, StringComparison.OrdinalIgnoreCase)) continue;
            if (!(hasLayout.TryGetValue(other.Hash, out var has) ? has : hasLayout[other.Hash] = ExportCanonical.HasMemoryLayout(fileOf(other.Hash)))) continue;
            if (!core.TryGetValue(other.Hash, out var otherCore)) core[other.Hash] = otherCore = ExportCanonical.CoreHash(fileOf(other.Hash));
            if (otherCore == wanted) return other;
        }
        return null;
    }
}
