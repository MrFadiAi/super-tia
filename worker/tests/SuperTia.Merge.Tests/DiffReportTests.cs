using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Tests;

public class DiffReportTests
{
    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF" };

    [Fact]
    public void Markdown_has_summary_sections_and_all_detail_lines()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));
        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        var markdown = DiffReport.ToMarkdown(diff, snapshot);

        Assert.Contains("# Super Tia diff: source PLF-01A-PLC, target PLF-02A-PLC", markdown);
        Assert.Contains("| 0 | 1 | 0 | 0 | 0 | 0 | 0 |", markdown);
        Assert.Contains("## Changed (1)", markdown);
        Assert.Contains("### FC_TEST (FC)", markdown);
        Assert.Contains("~ = MOTOR_RUN    was: = MOTOR", markdown);
        Assert.Contains("+ )", markdown);
        Assert.DoesNotContain("```", markdown);
    }

    [Fact]
    public void Console_lines_are_compact()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));
        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        var lines = DiffReport.ToConsoleLines(diff);

        Assert.Equal("Source PLF-01A-PLC -> target PLF-02A-PLC:  same 0, changed 1, missing 0, extra 0, relocated 0, unexportable 0, protected 0", lines[0]);
        Assert.Contains(lines, l => l.Contains("CHANGED") && l.EndsWith("FC_TEST (FC)"));
        Assert.Contains(lines, l => l.EndsWith("+ AN STOP"));
    }

    [Fact]
    public void Matrix_console_names_the_plcs_that_miss_an_object()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_NEW", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));

        var lines = DiffReport.ToConsoleLines(Matrix.Compute(Family(), snapshot));

        var line = lines.Single(l => l.Contains("FC_NEW"));
        Assert.Contains("only on PLF-01A-PLC, missing on 2", line);
    }

    [Fact]
    public void Matrix_markdown_shows_deviations_and_protected_values()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"))));
        var family = Family();
        family.Protected.Add("DB_LIJN");

        var markdown = DiffReport.ToMarkdown(Matrix.Compute(family, snapshot), snapshot);

        Assert.Contains("# Super Tia diff: family platform", markdown);
        Assert.Contains("| PLF-01A-PLC | 0 | 0 |", markdown);
        // DB_LIJN is protected: its per-PLC values are shown, but they do not count as a deviation.
        Assert.Contains("| PLF-02A-PLC | 0 | 0 |", markdown);
        Assert.Contains("## Protected objects with per-PLC values (1, sync never writes these)", markdown);
        Assert.Contains("### DB_LIJN", markdown);
        Assert.Contains("| PLC | PLATFORM_NUMMER | OPTIES.VISCON | OPTIES.ROBOT |", markdown);
    }
}

public class DiffReportFormattingTests
{
    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    private static Snapshot SnapshotWith(TempDir dir) => Snapshot.Load(SnapshotBuilder.Build(dir.Path,
        PlcSpec.Create("PLF-01A-PLC", "platform",
            (ObjectKind.Block, "", "DB_LIJN", "db_b.xml"),
            (ObjectKind.Block, "G1", "FC_ROOT", "stl_b.xml"),
            (ObjectKind.Block, "", "FC_UNEXPORTED", "stl_a.xml")),
        PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
            (ObjectKind.Block, "", "FC_ROOT", "stl_a.xml"),
            (ObjectKind.Block, "", "FC_UNEXPORTED", "stl_a.xml"))));

    private static Snapshot MarkedUnexportable(TempDir dir)
    {
        var path = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FC_A", "stl_a.xml"), (ObjectKind.Block, "", "FC_B", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FC_A", "stl_a.xml"), (ObjectKind.Block, "", "FC_B", "stl_a.xml")));
        SnapshotBuilder.SetStatus(path, "PLF-02A-PLC", "FC_A", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        SnapshotBuilder.SetStatus(path, "PLF-02A-PLC", "FC_B", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        return Snapshot.Load(path);
    }

    [Fact]
    public void Console_lines_separate_every_label_from_the_name()
    {
        using var dir = new TempDir();
        var lines = DiffReport.ToConsoleLines(Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", MarkedUnexportable(dir), Family()));

        Assert.StartsWith("  NOT-EXPORTED 2 objects (target: not compiled (inconsistent))", lines[1]);
        Assert.True(lines[1].Contains("2 objects"), "objects with the same reason are grouped: " + lines[1]);
        Assert.DoesNotContain(lines, l => l.StartsWith("  NOT-EXPORTEDFC"));
    }

    [Fact]
    public void Console_lines_show_protected_values_and_the_root_group()
    {
        using var dir = new TempDir();
        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", SnapshotWith(dir), Family());

        var lines = DiffReport.ToConsoleLines(diff);
        Assert.Contains("  PROTECTED    DB_LIJN (GlobalDB)", lines);
        Assert.Contains("        ~ Static:PLATFORM_NUMMER : start value 1 -> 5", lines);
        var relocated = lines.Single(l => l.Contains("RELOCATED"));
        Assert.Contains("[target group: (root group)]", relocated);
    }

    [Fact]
    public void Markdown_lists_protected_values_in_pairwise_mode()
    {
        using var dir = new TempDir();
        var snapshot = SnapshotWith(dir);
        var markdown = DiffReport.ToMarkdown(Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family()), snapshot);

        Assert.Contains("## Protected (sync never writes these) (1)", markdown);
        Assert.Contains("### DB_LIJN (GlobalDB)", markdown);
        Assert.Contains("~ Static:PLATFORM_NUMMER : start value 1 -> 5", markdown);
        Assert.Contains("| PLC | PLATFORM_NUMMER |", markdown);
    }

    [Fact]
    public void The_legend_does_not_promise_that_extra_objects_disappear()
    {
        Assert.Contains("Extra in target", DiffReport.Legend);
        Assert.DoesNotContain("will disappear from it", DiffReport.Legend);
    }
}
