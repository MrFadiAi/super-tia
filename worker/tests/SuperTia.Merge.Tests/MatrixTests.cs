using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class MatrixTests
{
    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    [Fact]
    public void Finds_the_majority_version_and_the_plcs_that_deviate()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF_01A_PLC_CARROUSEL", "carrousel", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));

        var matrix = Matrix.Compute(Family(), snapshot);

        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-03A-PLC" }, matrix.Plcs);
        Assert.Equal(2, matrix.Objects.Count);
        Assert.Equal(0, matrix.IdenticalObjects);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-03A-PLC" }, matrix.DeviationsPerPlc.Keys.OrderBy(k => k).ToArray());

        var fc = matrix.Objects.Single(o => o.Ref.Name == "FC_TEST");
        Assert.True(fc.HasDrift);
        Assert.False(fc.Protected);
        Assert.Equal(2, fc.Versions.Count);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-03A-PLC" }, fc.Versions[0].Plcs);
        Assert.Equal(fc.Versions[0].Hash, fc.MajorityHash);
        Assert.Equal(new[] { "PLF-01A-PLC" }, fc.DeviatingPlcs);

        var db = matrix.Objects.Single(o => o.Ref.Name == "DB_LIJN");
        Assert.True(db.Protected);

        // FC_TEST deviates on 01A; the protected DB_LIJN never counts.
        Assert.Equal(1, matrix.DeviationsPerPlc["PLF-01A-PLC"]);
        Assert.Equal(0, matrix.DeviationsPerPlc["PLF-02A-PLC"]);
    }

    [Fact]
    public void Identical_objects_are_counted()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));

        var matrix = Matrix.Compute(Family(), snapshot);

        Assert.Equal(1, matrix.IdenticalObjects);
        var o = Assert.Single(matrix.Objects);
        Assert.False(o.HasDrift);
        Assert.Single(o.Versions);
    }

    [Fact]
    public void An_object_that_only_one_plc_has_is_drift()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_NEW", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));

        var matrix = Matrix.Compute(Family(), snapshot);

        var fcNew = matrix.Objects.Single(o => o.Ref.Name == "FC_NEW");
        Assert.True(fcNew.HasDrift);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-03A-PLC" }, fcNew.MissingPlcs);
        Assert.Equal(new[] { "PLF-01A-PLC" }, fcNew.DeviatingPlcs);
        Assert.Equal(1, matrix.DeviationsPerPlc["PLF-01A-PLC"]);
        Assert.Equal(0, matrix.DeviationsPerPlc["PLF-02A-PLC"]);
        Assert.Equal(1, matrix.IdenticalObjects);
    }

    [Fact]
    public void Tag_tables_are_one_object_compared_over_all_tables()
    {
        // PLC 01A keeps TIMER_STOP in table ALGEMEEN, the others in the default table: same tags, same version.
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_src_default.xml"),
                (ObjectKind.TagTable, "", "ALGEMEEN", "tags_src_algemeen.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_tgt_default.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_tgt_default.xml"))));

        var matrix = Matrix.Compute(Family(), snapshot);

        var tags = matrix.Objects.Single();
        Assert.Equal(TagSummary.Ref, tags.Ref);
        Assert.False(tags.HasDrift);
        Assert.Equal(1, matrix.IdenticalObjects);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-03A-PLC" }, tags.Versions.Single().Plcs);
        Assert.Equal(new[] { "Tag 'TIMER_STOP' is in table 'Default tag table' on 2 PLCs and in table 'ALGEMEEN' on 1 PLC" }, tags.Notes);
    }

    [Fact]
    public void A_real_tag_difference_shows_in_the_tag_object_and_counts_per_plc()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_src_default.xml"),
                (ObjectKind.TagTable, "", "ALGEMEEN", "tags_src_algemeen.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_tgt_default.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"))));

        var matrix = Matrix.Compute(Family(), snapshot);

        var tags = matrix.Objects.Single();
        Assert.True(tags.HasDrift);
        Assert.Equal(2, tags.Versions.Count);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC" }, tags.Versions[0].Plcs);
        Assert.Equal(new[] { "PLF-03A-PLC" }, tags.DeviatingPlcs);
        Assert.Equal(1, matrix.DeviationsPerPlc["PLF-03A-PLC"]);
        Assert.Equal(0, matrix.DeviationsPerPlc["PLF-02A-PLC"]);
    }

    [Fact]
    public void Protected_objects_do_not_count_as_deviations_and_get_no_bogus_majority()
    {
        // DB_LIJN has a different version on every PLC: no version is a majority and nothing "deviates".
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_c.xml"))));

        var matrix = Matrix.Compute(Family(), snapshot);

        var db = matrix.Objects.Single(o => o.Ref.Name == "DB_LIJN");
        Assert.Equal(3, db.Versions.Count);
        Assert.True(db.Protected);
        Assert.True(db.HasDrift);
        Assert.Equal("", db.MajorityHash);
        Assert.Empty(db.DeviatingPlcs);
        Assert.All(matrix.DeviationsPerPlc.Values, value => Assert.Equal(0, value));
    }

    [Fact]
    public void Not_exported_objects_are_listed_per_plc()
    {
        using var dir = new TempDir();
        var path = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        SnapshotBuilder.SetStatus(path, "PLF-02A-PLC", "FC_TEST", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        var snapshot = Snapshot.Load(path);

        var matrix = Matrix.Compute(Family(), snapshot);

        var o = Assert.Single(matrix.Objects);
        Assert.True(o.HasDrift);
        Assert.Equal("not compiled (inconsistent)", o.Unexportable["PLF-02A-PLC"]);
        Assert.Empty(o.DeviatingPlcs);
        Assert.Equal(1, matrix.UnexportablePerPlc["PLF-02A-PLC"]);
    }
}
