using System.Xml;
using SuperTia.Merge.Config;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Diff;

public sealed class ObjectDiff
{
    public ObjectRef Ref { get; set; } = new(ObjectKind.Block, "", "");

    /// <summary>FC, FB, OB, GlobalDB, InstanceDB, UDT or tag table.</summary>
    public string Description { get; set; } = "";
    public DiffCategory Category { get; set; }

    /// <summary>True for an object the family protects: sync never writes it, whatever its category is.</summary>
    public bool Protected { get; set; }

    public string SourceHash { get; set; } = "";
    public string TargetHash { get; set; } = "";
    public string SourceModified { get; set; } = "";
    public string TargetModified { get; set; } = "";

    /// <summary>Group path of the object in the target when it differs from the source (Relocated).</summary>
    public string TargetGroupPath { get; set; } = "";

    /// <summary>Name of the object in the target when it differs only in letter case.</summary>
    public string TargetName { get; set; } = "";

    /// <summary>Why the object could not be compared (Unexportable).</summary>
    public string Message { get; set; } = "";
    public List<string> Details { get; set; } = new();
}

public sealed class PlcDiff
{
    public string SourcePlc { get; set; } = "";
    public string TargetPlc { get; set; } = "";
    public string Family { get; set; } = "";
    public List<ObjectDiff> Objects { get; set; } = new();

    /// <summary>Information that is not a difference, for example a tag that lives in another table.</summary>
    public List<string> Notes { get; set; } = new();

    public int CountOf(DiffCategory category) => Objects.Count(o => o.Category == category);

    /// <summary>
    /// True when a sync would write, create or move at least one object of the target. Protected objects that
    /// exist on both sides never count (sync leaves them alone); objects that could not be compared do not
    /// count either, they are reported separately.
    /// </summary>
    public bool HasDifferences => Objects.Any(o =>
        o.Category == DiffCategory.Changed || o.Category == DiffCategory.Missing
        || o.Category == DiffCategory.Extra || o.Category == DiffCategory.Relocated);

    public int UnexportableCount => Objects.Count(o => o.Category == DiffCategory.Unexportable);
}

public static class Differ
{
    public static PlcDiff Compare(string sourcePlc, string targetPlc, Snapshot snapshot, FamilyConfig family)
    {
        var diff = new PlcDiff { SourcePlc = sourcePlc, TargetPlc = targetPlc, Family = family.Name };
        var source = snapshot.EntriesOf(sourcePlc)
            .Where(e => e.Kind != ObjectKind.TagTable && !family.IsExcluded(e.Name))
            .OrderBy(e => e.Ref.Key, StringComparer.OrdinalIgnoreCase).ToList();
        var targetEntries = snapshot.EntriesOf(targetPlc).Where(e => e.Kind != ObjectKind.TagTable && !family.IsExcluded(e.Name)).ToList();
        var target = targetEntries.GroupBy(e => e.Ref).ToDictionary(g => g.Key, g => g.First());
        var targetByName = targetEntries.GroupBy(NameKey).ToDictionary(g => g.Key, g => g.First());
        var matched = new HashSet<ObjectRef>();

        foreach (var s in source)
        {
            var entry = new ObjectDiff
            {
                Ref = s.Ref, Description = Describe(s), Protected = family.IsProtected(s.Name),
                SourceHash = s.Hash, SourceModified = s.Modified
            };
            ManifestEntry? t = null;
            if (target.TryGetValue(s.Ref, out var inPlace))
                t = inPlace;
            else if (targetByName.TryGetValue(NameKey(s), out var moved))
            {
                t = moved;
                entry.TargetName = moved.Name;
            }
            // Same place means the same kind and group; the name may still differ in letter case.
            var samePlace = t != null && string.Equals(s.GroupPath, t.GroupPath, StringComparison.OrdinalIgnoreCase);
            if (t != null)
            {
                entry.TargetHash = t.Hash;
                entry.TargetModified = t.Modified;
                matched.Add(t.Ref);
                if (!samePlace) entry.TargetGroupPath = t.GroupPath;
            }

            // Missing and unexportable come first: a protected object that cannot be compared must still say so.
            if (!s.IsExported)
            {
                entry.Category = DiffCategory.Unexportable;
                entry.Message = "source: " + Status(s);
            }
            else if (t == null)
            {
                entry.Category = DiffCategory.Missing;
            }
            else if (!t.IsExported)
            {
                entry.Category = DiffCategory.Unexportable;
                entry.Message = "target: " + Status(t);
            }
            // Compared with the logical hash: a block that came from an import has other statement ids than its source.
            else if (s.EqualityHash == t.EqualityHash && samePlace && string.Equals(s.Name, t.Name, StringComparison.Ordinal))
            {
                entry.Category = DiffCategory.Same;
            }
            else
            {
                entry.Details = s.EqualityHash == t.EqualityHash
                    ? new List<string> { "identical content" }
                    : ChangeDescriber.Describe(s, t, snapshot);
                if (!string.Equals(s.Name, t.Name, StringComparison.Ordinal))
                    entry.Details.Insert(0, "~ Name: " + s.Name + " -> " + t.Name);
                if (entry.Protected && samePlace)
                    entry.Category = DiffCategory.Protected;
                else
                    entry.Category = samePlace ? DiffCategory.Changed : DiffCategory.Relocated;
            }
            diff.Objects.Add(entry);
        }

        foreach (var t in targetEntries.Where(e => !matched.Contains(e.Ref)).OrderBy(e => e.Ref.Key, StringComparer.OrdinalIgnoreCase))
        {
            var entry = new ObjectDiff
            {
                Ref = t.Ref,
                Description = Describe(t),
                Protected = family.IsProtected(t.Name),
                TargetHash = t.Hash,
                TargetModified = t.Modified,
                Category = t.IsExported ? DiffCategory.Extra : DiffCategory.Unexportable
            };
            if (!t.IsExported) entry.Message = "target: " + Status(t);
            diff.Objects.Add(entry);
        }

        AddTagSummary(diff, sourcePlc, targetPlc, snapshot, family);
        return diff;
    }

