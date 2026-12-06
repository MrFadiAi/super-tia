using System.Text;
using SuperTia.Merge.Config;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Diff;

public sealed class VersionGroup
{
    public string Hash { get; set; } = "";
    public List<string> Plcs { get; set; } = new();
    public string ModifiedEarliest { get; set; } = "";
    public string ModifiedLatest { get; set; } = "";
}

public sealed class ObjectVersions
{
    public ObjectRef Ref { get; set; } = new(ObjectKind.Block, "", "");
    public bool Protected { get; set; }

    /// <summary>Content versions, the most common one first.</summary>
    public List<VersionGroup> Versions { get; } = new();

    /// <summary>
    /// The version that outnumbers every other one and is on at least half of the PLCs; empty when there is none.
    /// </summary>
    public string MajorityHash { get; set; } = "";

    /// <summary>PLCs whose exported version differs from the majority version; empty when there is no majority.</summary>
    public List<string> DeviatingPlcs { get; } = new();

    /// <summary>PLC software name to the reason its object could not be exported.</summary>
    public Dictionary<string, string> Unexportable { get; } = new();

    /// <summary>PLCs of the family that do not have the object at all.</summary>
    public List<string> MissingPlcs { get; } = new();

    /// <summary>Information that is not a difference, for example in which tag table a tag lives on which PLCs.</summary>
    public List<string> Notes { get; } = new();

    public bool HasDrift => Versions.Count > 1 || Unexportable.Count > 0 || MissingPlcs.Count > 0;

    /// <summary>True when the PLCs really differ in this object; objects that only could not be compared do not count.</summary>
    public bool HasDifferences => Versions.Count > 1 || MissingPlcs.Count > 0;
}

public sealed class MatrixResult
{
    public string Family { get; set; } = "";
    public List<string> Plcs { get; } = new();
    public List<ObjectVersions> Objects { get; } = new();

    /// <summary>Per PLC software name: number of objects that differ from the majority version (protected objects excluded).</summary>
    public Dictionary<string, int> DeviationsPerPlc { get; } = new();

    /// <summary>Per PLC software name: number of objects that could not be exported.</summary>
    public Dictionary<string, int> UnexportablePerPlc { get; } = new();
    public int IdenticalObjects { get; set; }

    /// <summary>True when at least one object really differs between the PLCs of the family.</summary>
    public bool HasDifferences => Objects.Any(o => o.HasDifferences && !o.Protected);

    public int UnexportableObjectCount => Objects.Count(o => o.Unexportable.Count > 0);
}

