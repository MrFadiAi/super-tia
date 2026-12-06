using System.Text.Json;

namespace SuperTia.Merge.Model;

/// <summary>
/// The reuse rule of the incremental reading: an object whose identity (PLC, kind, group, name) and whose
/// block type, language, number and modified date match a row of the earlier reading is taken from it. TIA
/// Portal stamps a date on everything it changes: an edit, and every block a compile rebuilds (measured on the
/// project copy). An empty date is never reused, so an object without a readable date is exported. Rows without
/// a hash (not exported in the baseline) are never reused either: the new reading must list what a fresh read
/// would produce. Only a reading made by this version of the program is taken over, because it must have been
/// read the way this version reads (see <see cref="Exports.BlockExportCompletion"/>); a reading of any version
/// may serve as evidence there.
/// </summary>
public static class BaselineReuse
{
    /// <summary>
    /// The rows a new reading may take an object from, by identity, or null when there is none: no baseline, a
    /// baseline of another project, or one made by another version of the program. Built once per reading, so
    /// one lookup costs the same however many rows the reading has.
    /// </summary>
    public static Dictionary<string, ManifestEntry>? Index(Snapshot? baseline, string projectPath)
    {
        if (baseline is null) return null;
        if (!string.Equals(baseline.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase)) return null;
        if (!string.Equals(baseline.ToolVersion, Tool.Version, StringComparison.Ordinal)) return null;
        var index = new Dictionary<string, ManifestEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in baseline.Entries)
        {
            if (row.Hash.Length == 0) continue;
            var key = Key(row);
            if (!index.ContainsKey(key)) index.Add(key, row);
        }
        return index;
    }

    /// <summary>The row of the baseline the candidate may be taken from, or null when it must be exported.</summary>
    public static ManifestEntry? Find(Dictionary<string, ManifestEntry>? index, ManifestEntry candidate)
    {
        if (index is null || candidate.Modified.Length == 0) return null;
        if (!index.TryGetValue(Key(candidate), out var row)) return null;
        var same = string.Equals(row.BlockType, candidate.BlockType, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(row.Language, candidate.Language, StringComparison.OrdinalIgnoreCase)
                   && row.Number == candidate.Number
                   && row.Modified == candidate.Modified;
        return same ? row : null;
    }

    /// <summary>As <see cref="Find"/>, for one lookup on a baseline (a reading builds the index once instead).</summary>
    public static ManifestEntry? Find(Snapshot? baseline, string projectPath, ManifestEntry candidate) =>
        Find(Index(baseline, projectPath), candidate);

    /// <summary>
    /// The earlier reading of a re-read: the newest snapshot of the same project under stateDir\snapshots, not
    /// counting the folder the new snapshot is about to be written to. Only the small info file of each folder
    /// is read to find it; a folder that cannot be read is skipped. When two readings were made in the same
    /// second, the one with the later folder name is the newest. It may come from another version of the
    /// program: objects are only taken over from this version (see <see cref="Index"/>), but any version can
    /// prove what a block looks like that TIA Portal exported without its attribute lines.
    /// </summary>
    public static Snapshot? NewestSnapshot(string stateDir, string projectPath, string excludeDir)
    {
        foreach (var dir in Folders(Path.Combine(stateDir, "snapshots"), projectPath, excludeDir))
        {
            try { return Snapshot.Load(dir); }
            catch (Exception ex) when (IsUnreadable(ex)) { }
        }
        return null;
    }

    /// <summary>
    /// The earlier readings of the project in the folder of readings, the newest first. Each one is loaded only
    /// when the caller takes it, so a reading that needs no proof from an earlier reading loads none.
    /// </summary>
    public static IEnumerable<Snapshot> EarlierSnapshots(string readingsDir, string projectPath, string excludeDir)
    {
        foreach (var dir in Folders(readingsDir, projectPath, excludeDir))
        {
            Snapshot snapshot;
            try { snapshot = Snapshot.Load(dir); }
            catch (Exception ex) when (IsUnreadable(ex)) { continue; }
            yield return snapshot;
        }
    }

    /// <summary>The folders of the readings of the project, the newest first; a folder that cannot be read is left out.</summary>
    private static IReadOnlyList<string> Folders(string readingsDir, string projectPath, string excludeDir)
    {
        if (!Directory.Exists(readingsDir)) return Array.Empty<string>();
        string excluded;
        try { excluded = Path.GetFullPath(excludeDir); }
        catch (Exception ex) when (IsUnreadable(ex)) { return Array.Empty<string>(); }
        string[] folders;
        try { folders = Directory.GetDirectories(readingsDir); }
        catch (Exception ex) when (IsUnreadable(ex)) { return Array.Empty<string>(); }
        var candidates = new List<KeyValuePair<string, string>>();
        foreach (var dir in folders)
        {
            try
            {
                if (string.Equals(Path.GetFullPath(dir), excluded, StringComparison.OrdinalIgnoreCase)) continue;
                var info = Snapshot.ReadInfo(dir);
                if (string.Equals(info.ProjectPath, projectPath, StringComparison.OrdinalIgnoreCase))
                    candidates.Add(new KeyValuePair<string, string>(info.CreatedUtc + "|" + Path.GetFileName(dir), dir));
            }
            catch (Exception ex) when (IsUnreadable(ex)) { }
        }
        return candidates.OrderByDescending(c => c.Key, StringComparer.Ordinal).Select(c => c.Value).ToList();
    }

    /// <summary>How many of the newest readings of the project are looked at for one that has every PLC of the new reading.</summary>
    private const int NewestLookedAt = 50;

    /// <summary>
    /// The reading to take objects over from: of the newest readings of the project, the newest one that has every
    /// PLC of the new reading (the info file of each folder says which PLCs it read). A reading of one PLC, made
    /// with snapshot --plc, is often the newest one, and would make the next reading in the window a complete one.
    /// When none of the newest readings has them all, the newest reading stays the one. Nothing is looked at when
    /// there is no newest reading (nothing is taken over then).
    /// </summary>
    public static Snapshot? Covering(Snapshot? newest, string readingsDir, string projectPath, string excludeDir, IReadOnlyCollection<string> plcs)
    {
        if (newest == null || Has(newest.Plcs.Select(p => p.Plc), plcs)) return newest;
        foreach (var dir in Folders(readingsDir, projectPath, excludeDir).Take(NewestLookedAt))
        {
            if (string.Equals(Path.GetFullPath(dir), newest.Dir, StringComparison.OrdinalIgnoreCase)) continue;
            IReadOnlyList<string> read;
            try { read = Snapshot.ReadInfo(dir).Plcs.Select(p => p.Plc).ToList(); }
            catch (Exception ex) when (IsUnreadable(ex)) { continue; }
            if (!Has(read, plcs)) continue;
            try { return Snapshot.Load(dir); }
            catch (Exception ex) when (IsUnreadable(ex)) { }
        }
        return newest;
    }

    private static bool Has(IEnumerable<string> read, IEnumerable<string> wanted) =>
        wanted.All(name => read.Any(seen => string.Equals(seen, name, StringComparison.OrdinalIgnoreCase)));

    private static string Key(ManifestEntry entry) => entry.Plc + "\u0001" + entry.Kind + "\u0001" + entry.GroupPath + "\u0001" + entry.Name;

    private static bool IsUnreadable(Exception ex) =>
        ex is FileNotFoundException || ex is DirectoryNotFoundException || ex is InvalidDataException || ex is JsonException
            || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException;
}
