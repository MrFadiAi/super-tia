using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class ChangeDescriberTests
{
    private static ManifestEntry Entry(Snapshot snapshot, string plc, ObjectRef obj) =>
        snapshot.Find(plc, obj) ?? throw new InvalidOperationException(obj.DisplayName + " not found");

    [Fact]
    public void Describes_an_stl_block_from_the_snapshot_files()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"))));
        var fc = new ObjectRef(ObjectKind.Block, "", "FC_TEST");

        var lines = ChangeDescriber.Describe(Entry(snapshot, "PLF-01A-PLC", fc), Entry(snapshot, "PLF-02A-PLC", fc), snapshot);

        Assert.Contains("  ~ = MOTOR_RUN    was: = MOTOR", lines);
        Assert.Contains("  + AN STOP", lines);
    }

    [Fact]
    public void Describes_an_interface_change_before_the_code_change()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FB_TEST", "scl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FB_TEST", "scl_a.xml"))));
        var fb = new ObjectRef(ObjectKind.Block, "", "FB_TEST");

        var lines = ChangeDescriber.Describe(Entry(snapshot, "PLF-01A-PLC", fb), Entry(snapshot, "PLF-02A-PLC", fb), snapshot);

        Assert.Equal("+ member Temp:RESULT : Int", lines[0]);
        Assert.Contains("+ RESULT := TOTAAL * 2;", lines);
    }

    [Fact]
    public void Describes_a_global_db()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"))));
        var db = new ObjectRef(ObjectKind.Block, "", "DB_LIJN");

        var lines = ChangeDescriber.Describe(Entry(snapshot, "PLF-01A-PLC", db), Entry(snapshot, "PLF-02A-PLC", db), snapshot);

        Assert.Contains("~ Static:PLATFORM_NUMMER : start value 1 -> 5", lines);
    }

    [Fact]
    public void Describes_a_tag_table()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"))));
        var table = new ObjectRef(ObjectKind.TagTable, "", "Default tag table");

        var lines = ChangeDescriber.Describe(Entry(snapshot, "PLF-01A-PLC", table), Entry(snapshot, "PLF-02A-PLC", table), snapshot);

        Assert.Contains("~ tag START : address %I0.0 -> %I0.1", lines);
    }

    [Fact]
    public void A_missing_file_does_not_crash()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Type, "", "UDT_TEST", "udt_a.xml"))));
        var udt = new ObjectRef(ObjectKind.Type, "", "UDT_TEST");
        var ghost = new ManifestEntry
        {
            Plc = "PLF-02A-PLC", Kind = ObjectKind.Type, Name = "UDT_TEST", Status = ExportStatus.Ok, Hash = new string('0', 64)
        };

        var lines = ChangeDescriber.Describe(Entry(snapshot, "PLF-01A-PLC", udt), ghost, snapshot);

        Assert.Single(lines);
        Assert.Contains("not available", lines[0]);
    }
}
