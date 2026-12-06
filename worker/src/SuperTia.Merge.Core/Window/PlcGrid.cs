using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Window;

/// <summary>What one PLC has for one object, as a square of the grid shows it.</summary>
public enum GridKind
{
    /// <summary>The version that is on the most PLCs, and on more than half of the group.</summary>
    Common,

    /// <summary>Another version of the object.</summary>
    Other,

    /// <summary>Another version, and the newest change of the row.</summary>
    Newest,

    /// <summary>The PLC does not have the object.</summary>
    Missing,

    /// <summary>The object is there but could not be read.</summary>
    Unreadable
}

/// <summary>One square of the grid: what a PLC has for an object.</summary>
public sealed class GridCell
{
    public GridKind Kind { get; set; }

    /// <summary>The number of the version as the row numbers it (1, 2, ...); 0 for the version of the most PLCs, and when the PLC has nothing readable.</summary>
    public int Number { get; set; }

    /// <summary>The change date of the version ("yyyy-MM-dd HH:mm:ss"); empty when none is known.</summary>
    public string Modified { get; set; } = "";

    /// <summary>Why the object could not be read; empty unless the kind is Unreadable.</summary>
    public string Reason { get; set; } = "";
}

/// <summary>One version of an object in the group, and which PLCs have it.</summary>
public sealed class GridVersion
{
    /// <summary>0 for the version of the most PLCs, else 1, 2, ...</summary>
    public int Number { get; set; }
    public IReadOnlyList<string> Plcs { get; set; } = Array.Empty<string>();

    /// <summary>The newest modification date on the PLCs that have the version; empty when none is known.</summary>
    public string ModifiedLatest { get; set; } = "";
    public bool Newest { get; set; }
}

/// <summary>One object of the group against every PLC of the group.</summary>
public sealed class GridRow
{
    public ObjectRef Ref { get; set; } = new(ObjectKind.Block, "", "");
    public string Name => Ref.Name;

    /// <summary>What it is: "OB 1", "STL FC 10", "GlobalDB 5", "PLC data type", or how the tags are compared.</summary>
    public string What { get; set; } = "";

    /// <summary>On the protected list of the group: TiaMerge never writes it.</summary>
    public bool Protected { get; set; }

    /// <summary>Not the same on every PLC: a second version, a PLC that lacks it, or a PLC where it could not be read.</summary>
    public bool Differs { get; set; }

    /// <summary>Every PLC that has the object, has a version of its own: there is no version on more than one PLC.</summary>
    public bool OwnVersionOnEveryPlc { get; set; }

    /// <summary>One per column, in the order of the columns.</summary>
    public IReadOnlyList<GridCell> Cells { get; set; } = Array.Empty<GridCell>();

    /// <summary>The versions of the object in the group: that of the most PLCs first (number 0), then by number.</summary>
    public IReadOnlyList<GridVersion> Versions { get; set; } = Array.Empty<GridVersion>();
}

/// <summary>One PLC of the group: a column of the grid.</summary>
public sealed class GridColumn
{
    public string Plc { get; set; } = "";
    public string Device { get; set; } = "";

    /// <summary>The cell code as the PLC name spells it, in capitals ("01A"); the PLC name when it has none.</summary>
    public string Code { get; set; } = "";

    /// <summary>How many objects differ on this PLC, as "Which PLC has the change?" counts them.</summary>
    public int Different { get; set; }

    /// <summary>How many objects of the PLC could not be read because they are not compiled.</summary>
    public int NotCompiled { get; set; }
}

/// <summary>
/// All PLCs of one group next to each other: a column per PLC, a row per object, a square per PLC and object
/// (design of 1 December 2026, the grid). Made from the last reading on top of <see cref="Matrix"/>, the comparison
/// the window uses everywhere. Pure: nothing here reads TIA Portal or files.
/// </summary>
public sealed class PlcGrid
{
    private PlcGrid(string family, List<GridColumn> columns, List<GridRow> rows)
    {
        Family = family;
        Columns = columns;
        Rows = rows;
    }