    /// <summary>
    /// Tags and constants are compared over all tables of both PLCs by name (design section 8). The result is one
    /// pseudo object; in which table a tag lives is only noted, because that does not change the program.
    /// </summary>
    private static void AddTagSummary(PlcDiff diff, string sourcePlc, string targetPlc, Snapshot snapshot, FamilyConfig family)
    {
        var sourceTables = snapshot.EntriesOf(sourcePlc).Where(e => e.Kind == ObjectKind.TagTable).ToList();
        var targetTables = snapshot.EntriesOf(targetPlc).Where(e => e.Kind == ObjectKind.TagTable).ToList();
        if (sourceTables.Count == 0 && targetTables.Count == 0) return;

        var summary = new ObjectDiff { Ref = TagSummary.Ref, Description = TagSummary.Description, Category = DiffCategory.Same };
        diff.Objects.Add(summary);

        foreach (var e in sourceTables.Where(e => family.IsExcluded(e.Name)))
            diff.Notes.Add("Tag table '" + e.Name + "' is excluded and was not compared.");
        foreach (var e in targetTables.Where(e => family.IsExcluded(e.Name)))
            diff.Notes.Add("Tag table '" + e.Name + "' is excluded and was not compared.");
        var sourceReadable = sourceTables.Where(e => !family.IsExcluded(e.Name)).ToList();
        var targetReadable = targetTables.Where(e => !family.IsExcluded(e.Name)).ToList();

        var sourceNotExportable = sourceReadable.Where(e => !e.IsExported).ToList();
        var targetNotExportable = targetReadable.Where(e => !e.IsExported).ToList();
        if (sourceNotExportable.Count > 0 || targetNotExportable.Count > 0)
        {
            summary.Category = DiffCategory.Unexportable;
            summary.Message = (sourceNotExportable.Count > 0 ? "source: " + string.Join(", ", sourceNotExportable.Select(e => e.Name + " (" + Status(e) + ")")) + "; " : "")
                + (targetNotExportable.Count > 0 ? "target: " + string.Join(", ", targetNotExportable.Select(e => e.Name + " (" + Status(e) + ")")) : "");
            return;
        }

        var sourceTags = TagSetReader.ReadPlc(snapshot, sourcePlc, e => family.IsExcluded(e.Name));
        var targetTags = TagSetReader.ReadPlc(snapshot, targetPlc, e => family.IsExcluded(e.Name));
        var lines = TagSetDiff.Describe(sourceTags, targetTags);
        var changes = lines.Where(l => !l.StartsWith("i ", StringComparison.Ordinal)).ToList();
        summary.Details = changes;
        if (changes.Count > 0) summary.Category = DiffCategory.Changed;

        foreach (var line in lines.Where(l => l.StartsWith("i ", StringComparison.Ordinal)))
        {
            // "i tag 'X' is in table ..." becomes "Tag 'X' is in table ...; the table layout is not part of a sync".
            var note = line.Substring(2);
            diff.Notes.Add(char.ToUpperInvariant(note[0]) + note.Substring(1) + "; the table layout is not part of a sync");
        }
        foreach (var name in sourceTags.Tables.Where(n => !targetTags.Tables.Contains(n)))
            diff.Notes.Add("Tag table '" + name + "' exists only in the source");
        foreach (var name in targetTags.Tables.Where(n => !sourceTags.Tables.Contains(n)))
            diff.Notes.Add("Tag table '" + name + "' exists only in the target");
    }

    private static string NameKey(ManifestEntry e) => e.Kind + "\u001F" + e.Name.ToUpperInvariant();

    private static string Describe(ManifestEntry e) =>
        e.Kind == ObjectKind.Type ? "UDT"
        : e.Kind == ObjectKind.TagTable ? "tag table"
        : e.BlockType.Length > 0 ? e.BlockType : "block";

    private static string Status(ManifestEntry e) => ExportReasons.Describe(e);
}
