using System.Text;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Reports;

/// <summary>Console, Markdown and table output for a pairwise diff and for a family matrix.</summary>
public static class DiffReport
{
    /// <summary>Detail lines printed per object on the console; the report file has all of them.</summary>
    public const int ConsoleDetailLines = 6;

    /// <summary>Maximum length of the list of differences that is printed on the console and in the report.</summary>
    public const int MaxDetailLines = 200;

    public const string Legend =
        "+ exists only in the source and will be added to the target. "
        + "- line inside an object: removed from that object by the sync. "
        + "~ changed, shown as current (target) -> after the sync (source). "
        + "Objects under 'Extra in target' exist only in the target and are never deleted.";

    private static readonly string[] SummaryHeader =
        { "Same", "Changed", "Missing in target", "Extra in target", "Relocated", "Unexportable", "Protected" };

    public static string ToMarkdown(PlcDiff diff, Snapshot snapshot)
    {
        var text = new StringBuilder();
        text.AppendLine("# Super Tia diff: source " + diff.SourcePlc + ", target " + diff.TargetPlc);
        text.AppendLine();
        AppendSnapshotInfo(text, snapshot);
        text.AppendLine("Family: " + diff.Family);
        text.AppendLine();
        text.AppendLine("Legend: " + Legend);
        text.AppendLine();
        text.AppendLine("## Summary");
        text.AppendLine();
        text.AppendLine(Table(SummaryHeader, new[]
        {
            SummaryHeader.Select(h => diff.CountOf(ParseCategory(h)).ToString()).ToArray()
        }));
        if (diff.UnexportableCount > 0)
        {
            text.AppendLine();
            text.AppendLine(NotComparedNote(diff.UnexportableCount));
        }
        AppendSection(text, "Changed", diff, DiffCategory.Changed, true);
        AppendSection(text, "Missing in target", diff, DiffCategory.Missing, false);
        AppendSection(text, "Extra in target", diff, DiffCategory.Extra, false);
        AppendSection(text, "Relocated", diff, DiffCategory.Relocated, true);
        AppendSection(text, "Unexportable", diff, DiffCategory.Unexportable, false);
        AppendProtectedSection(text, diff, snapshot);
        text.AppendLine();
        text.AppendLine("## Notes");
        text.AppendLine();
        if (diff.Notes.Count == 0) text.AppendLine("(none)");
        else foreach (var note in diff.Notes) text.AppendLine("- " + note);
        return text.ToString();
    }

    public static string ToMarkdown(MatrixResult matrix, Snapshot snapshot)
    {
        var text = new StringBuilder();
        text.AppendLine("# Super Tia diff: family " + matrix.Family + " (every PLC against the majority)");
        text.AppendLine();
        AppendSnapshotInfo(text, snapshot);
        text.AppendLine();
        text.AppendLine("Legend: " + Legend);
        text.AppendLine();
        text.AppendLine(matrix.Plcs.Count + " PLCs, " + matrix.Objects.Count + " objects, " + matrix.IdenticalObjects
            + " identical on every PLC.");
        text.AppendLine();
        text.AppendLine("## Deviations per PLC");
        text.AppendLine();
        text.AppendLine(Table(new[] { "PLC", "Differing objects", "Not exportable" }, matrix.Plcs.Select(plc => new[]
        {
            plc,
            Value(matrix.DeviationsPerPlc, plc).ToString(),
            Value(matrix.UnexportablePerPlc, plc).ToString()
        })));
        var differing = matrix.Objects.Where(o => o.HasDifferences && !o.Protected).ToList();
        var notCompared = matrix.Objects.Where(o => o.Unexportable.Count > 0).ToList();
        var protectedObjects = matrix.Objects.Where(o => o.Protected && o.HasDrift).ToList();

        text.AppendLine();
        text.AppendLine("## Objects with differences (" + differing.Count + ")");
        text.AppendLine();
        if (differing.Count == 0) text.AppendLine("(none)");
        foreach (var o in differing) AppendMatrixObject(text, o, snapshot, false);

        text.AppendLine();
        text.AppendLine("## Objects that could not be compared on every PLC (" + notCompared.Count + ")");
        text.AppendLine();
        if (notCompared.Count == 0) text.AppendLine("(none)");
        foreach (var o in notCompared) AppendMatrixObject(text, o, snapshot, false);

        text.AppendLine();
        text.AppendLine("## Protected objects with per-PLC values (" + protectedObjects.Count + ", sync never writes these)");
        text.AppendLine();
        if (protectedObjects.Count == 0) text.AppendLine("(none)");
        foreach (var o in protectedObjects) AppendMatrixObject(text, o, snapshot, true);
        return text.ToString();
    }