    public string Family { get; }

    /// <summary>In the order of the cell code in the PLC names; a PLC without one last, by name.</summary>
    public IReadOnlyList<GridColumn> Columns { get; }

    /// <summary>Every object of the group: those that differ first, then those that are the same everywhere.</summary>
    public IReadOnlyList<GridRow> Rows { get; }

    /// <summary>The objects that are the same on every PLC: shown only when he asks for them.</summary>
    public int Hidden => Rows.Count(r => !r.Differs);

    public IReadOnlyList<GridRow> Shown(bool alsoSame) => alsoSame ? Rows : Rows.Where(r => r.Differs).ToList();

    public GridRow? Row(string name) => Rows.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase));

    public GridColumn? Column(string plc) => Columns.FirstOrDefault(c => string.Equals(c.Plc, plc, StringComparison.OrdinalIgnoreCase));

    /// <summary>The place of a column in the grid.</summary>
    public int Index(GridColumn column) => Columns.ToList().IndexOf(column);

    // ---- made from the reading ----------------------------------------------------------------------------------------

    /// <summary>The grid of one group as a reading shows it.</summary>
    public static PlcGrid Build(FamilyConfig family, Snapshot snapshot)
    {
        var matrix = Matrix.Compute(family, snapshot);
        var candidates = SourceCandidates.Find(family, snapshot);
        var columns = snapshot.Plcs.Where(p => string.Equals(p.Family, family.Name, StringComparison.OrdinalIgnoreCase))
            .Select(p => new GridColumn { Plc = p.Plc, Device = p.Device })
            .OrderBy(c => PlcNameResolver.ColumnOrder(c.Plc))
            .Select(c =>
            {
                c.Code = PlcNameResolver.CellCodeIn(c.Plc) ?? c.Plc;
                var candidate = candidates.FirstOrDefault(x => string.Equals(x.Plc, c.Plc, StringComparison.OrdinalIgnoreCase));
                if (candidate != null) c.Different = candidate.DifferingObjects;
                return c;
            })
            .ToList();
        var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < columns.Count; i++) place[columns[i].Plc] = i;

        var entries = snapshot.Entries.Where(e => string.Equals(e.Family, family.Name, StringComparison.OrdinalIgnoreCase)).ToList();
        var rows = matrix.Objects.Select(o => RowOf(o, columns.Count, place, entries)).ToList();
        // How many objects of a PLC could not be read: counted from the squares, so that also a PLC that differs in
        // nothing it can copy gets its mark when one of its objects is not compiled.
        foreach (var column in columns)
        {
            var at = place[column.Plc];
            column.NotCompiled = rows.Count(r => !r.Protected && r.Cells[at].Kind == GridKind.Unreadable);
        }
        rows.Sort(Compare);
        return new PlcGrid(family.Name, columns, rows);
    }

    private static int Rank(GridRow row) =>
        row.Ref.Equals(TagSummary.Ref) ? 3 : row.Ref.Kind == ObjectKind.Type ? 0 : row.Ref.Kind == ObjectKind.Block ? 1 : 2;

    /// <summary>The objects that differ come first; then PLC data types, blocks and tag tables, by name; the tags and constants last.</summary>
    private static int Compare(GridRow a, GridRow b)
    {
        if (a.Differs != b.Differs) return a.Differs ? -1 : 1;
        if (Rank(a) != Rank(b)) return Rank(a).CompareTo(Rank(b));
        return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>One object of the comparison against every PLC.</summary>
    private static GridRow RowOf(ObjectVersions o, int groupSize, Dictionary<string, int> place, List<ManifestEntry> entries)
    {
        var versions = o.Versions;
        // The version of the most PLCs: on more PLCs than any other, and on more than half of the group.
        var common = -1;
        if (versions.Count > 0 && (versions.Count == 1 || versions[0].Plcs.Count > versions[1].Plcs.Count)
            && versions[0].Plcs.Count * 2 > groupSize)
            common = 0;

        // Every other version gets a number: on the most PLCs first, then the newest change first, then the first column.
        var numbers = new int[versions.Count];
        var order = Enumerable.Range(0, versions.Count).Where(i => i != common)
            .OrderByDescending(i => versions[i].Plcs.Count)
            .ThenByDescending(i => versions[i].ModifiedLatest, StringComparer.Ordinal)
            .ThenBy(i => versions[i].Plcs.Min(p => place.TryGetValue(p, out var at) ? at : int.MaxValue))
            .ToList();
        for (var n = 0; n < order.Count; n++) numbers[order[n]] = n + 1;
        if (common >= 0) numbers[common] = 0;

        // With two versions of one PLC each it is not clear which is the change: the newer one is the newest change
        // then, as anywhere else. Three and more versions of one PLC each is an object with a version of its own everywhere.
        var ownOnEveryPlc = common < 0 && versions.Count >= 3 && versions.All(v => v.Plcs.Count == 1);

        // The newest change: later than every other version, not the version of the most PLCs, and the row is not
        // one where every PLC has a version of its own. Every version must have a date: without the date of one of them
        // it is not known which change is the newest.
        var newest = -1;
        if (versions.Count > 0 && versions.All(v => v.ModifiedLatest.Length > 0))
        {
            var top = versions.Select((v, i) => (v, i)).OrderByDescending(x => x.v.ModifiedLatest, StringComparer.Ordinal).ToList();
            if ((top.Count == 1 || top[0].v.ModifiedLatest != top[1].v.ModifiedLatest) && top[0].i != common && !ownOnEveryPlc)
                newest = top[0].i;
        }

        var versionOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < versions.Count; i++)
            foreach (var plc in versions[i].Plcs) versionOf[plc] = i;
        var cells = place.OrderBy(pair => pair.Value).Select(pair =>
        {
            if (versionOf.TryGetValue(pair.Key, out var i))
                return new GridCell
                {
                    Kind = i == common ? GridKind.Common : i == newest ? GridKind.Newest : GridKind.Other,
                    Number = numbers[i],
                    Modified = versions[i].ModifiedLatest
                };
            return o.Unexportable.TryGetValue(pair.Key, out var reason)
                ? new GridCell { Kind = GridKind.Unreadable, Reason = reason }
                : new GridCell { Kind = GridKind.Missing };
        }).ToList();
        var entry = entries.FirstOrDefault(e => e.Ref.Equals(o.Ref));
        return new GridRow
        {
            Ref = o.Ref,
            What = o.Ref.Equals(TagSummary.Ref) ? "all tag tables, by name" : entry != null ? OwnValues.Describe(entry) : "",
            Protected = o.Protected,
            // A PLC of the group that has nothing at all is not in the comparison's list of PLCs: its square says it.
            Differs = versions.Count > 1 || o.Unexportable.Count > 0 || o.MissingPlcs.Count > 0 || cells.Any(c => c.Kind == GridKind.Missing),
            OwnVersionOnEveryPlc = ownOnEveryPlc,
            Cells = cells,
            Versions = Enumerable.Range(0, versions.Count).OrderBy(i => numbers[i]).Select(i => new GridVersion
            {
                Number = numbers[i], Plcs = versions[i].Plcs, ModifiedLatest = versions[i].ModifiedLatest, Newest = i == newest
            }).ToList()
        };
    }
    // ---- the line under the grid --------------------------------------------------------------------------------------

    /// <summary>How many other versions the line names at the most; with more it counts them.</summary>
    private const int VersionsNamed = 3;

    /// <summary>
    /// The sentences for one square, as the line under the grid shows them: what the PLC has for the object and
    /// when it was changed, then what the other PLCs of the group have.
    /// </summary>
    public IReadOnlyList<string> Describe(GridRow row, GridColumn column)
    {
        var at = Index(column);
        var cell = at >= 0 && at < row.Cells.Count ? row.Cells[at] : new GridCell { Kind = GridKind.Missing };
        var lines = new List<string>();
        GridVersion? version = null;
        if (cell.Kind == GridKind.Missing)
        {
            lines.Add(row.Name + " is not on " + column.Plc + ".");
        }
        else if (cell.Kind == GridKind.Unreadable)
        {
            lines.Add(row.Name + " on " + column.Plc + " could not be read: " + WithoutFinalPeriod(cell.Reason) + ".");
        }
        else
        {
            version = row.Versions.FirstOrDefault(v => v.Plcs.Contains(column.Plc, StringComparer.OrdinalIgnoreCase));
            var what = cell.Kind == GridKind.Common
                ? version!.Plcs.Count == 1 ? "the only PLC that has it" : "the same version as " + Count(version.Plcs.Count - 1, "other PLC")
                : cell.Kind == GridKind.Newest ? "the newest change (version " + cell.Number + ")" : "another version (version " + cell.Number + ")";
            lines.Add(row.Name + " on " + column.Plc + ": " + what + Changed(cell.Modified) + ".");
        }
        if (Columns.Count <= 1) return lines;
        lines.Add(WhatTheOthersHave(row, cell, version, column.Plc));
        return lines;
    }

    /// <summary>
    /// What the other PLCs of the group have: one clause per version, the largest first (also the version he clicked,
    /// when other PLCs have it); then the PLCs without the object and those where it could not be read. With more
    /// than <see cref="VersionsNamed"/> other versions they are counted instead of named.
    /// </summary>
    private string WhatTheOthersHave(GridRow row, GridCell cell, GridVersion? version, string plc)
    {
        var others = Columns.Count - 1;
        var rest = row.Versions.Where(v => !ReferenceEquals(v, version)).ToList();
        var missing = row.Cells.Count(c => c.Kind == GridKind.Missing) - (cell.Kind == GridKind.Missing ? 1 : 0);
        var unreadable = row.Cells.Count(c => c.Kind == GridKind.Unreadable) - (cell.Kind == GridKind.Unreadable ? 1 : 0);
        if (rest.Count == 0 && missing == 0 && unreadable == 0 && (version == null || version.Plcs.Count == 1))
            return "No other PLC has it.";
        // A group of two PLCs: the other PLC is named, because it is the only one.
        if (others == 1) return AboutTheOtherPlc(row, version, plc);
        var prefix = "The other " + Count(others, "PLC") + ": ";
        if (rest.Count > VersionsNamed)
        {
            var most = rest.Max(v => v.Plcs.Count);
            var counted = rest.Count + " other versions, on "
                + (rest.All(v => v.Plcs.Count == most) ? Count(most, "PLC") + " each" : Count(most, "PLC") + " at the most");
            var parts = new List<string>();
            if (version != null && version.Plcs.Count > 1) parts.Add(VersionClause(version, plc));
            parts.Add(counted);
            parts.AddRange(WithoutIt(missing, unreadable));
            // Are the versions the only thing to say, then it is one sentence.
            return parts.Count == 1 ? "The other " + Count(others, "PLC") + " have " + counted + "." : prefix + string.Join("; ", parts) + ".";
        }
        var largest = row.Versions.OrderByDescending(v => v.Plcs.Count).ThenBy(v => v.Number).FirstOrDefault();
        var clauses = row.Versions.OrderByDescending(v => v.Plcs.Count).ThenBy(v => v.Number)
            .Select(v => Clause(v, version, largest, plc)).Where(text => text.Length > 0).ToList();
        clauses.AddRange(WithoutIt(missing, unreadable));
        return clauses.Count == 0 ? "No other PLC has it." : prefix + string.Join("; ", clauses) + ".";
    }

    /// <summary>In a group of two PLCs: what the only other PLC has, named because "1" alone reads badly.</summary>
    private string AboutTheOtherPlc(GridRow row, GridVersion? version, string plc)
    {
        var other = Columns.First(c => !string.Equals(c.Plc, plc, StringComparison.OrdinalIgnoreCase));
        var otherCell = row.Cells[Index(other)];
        if (otherCell.Kind == GridKind.Missing) return "The other PLC, " + other.Plc + ", does not have it.";
        if (otherCell.Kind == GridKind.Unreadable) return "The other PLC, " + other.Plc + ", could not be read.";
        var otherVersion = row.Versions.FirstOrDefault(v => v.Plcs.Contains(other.Plc, StringComparer.OrdinalIgnoreCase));
        if (otherVersion == null) return "The other PLC, " + other.Plc + ", does not have it.";
        return ReferenceEquals(otherVersion, version)
            ? "The other PLC, " + other.Plc + ", has the same version" + InBrackets(otherVersion.ModifiedLatest) + "."
            : "The other PLC, " + other.Plc + ", has version " + otherVersion.Number + InBrackets(otherVersion.ModifiedLatest) + ".";
    }

    private static IEnumerable<string> WithoutIt(int missing, int unreadable)
    {
        if (missing > 0) yield return Plural(missing, "does not have it", "do not have it");
        if (unreadable > 0) yield return Plural(unreadable, "could not be read", "could not be read");
    }

    /// <summary>The version he clicked, when other PLCs have it too.</summary>
    private static string VersionClause(GridVersion version, string plc) =>
        version.Number == 0
            ? Plural(version.Plcs.Count - 1, "has", "have") + " the same version" + InBrackets(version.ModifiedLatest)
            : "version " + version.Number + " is on " + Named(version.Plcs.Where(p => !string.Equals(p, plc, StringComparison.OrdinalIgnoreCase))) + InBrackets(version.ModifiedLatest);

    /// <summary>
    /// The clause for one version. The version of the most PLCs and the largest version say how many PLCs have the
    /// same version; a version on one PLC alone is not named when he clicked it (it is the first line).
    /// </summary>
    private static string Clause(GridVersion v, GridVersion? version, GridVersion? largest, string plc)
    {
        if (ReferenceEquals(v, version))
            return v.Plcs.Count > 1 ? VersionClause(v, plc) : "";
        if (ReferenceEquals(v, largest) && v.Plcs.Count >= 2)
            return Plural(v.Plcs.Count, "has", "have") + " the same version" + InBrackets(v.ModifiedLatest);
        return "version " + v.Number + " is on " + Named(v.Plcs) + InBrackets(v.ModifiedLatest);
    }

    /// <summary>", last changed 25-11-2026 14:30" in the first line; nothing without a date.</summary>
    /// <summary>The reason without the period the reading put after it: "The export failed" and "… (The export failed.)".</summary>
    private static string WithoutFinalPeriod(string reason) =>
        reason.EndsWith(".)", StringComparison.Ordinal) ? reason.Substring(0, reason.Length - 2) + ")" : reason.TrimEnd('.');

    private static string Changed(string modified) => modified.Length > 0 ? ", last changed " + WindowFlow.Day(modified) : "";

    /// <summary>" (last changed 25-11-2026 14:30)" in the second line; nothing without a date.</summary>
    private static string InBrackets(string modified) => modified.Length > 0 ? " (last changed " + WindowFlow.Day(modified) + ")" : "";

    private static string Plural(int count, string singular, string plural) => count + " " + (count == 1 ? singular : plural);

    private static string Count(int count, string thing) => count + " " + thing + (count == 1 ? "" : "s");

    /// <summary>The names of PLCs, at most three, then how many more.</summary>
    private static string Named(IEnumerable<string> plcs)
    {
        var names = plcs.ToList();
        if (names.Count <= VersionsNamed) return string.Join(", ", names);
        var more = names.Count - VersionsNamed;
        return string.Join(", ", names.Take(VersionsNamed)) + " and " + (more == 1 ? "1 more" : more + " more");
    }
}
