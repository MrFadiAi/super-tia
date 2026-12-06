using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class DifferTests
{
    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    private static Snapshot BuildSnapshot(string root)
    {
        var source = PlcSpec.Create("PLF-01A-PLC", "platform",
            (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
            (ObjectKind.Block, "", "DB_LIJN", "db_b.xml"),
            (ObjectKind.Block, "COMM_LOGGING_CHR", "FC_NEW", "stl_a.xml"),
            (ObjectKind.Block, "", "FC_BROKEN", "stl_a.xml"),
            (ObjectKind.Block, "G1", "FC_SAME", "stl_a.xml"),
            (ObjectKind.Type, "", "UDT_TEST", "udt_b.xml"),
            (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml"));
        var target = PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
            (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
            (ObjectKind.Block, "", "FC_EXTRA", "stl_a.xml"),
            (ObjectKind.Block, "", "FC_SAME", "stl_a.xml"),
            (ObjectKind.Type, "", "UDT_TEST", "udt_a.xml"),
            (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"));
        var path = SnapshotBuilder.Build(root, source, target);
        SnapshotBuilder.SetStatus(path, "PLF-01A-PLC", "FC_BROKEN", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        return Snapshot.Load(path);
    }

    [Fact]
    public void Sorts_every_object_into_a_category()
    {
        using var dir = new TempDir();
        var snapshot = BuildSnapshot(dir.Path);

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        Assert.Equal(8, diff.Objects.Count);
        Assert.Equal(3, diff.CountOf(DiffCategory.Changed));
        Assert.Equal(1, diff.CountOf(DiffCategory.Missing));
        Assert.Equal(1, diff.CountOf(DiffCategory.Extra));
        Assert.Equal(1, diff.CountOf(DiffCategory.Relocated));
        Assert.Equal(1, diff.CountOf(DiffCategory.Unexportable));
        Assert.Equal(1, diff.CountOf(DiffCategory.Protected));
        Assert.Equal(0, diff.CountOf(DiffCategory.Same));
        Assert.True(diff.HasDifferences);

        var moved = diff.Objects.Single(o => o.Category == DiffCategory.Relocated);
        Assert.Equal("FC_SAME", moved.Ref.Name);
        Assert.Equal("G1", moved.Ref.GroupPath);
        Assert.Equal("", moved.TargetGroupPath);
        Assert.Contains("identical content", moved.Details);

        var broken = diff.Objects.Single(o => o.Category == DiffCategory.Unexportable);
        Assert.Equal("source: not compiled (inconsistent)", broken.Message);

        var test = diff.Objects.Single(o => o.Ref.Name == "FC_TEST");
        Assert.Equal(DiffCategory.Changed, test.Category);
        Assert.Equal("FC", test.Description);
        Assert.Contains("  ~ = MOTOR_RUN    was: = MOTOR", test.Details);
    }

    [Fact]
    public void Identical_plcs_report_everything_as_same()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        Assert.Equal(1, diff.CountOf(DiffCategory.Same));
        Assert.False(diff.HasDifferences);
    }

    [Fact]
    public void A_tag_that_only_sits_in_another_table_is_a_note_not_a_difference()
    {
        // The same tags and constants, but TIMER_STOP lives in table ALGEMEEN on the source and in the
        // default table on the target, and the target has no ALGEMEEN table at all.
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_src_default.xml"),
                (ObjectKind.TagTable, "", "ALGEMEEN", "tags_src_algemeen.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_tgt_default.xml"))));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        Assert.False(diff.HasDifferences);
        Assert.Equal(0, diff.CountOf(DiffCategory.Missing));
        Assert.Equal(0, diff.CountOf(DiffCategory.Extra));
        Assert.Equal(0, diff.CountOf(DiffCategory.Changed));
        Assert.Contains(diff.Notes, n => n.Contains("Tag 'TIMER_STOP' is in table 'ALGEMEEN' (source) and 'Default tag table' (target)"));
        Assert.Contains(diff.Notes, n => n.Contains("Tag table 'ALGEMEEN' exists only in the source"));
    }

    [Fact]
    public void A_real_tag_difference_is_reported_once_over_all_tables()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_src_default.xml"),
                (ObjectKind.TagTable, "", "ALGEMEEN", "tags_src_algemeen.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"))));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        Assert.True(diff.HasDifferences);
        var tags = diff.Objects.Single(o => o.Ref.Equals(TagSummary.Ref));
        Assert.Equal(DiffCategory.Changed, tags.Category);
        Assert.Equal(new[]
        {
            "+ tag STOP : Bool %I0.2 (table Default tag table)",
            "~ constant MAX_HOOGTE : value 1915 -> 2000"
        }, tags.Details);
        // The tables themselves are not listed as missing, extra or changed.
        Assert.DoesNotContain(diff.Objects, o => o.Ref.Kind == ObjectKind.TagTable && !o.Ref.Equals(TagSummary.Ref));
    }

    [Fact]
    public void A_tag_whose_only_difference_is_the_writable_flag_is_explained()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_writable_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_writable_b.xml"))));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        var tags = diff.Objects.Single(o => o.Ref.Equals(TagSummary.Ref));
        Assert.Equal(DiffCategory.Changed, tags.Category);
        Assert.Equal(new[] { "~ tag WACHT_OP_GET_DATA_IN_CAMERA_AANWEZIG : writable from outside false -> true" }, tags.Details);
    }

    [Fact]
    public void A_protected_db_is_reported_with_the_values_that_differ()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"))));

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        var db = diff.Objects.Single();
        Assert.Equal(DiffCategory.Protected, db.Category);
        Assert.True(db.Protected);
        Assert.Contains("~ Static:PLATFORM_NUMMER : start value 1 -> 5", db.Details);
        Assert.False(diff.HasDifferences);
    }

    [Fact]
    public void A_protected_object_that_exists_on_one_side_only_is_reported_as_missing_or_extra()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"))));

        var missing = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family()).Objects.Single();
        var extra = Differ.Compare("PLF-02A-PLC", "PLF-01A-PLC", snapshot, Family()).Objects.Single();

        Assert.Equal(DiffCategory.Missing, missing.Category);
        Assert.True(missing.Protected);
        Assert.Equal(DiffCategory.Extra, extra.Category);
        Assert.True(extra.Protected);
    }

    [Fact]
    public void A_name_that_differs_only_in_case_is_a_change_not_a_relocation()
    {
        using var dir = new TempDir();
        SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        // Rename the block on the source side by editing the manifest row, then load the snapshot.
        var manifest = System.IO.Path.Combine(dir.Path, Snapshot.ManifestFileName);
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("PLF-01A-PLC,PLF-01A-PLC,platform,Block,FC,STL,10,,FC_TEST,",
            "PLF-01A-PLC,PLF-01A-PLC,platform,Block,FC,STL,10,,Fc_Test,"));
        var snapshot = Snapshot.Load(dir.Path);

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, Family());

        var fc = diff.Objects.Single(o => o.Ref.Name.Equals("FC_TEST", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(DiffCategory.Changed, fc.Category);
        Assert.Equal("FC_TEST", fc.TargetName);
        Assert.Equal("", fc.TargetGroupPath);
        Assert.Contains("~ Name: Fc_Test -> FC_TEST", fc.Details);
    }

    [Fact]
    public void Excluded_objects_are_ignored()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));
        var family = Family();
        family.Exclude.Add("FC_*");

        var diff = Differ.Compare("PLF-01A-PLC", "PLF-02A-PLC", snapshot, family);

        Assert.Empty(diff.Objects);
    }
}