    public static IReadOnlyList<string> ToConsoleLines(PlcDiff diff)
    {
        var lines = new List<string>();
        lines.Add("Source " + diff.SourcePlc + " -> target " + diff.TargetPlc + ":  same " + diff.CountOf(DiffCategory.Same)
            + ", changed " + diff.CountOf(DiffCategory.Changed) + ", missing " + diff.CountOf(DiffCategory.Missing)
            + ", extra " + diff.CountOf(DiffCategory.Extra) + ", relocated " + diff.CountOf(DiffCategory.Relocated)
            + ", unexportable " + diff.CountOf(DiffCategory.Unexportable) + ", protected " + diff.CountOf(DiffCategory.Protected));

        var shown = new List<ObjectDiff>();
        foreach (var group in diff.Objects.Where(o => o.Category == DiffCategory.Unexportable)
                     .GroupBy(o => o.Message).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            // Objects that could not be compared for the same reason share one line; their names are in the report.
            if (group.Count() > 1)
                lines.Add("  " + "NOT-EXPORTED".PadRight(13) + group.Count() + " objects (" + group.Key + "); names in the report");
            else
                shown.AddRange(group);
        }
        foreach (var o in diff.Objects.Where(o => o.Category != DiffCategory.Unexportable && o.Category != DiffCategory.Same)
                     .Concat(shown).OrderBy(o => diff.Objects.IndexOf(o)))
        {
            var label = o.Category == DiffCategory.Changed ? "CHANGED"
                : o.Category == DiffCategory.Missing ? "MISSING"
                : o.Category == DiffCategory.Extra ? "EXTRA"
                : o.Category == DiffCategory.Relocated ? "RELOCATED"
                : o.Category == DiffCategory.Protected ? "PROTECTED" : "NOT-EXPORTED";
            var line = "  " + label.PadRight(13) + o.Ref.DisplayName + " (" + o.Description + ")";
            if (o.Category == DiffCategory.Relocated)
                line += "  [target group: " + (o.TargetGroupPath.Length > 0 ? o.TargetGroupPath : "(root group)") + "]";
            lines.Add(line);
            if (o.Message.Length > 0) lines.Add("        " + o.Message);
            lines.AddRange(o.Details.Take(ConsoleDetailLines).Select(d => "        " + d));
            if (o.Details.Count > ConsoleDetailLines)
                lines.Add("        ... (" + (o.Details.Count - ConsoleDetailLines) + " more lines in the report, which lists up to " + MaxDetailLines + ")");
        }
        if (diff.UnexportableCount > 0) lines.Add("  " + NotComparedNote(diff.UnexportableCount));
        lines.AddRange(diff.Notes.Select(n => "  note: " + n));
        return lines;
    }