public static class Matrix
{
    public static MatrixResult Compute(FamilyConfig family, Snapshot snapshot)
    {
        var result = new MatrixResult { Family = family.Name };
        var entries = snapshot.Entries.Where(e => string.Equals(e.Family, family.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        result.Plcs.AddRange(entries.Select(e => e.Plc).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase));
        foreach (var plc in result.Plcs)
        {
            result.DeviationsPerPlc[plc] = 0;
            result.UnexportablePerPlc[plc] = 0;
        }

        var excluded = entries.Where(e => !family.IsExcluded(e.Name)).ToList();
        foreach (var group in excluded.Where(e => e.Kind != ObjectKind.TagTable).GroupBy(e => e.Ref)
                     .OrderBy(g => g.Key.Key, StringComparer.OrdinalIgnoreCase))
        {
            var o = new ObjectVersions { Ref = group.Key, Protected = family.IsProtected(group.Key.Name) };
            // Versions are logical versions: a block that came from an import is the same version as its source.
            foreach (var version in group.Where(e => e.IsExported).GroupBy(e => e.EqualityHash)
                         .OrderByDescending(v => v.Count()).ThenBy(v => v.Key, StringComparer.Ordinal))
            {
                var dates = version.Select(e => e.Modified).Where(d => d.Length > 0).OrderBy(d => d, StringComparer.Ordinal).ToList();
                o.Versions.Add(new VersionGroup
                {
                    Hash = version.Key,
                    Plcs = version.Select(e => e.Plc).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(),
                    ModifiedEarliest = dates.FirstOrDefault() ?? "",
                    ModifiedLatest = dates.Count > 0 ? dates[dates.Count - 1] : ""
                });
            }
            foreach (var e in group.Where(e => !e.IsExported))
                o.Unexportable[e.Plc] = ExportReasons.Describe(e);

            var present = group.Select(e => e.Plc).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            o.MissingPlcs.AddRange(result.Plcs.Where(plc => !present.Contains(plc)));
            Finish(result, o, present);
        }

        AddTagSummary(result, family, snapshot, excluded);
        return result;
    }

    /// <summary>
    /// Majority, deviations and per-PLC counters of one object. Most of the family not having the object
    /// makes the PLCs that have it the exception. Protected objects are listed but never counted as deviations.
    /// </summary>
    private static void Finish(MatrixResult result, ObjectVersions o, List<string> present)
    {
        var hasMajority = o.Versions.Count > 0
                          && (o.Versions.Count == 1 || o.Versions[0].Plcs.Count > o.Versions[1].Plcs.Count)
                          && o.Versions[0].Plcs.Count * 2 >= present.Count;
        o.MajorityHash = hasMajority ? o.Versions[0].Hash : "";
        if (hasMajority) foreach (var version in o.Versions.Skip(1)) o.DeviatingPlcs.AddRange(version.Plcs);

        if (hasMajority && o.MissingPlcs.Count > present.Count)
        {
            // Most of the family does not have the object, so the PLCs that have it are the exception.
            o.DeviatingPlcs.Clear();
            o.DeviatingPlcs.AddRange(o.Versions.SelectMany(v => v.Plcs).Concat(o.Unexportable.Keys));
        }

        result.Objects.Add(o);
        if (!o.HasDrift) result.IdenticalObjects++;
        if (o.Protected) return;
        foreach (var plc in o.DeviatingPlcs) Count(result.DeviationsPerPlc, plc);
        if (hasMajority && o.MissingPlcs.Count > 0 && o.MissingPlcs.Count <= present.Count)
            foreach (var plc in o.MissingPlcs) Count(result.DeviationsPerPlc, plc);
        foreach (var plc in o.Unexportable.Keys) Count(result.UnexportablePerPlc, plc);
    }

    /// <summary>
    /// Tag tables of a family as one object: one version per distinct set of tags and constants, in whatever
    /// table they live. Notes say in which table a tag lives when that differs between PLCs.
    /// </summary>
    private static void AddTagSummary(MatrixResult result, FamilyConfig family, Snapshot snapshot, List<ManifestEntry> excluded)
    {
        var tables = excluded.Where(e => e.Kind == ObjectKind.TagTable).ToList();
        if (tables.Count == 0) return;
        var o = new ObjectVersions { Ref = TagSummary.Ref };
        // Per tag or constant: in which tables it lives on which PLCs.
        var placements = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.OrdinalIgnoreCase);

        foreach (var plc in result.Plcs)
        {
            var plcTables = tables.Where(e => string.Equals(e.Plc, plc, StringComparison.OrdinalIgnoreCase)).ToList();
            if (plcTables.Count == 0) continue;
            var notExported = plcTables.Where(e => !e.IsExported).ToList();
            if (notExported.Count > 0)
            {
                o.Unexportable[plc] = string.Join(", ", notExported.Select(e => e.Name + " (" + ExportReasons.Describe(e) + ")"));
                continue;
            }
            TagSet set;
            try { set = TagSetReader.ReadPlc(snapshot, plc); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException)
            {
                o.Unexportable[plc] = "tag tables could not be read: " + ex.Message;
                continue;
            }
            var fingerprint = Hashing.Sha256Hex(Encoding.UTF8.GetBytes(set.Fingerprint()));
            var version = o.Versions.FirstOrDefault(v => v.Hash == fingerprint);
            if (version == null)
            {
                version = new VersionGroup { Hash = fingerprint };
                o.Versions.Add(version);
            }
            version.Plcs.Add(plc);
            foreach (var tag in set.Tags.Values) RememberPlacement(placements, "Tag", tag.Name, tag.Table, plc);
            foreach (var constant in set.Constants.Values) RememberPlacement(placements, "Constant", constant.Name, constant.Table, plc);
        }

        var ordered = o.Versions.OrderByDescending(v => v.Plcs.Count)
            .ThenBy(v => v.Plcs.FirstOrDefault(), StringComparer.OrdinalIgnoreCase).ToList();
        o.Versions.Clear();
        foreach (var version in ordered)
        {
            version.Plcs.Sort(StringComparer.OrdinalIgnoreCase);
            o.Versions.Add(version);
        }
        foreach (var entry in placements)
        {
            if (entry.Value.Count < 2) continue;
            var separator = entry.Key.IndexOf('\u001F');
            var tablesOrdered = entry.Value.OrderByDescending(kv => kv.Value.Count).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase);
            o.Notes.Add(entry.Key.Substring(0, separator) + " '" + entry.Key.Substring(separator + 1) + "' is in "
                + string.Join(" and in ", tablesOrdered.Select(kv => "table '" + kv.Key + "' on " + kv.Value.Count + (kv.Value.Count == 1 ? " PLC" : " PLCs"))));
        }
        // Majority, deviations and counters as for every other object; PLCs whose tables could not be read count as present.
        Finish(result, o, o.Versions.SelectMany(v => v.Plcs).Concat(o.Unexportable.Keys).ToList());
    }

    private static void RememberPlacement(Dictionary<string, Dictionary<string, List<string>>> placements, string kind, string name, string table, string plc)
    {
        var key = kind + "\u001F" + name;
        if (!placements.TryGetValue(key, out var byTable))
            placements[key] = byTable = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (!byTable.TryGetValue(table, out var plcs)) byTable[table] = plcs = new List<string>();
        if (!plcs.Contains(plc)) plcs.Add(plc);
    }

    private static void Count(Dictionary<string, int> counter, string key)
    {
        if (!counter.ContainsKey(key)) counter[key] = 0;
        counter[key]++;
    }
}
