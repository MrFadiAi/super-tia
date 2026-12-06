using SuperTia.Merge;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Tests;

public class SnapshotTests
{
    [Fact]
    public void Csv_escapes_and_parses_special_characters()
    {
        var line = Csv.FormatLine(new[] { "a,b", "say \"hi\"", "plain" });

        Assert.Equal("\"a,b\",\"say \"\"hi\"\"\",plain", line);
    }

    [Fact]
    public void Csv_parses_what_it_formats()
    {
        var fields = new[] { "PLF-01A-PLC", "Inconsistent blocks, PLC data types (UDT) cannot be exported.", "", "x" };

        Assert.Equal(fields, Csv.ParseLine(Csv.FormatLine(fields)));
    }

    [Fact]
    public void Write_and_load_round_trip()
    {
        using var dir = new TempDir();
        var snapshotDir = System.IO.Path.Combine(dir.Path, "snap");
        var hash = new string('a', 64);
        var plcs = new[] { new PlcInfo { Plc = "PLF-02A-PLC", Device = "PLF-01A-PLC_1", Family = "platform" } };
        var entries = new[]
        {
            new ManifestEntry
            {
                Plc = "PLF-02A-PLC", Device = "PLF-01A-PLC_1", Family = "platform", Kind = ObjectKind.Block,
                BlockType = "GlobalDB", Language = "DB", Number = 5, Name = "DB_LIJN", Modified = "2026-10-13 13:54:03",
                Status = ExportStatus.Ok, Hash = hash, Bytes = 6619
            },
            new ManifestEntry
            {
                Plc = "PLF-02A-PLC", Family = "platform", Kind = ObjectKind.Block, BlockType = "FC", Language = "STL", Number = 12,
                GroupPath = "A,B", Name = "FC_X", Status = ExportStatus.Failed, Message = "line one\nline two, with comma"
            }
        };

        Snapshot.Write(snapshotDir, @"D:\Proj\X.ap18", plcs, entries);
        File.WriteAllText(System.IO.Path.Combine(snapshotDir, "objects", hash + ".xml"), "<Document />");
        var loaded = Snapshot.Load(snapshotDir);

        Assert.Equal(@"D:\Proj\X.ap18", loaded.ProjectPath);
        Assert.Single(loaded.Plcs);
        Assert.Equal(2, loaded.Entries.Count);
        var db = loaded.Find("PLF-02A-PLC", new ObjectRef(ObjectKind.Block, "", "DB_LIJN"));
        Assert.NotNull(db);
        Assert.Equal(5, db!.Number);
        Assert.Equal("2026-10-13 13:54:03", db.Modified);
        Assert.True(File.Exists(loaded.ObjectPath(db.Hash)));
        var failed = loaded.Find("PLF-02A-PLC", new ObjectRef(ObjectKind.Block, "A,B", "FC_X"));
        Assert.NotNull(failed);
        Assert.Equal(ExportStatus.Failed, failed!.Status);
        Assert.Equal("line one line two, with comma", failed.Message);
        Assert.Empty(loaded.EntriesOf("PLF-99A-PLC"));
    }

    [Fact]
    public void Load_refuses_a_folder_without_snapshot_json()
    {
        using var dir = new TempDir();

        Assert.Throws<FileNotFoundException>(() => Snapshot.Load(dir.Path));
    }
}