    public static IReadOnlyList<string> ToConsoleLines(MatrixResult matrix)
    {
        var lines = new List<string>();
        lines.Add("Family " + matrix.Family + ": " + matrix.Plcs.Count + " PLCs, " + matrix.Objects.Count + " objects, "
            + matrix.IdenticalObjects + " identical on every PLC");
        lines.Add("  " + "PLC".PadRight(28) + "differing".PadLeft(12) + "not exportable".PadLeft(18));
        foreach (var plc in matrix.Plcs)
            lines.Add("  " + plc.PadRight(28) + Value(matrix.DeviationsPerPlc, plc).ToString().PadLeft(12)
                + Value(matrix.UnexportablePerPlc, plc).ToString().PadLeft(18));
        var differing = matrix.Objects.Where(o => o.HasDifferences && !o.Protected)
            .OrderBy(o => o.Ref.Key, StringComparer.OrdinalIgnoreCase).ToList();
        lines.Add("Objects with differences (" + differing.Count + "):");
        foreach (var o in differing)
        {
            var versions = VersionsText(o);
            lines.Add("  " + o.Ref.DisplayName.PadRight(50) + versions
                + (o.Unexportable.Count > 0 && !versions.StartsWith("present on", StringComparison.Ordinal)
                    ? "  | not exportable on " + o.Unexportable.Count + " PLCs" : ""));
            lines.AddRange(o.Notes.Select(n => "      note: " + n));
        }
        var notCompared = matrix.Objects.Where(o => o.Unexportable.Count > 0).ToList();
        if (notCompared.Count > 0)
        {
            var affectedPlcs = matrix.UnexportablePerPlc.Where(kv => kv.Value > 0).Select(kv => kv.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
            var mostPerPlc = affectedPlcs.Count == 0 ? 0 : affectedPlcs.Max(k => Value(matrix.UnexportablePerPlc, k));
            var affected = affectedPlcs.Count == matrix.Plcs.Count ? "every PLC" : affectedPlcs.Count + " of " + matrix.Plcs.Count + " PLCs";
            lines.Add("Objects that could not be compared on " + affected + " (" + notCompared.Count + "), for example: "
                + string.Join(", ", notCompared.Take(6).Select(o => o.Ref.DisplayName)) + (notCompared.Count > 6 ? ", ..." : "")
                + " (up to " + mostPerPlc + " per PLC; all names in the report)");
            lines.Add("  " + NotComparedNote(notCompared.Sum(o => o.Unexportable.Count)));
        }
        var protectedObjects = matrix.Objects.Where(o => o.Protected && o.HasDrift).Select(o => o.Ref.DisplayName).ToList();
        if (protectedObjects.Count > 0)
            lines.Add("Protected objects with per-PLC values (sync never writes these): " + string.Join(", ", protectedObjects));
        return lines;
    }

    private static string VersionsText(ObjectVersions o)
    {
        if (o.Versions.Count == 0)
            return "present on " + o.Unexportable.Count + " PLC" + (o.Unexportable.Count == 1 ? "" : "s") + " but not compiled there (names in the report)"
                + (o.MissingPlcs.Count > 0 ? ", missing on " + o.MissingPlcs.Count : "");
        if (o.MissingPlcs.Count > o.Versions.Sum(v => v.Plcs.Count))
            return "only on " + string.Join(", ", o.Versions.SelectMany(v => v.Plcs)) + ", missing on " + o.MissingPlcs.Count;
        var versions = o.Versions.Select(v => v.Hash == o.MajorityHash
            ? v.Plcs.Count + " PLCs (majority)"
            : string.Join(", ", v.Plcs));
        var text = o.MajorityHash.Length == 0
            ? o.Versions.Count + " versions, no majority: " + string.Join(" | ", versions)
            : string.Join(" | ", versions);
        return text + (o.MissingPlcs.Count > 0 ? " | missing on " + o.MissingPlcs.Count : "");
    }

    private static string NotComparedNote(int count) =>
        "Warning: " + count + " object" + (count == 1 ? " could" : "s could") + " not be compared (not compiled or know-how protected). "
        + "The result is incomplete until they are compiled in TIA Portal.";

    private static void AppendMatrixObject(StringBuilder text, ObjectVersions o, Snapshot snapshot, bool withValues)
    {
        text.AppendLine("### " + o.Ref.DisplayName);
        text.AppendLine();
        var versionRows = o.Versions.Select(v => new[]
        {
            Short(v.Hash) + (v.Hash == o.MajorityHash ? " (majority)" : ""),
            v.Plcs.Count + ": " + string.Join(", ", v.Plcs),
            v.ModifiedEarliest == v.ModifiedLatest ? v.ModifiedEarliest : v.ModifiedEarliest + " .. " + v.ModifiedLatest
        }).ToList();
        if (o.MissingPlcs.Count > 0)
            versionRows.Add(new[] { "(missing)", o.MissingPlcs.Count + ": " + string.Join(", ", o.MissingPlcs), "" });
        if (versionRows.Count > 0) text.AppendLine(Table(new[] { "Version", "PLCs", "Modified" }, versionRows));
        foreach (var pair in o.Unexportable) text.AppendLine("- not exportable on " + pair.Key + ": " + pair.Value);
        foreach (var note in o.Notes) text.AppendLine("- note: " + note);
        if (withValues && (o.Ref.Kind == ObjectKind.Block || o.Ref.Kind == ObjectKind.Type))
        {
            var values = ProtectedValueTable.Build(o.Ref.Name, snapshot, o.Versions.SelectMany(v => v.Plcs).ToList());
            if (values.Columns.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("Values that differ per PLC:");
                text.AppendLine();
                text.AppendLine(Table(new[] { "PLC" }.Concat(values.Columns).ToArray(),
                    values.Plcs.Select(plc => new[] { plc }.Concat(values.Columns.Select(c => values.Cells[plc][c])).ToArray())));
            }
        }
        text.AppendLine();
    }

    private static void AppendSnapshotInfo(StringBuilder text, Snapshot snapshot)
    {
        text.AppendLine("Project: " + snapshot.ProjectPath);
        text.AppendLine("Snapshot: " + snapshot.Dir + " (taken " + snapshot.CreatedUtc + " UTC)");
    }

    private static void AppendSection(StringBuilder text, string title, PlcDiff diff, DiffCategory category, bool withDetails)
    {
        var objects = diff.Objects.Where(o => o.Category == category).ToList();
        text.AppendLine();
        text.AppendLine("## " + title + " (" + objects.Count + ")");
        text.AppendLine();
        if (objects.Count == 0)
        {
            text.AppendLine("(none)");
            return;
        }
        foreach (var o in objects)
        {
            if (!withDetails)
            {
                text.AppendLine("- " + Describe(o) + (o.Protected ? " [protected]" : "") + (o.Message.Length > 0 ? ": " + o.Message : ""));
                continue;
            }
            text.AppendLine("### " + Describe(o));
            text.AppendLine();
            text.AppendLine("Source modified: " + Date(o.SourceModified) + "   Target modified: " + Date(o.TargetModified)
                + (o.TargetGroupPath.Length > 0 ? "   Target group: " + o.TargetGroupPath : ""));
            text.AppendLine();
            AppendDetails(text, o);
            text.AppendLine();
        }
    }

    /// <summary>Protected objects: what differs in their values, and for DBs and UDs the differing values as a table.</summary>
    private static void AppendProtectedSection(StringBuilder text, PlcDiff diff, Snapshot snapshot)
    {
        var objects = diff.Objects.Where(o => o.Category == DiffCategory.Protected
                                              || (o.Protected && (o.Category == DiffCategory.Missing || o.Category == DiffCategory.Extra))).ToList();
        text.AppendLine();
        text.AppendLine("## Protected (sync never writes these) (" + objects.Count + ")");
        text.AppendLine();
        if (objects.Count == 0)
        {
            text.AppendLine("(none)");
            return;
        }
        foreach (var o in objects)
        {
            text.AppendLine("### " + Describe(o));
            text.AppendLine();
            if (o.Category == DiffCategory.Missing) text.AppendLine("Exists only in the source; missing in the target.");
            if (o.Category == DiffCategory.Extra) text.AppendLine("Exists only in the target.");
            AppendDetails(text, o);
            if (o.Category == DiffCategory.Protected && (o.Ref.Kind == ObjectKind.Block || o.Ref.Kind == ObjectKind.Type))
            {
                var values = ProtectedValueTable.Build(o.Ref.Name, snapshot, new[] { diff.SourcePlc, diff.TargetPlc });
                if (values.Columns.Count > 0)
                {
                    text.AppendLine();
                    text.AppendLine("Values that differ between the two PLCs:");
                    text.AppendLine();
                    text.AppendLine(Table(new[] { "PLC" }.Concat(values.Columns).ToArray(),
                        values.Plcs.Select(plc => new[] { plc }.Concat(values.Columns.Select(c => values.Cells[plc][c])).ToArray())));
                }
            }
            text.AppendLine();
        }
    }

    private static void AppendDetails(StringBuilder text, ObjectDiff o)
    {
        if (o.Details.Count == 0)
        {
            text.AppendLine("(no details)");
            return;
        }
        text.AppendLine("~~~");
        foreach (var line in o.Details) text.AppendLine(line);
        if (o.Details.Count >= MaxDetailLines && o.Details[o.Details.Count - 1].EndsWith("more lines)"))
            text.AppendLine("(the list was cut; the full difference is in the exports under state\\snapshots)");
        text.AppendLine("~~~");
    }

    private static string Describe(ObjectDiff o) => o.Ref.DisplayName + " (" + o.Description + ")";

    private static string Date(string modified) => modified.Length > 0 ? modified : "(unknown)";

    private static string Short(string hash) => hash.Length > 8 ? hash.Substring(0, 8) : hash;

    private static int Value(Dictionary<string, int> counter, string key) =>
        counter.TryGetValue(key, out var value) ? value : 0;

    private static DiffCategory ParseCategory(string header) => (DiffCategory)Array.IndexOf(SummaryHeader, header);

    public static string Table(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var text = new StringBuilder();
        text.AppendLine("| " + string.Join(" | ", headers) + " |");
        text.AppendLine("|" + string.Join("|", headers.Select(_ => "---")) + "|");
        foreach (var row in rows)
            text.AppendLine("| " + string.Join(" | ", row.Select(c => (c ?? "").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " "))) + " |");
        return text.ToString().TrimEnd('\r', '\n');
    }
}
