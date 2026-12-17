using SuperTia.Merge;
using SuperTia.Merge.Model;
using Xunit;

namespace SuperTia.Merge.Tests;

public class BaselineReuseTests
{
    private static Snapshot Baseline(string projectPath, params ManifestEntry[] rows)
    {
        var dir = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"));
        Snapshot.Write(dir, projectPath, new List<PlcInfo>(), rows.ToList());
        return Snapshot.Load(dir);
    }

    private static ManifestEntry Row(string name = "DB_DATA", string group = "", string modified = "2026-01-12 07:34:17",
        string hash = "abc", string plc = "PLF-01A-PLC", string kind = "Block", string blockType = "GlobalDB",
        string language = "SCL", int number = 20) =>
        new()
        {
            Plc = plc, Kind = Enum.Parse<ObjectKind>(kind), BlockType = blockType, Language = language, Number = number,
            GroupPath = group, Name = name, Modified = modified, Hash = hash, Bytes = 100,
            ContentHash = "c-" + hash, Status = hash.Length == 0 ? ExportStatus.Inconsistent : ExportStatus.Ok
        };

    [Fact]
    public void An_object_with_the_same_identity_and_date_is_taken_from_the_baseline()
    {
        var baseline = Baseline("D:/p.ap18", Row());
        var found = BaselineReuse.Find(baseline, "D:/p.ap18", Row());
        Assert.NotNull(found);
        Assert.Equal("abc", found!.Hash);
        Assert.Equal("c-abc", found.ContentHash);
        Assert.Equal(100, found.Bytes);
        Assert.Equal(ExportStatus.Ok, found.Status);
    }

    [Fact]
    public void A_different_date_is_not_reused()
    {
        var baseline = Baseline("D:/p.ap18", Row());
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(modified: "2026-02-01 00:00:00")));
    }

    [Fact]
    public void An_empty_date_is_never_reused()
    {
        var baseline = Baseline("D:/p.ap18", Row());
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(modified: "")));
        Assert.Null(BaselineReuse.Find(baseline, "T:/q.ap18", Row(modified: "")));
    }

    [Fact]
    public void A_row_without_a_hash_is_never_reused()
    {
        var baseline = Baseline("D:/p.ap18", Row(hash: ""));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row()));
    }

    [Fact]
    public void A_date_less_row_is_never_reused_even_for_an_object_without_a_date()
    {
        var baseline = Baseline("D:/p.ap18", Row(modified: ""));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(modified: "")));
    }

    [Fact]
    public void Objects_are_only_taken_over_from_a_reading_of_this_version()
    {
        var root = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"));
        var snaps = Path.Combine(root, "snapshots");
        Directory.CreateDirectory(snaps);
        // Made by another version, and newer.
        var otherVersion = Path.Combine(snaps, "20260101-000002"); Snapshot.Write(otherVersion, "D:/p.ap18", new List<PlcInfo>(), new List<ManifestEntry> { Row() });
        var infoFile = Path.Combine(otherVersion, Snapshot.InfoFileName);
        File.WriteAllText(infoFile, File.ReadAllText(infoFile).Replace(Tool.Version, "0.0.1"));
        // Another version's snapshot cannot be loaded at all: its logical hashes carry another
        // vocabulary (export metadata is stripped now), so mixing readings would compare fresh
        // exports against pre-strip hashes. Reuse skips it; it is not an earlier reading either.
        Assert.Throws<InvalidDataException>(() => Snapshot.Load(otherVersion));
        Assert.Null(BaselineReuse.NewestSnapshot(root, "D:/p.ap18", Path.Combine(snaps, "20260102-000000")));
        Assert.Empty(BaselineReuse.EarlierSnapshots(snaps, "D:/p.ap18", Path.Combine(snaps, "20260102-000000")));
    }

    [Fact]
    public void The_earlier_readings_of_the_project_come_newest_first_and_leave_out_what_is_not_one_of_them()
    {
        var root = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"));
        var snaps = Path.Combine(root, "snapshots");
        Directory.CreateDirectory(snaps);
        var otherProject = Path.Combine(snaps, "20260103-000000"); Snapshot.Write(otherProject, "D:/q.ap18", new List<PlcInfo>(), new List<ManifestEntry>());
        var newest = Path.Combine(snaps, "20260102-000000"); Snapshot.Write(newest, "D:/p.ap18", new List<PlcInfo>(), new List<ManifestEntry>());
        var oldest = Path.Combine(snaps, "20260101-000000"); Snapshot.Write(oldest, "D:/p.ap18", new List<PlcInfo>(), new List<ManifestEntry>());
        var excluded = Path.Combine(snaps, "20260104-000000"); Snapshot.Write(excluded, "D:/p.ap18", new List<PlcInfo>(), new List<ManifestEntry>());

        var found = BaselineReuse.EarlierSnapshots(snaps, "D:/p.ap18", excluded).Select(s => Path.GetFileName(s.Dir)).ToList();

        Assert.Equal(new[] { "20260102-000000", "20260101-000000" }, found);
    }

    [Fact]
    public void Objects_are_taken_over_from_the_newest_reading_that_has_every_PLC_of_the_new_reading()
    {
        var root = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"));
        var readings = Path.Combine(root, "snapshots");
        Directory.CreateDirectory(readings);
        var single = Reading(root, "20260102-000000", "PLF-03B-PLC");
        var newest = Snapshot.Load(single);
        var wanted = new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-03A-PLC", "PLF-03B-PLC" };
        var exclude = Path.Combine(readings, "20260103-000000");

        // No reading has all four PLCs: the newest reading stays the one.
        Assert.Equal(Path.GetFullPath(single), BaselineReuse.Covering(newest, readings, "D:/p.ap18", exclude, wanted)!.Dir);
        // A reading with all four is the newest one for this reading, although the single one is newer.
        var all = Reading(root, "20260101-120000", "PLF-01A-PLC,PLF-02A-PLC,PLF-03A-PLC,PLF-03B-PLC");
        Assert.Equal(Path.GetFullPath(all), BaselineReuse.Covering(newest, readings, "D:/p.ap18", exclude, wanted)!.Dir);
        // A reading of one PLC that the newest one has: the newest stays. Without a newest reading nothing is looked at.
        Assert.Equal(Path.GetFullPath(single), BaselineReuse.Covering(newest, readings, "D:/p.ap18", exclude, new[] { "PLF-03B-PLC" })!.Dir);
        Assert.Null(BaselineReuse.Covering(null, readings, "D:/p.ap18", exclude, wanted));
    }

    private static string Reading(string root, string name, string plcs)
    {
        var dir = Path.Combine(root, "snapshots", name);
        Snapshot.Write(dir, "D:/p.ap18", plcs.Split(',').Select(plc => new PlcInfo { Plc = plc }).ToList(), new List<ManifestEntry>());
        return dir;
    }

    [Fact]
    public void A_baseline_of_another_project_is_not_reused()
    {
        var baseline = Baseline("D:/p.ap18", Row());
        Assert.Null(BaselineReuse.Find(baseline, "D:/other.ap18", Row()));
    }

    [Fact]
    public void Names_and_groups_match_ignoring_letter_case()
    {
        var baseline = Baseline("D:/p.ap18", Row(name: "db_data", group: "comm"));
        var found = BaselineReuse.Find(baseline, "D:/p.ap18", Row(name: "DB_DATA", group: "COMM"));
        Assert.NotNull(found);
        Assert.Equal("abc", found!.Hash);
    }

    [Fact]
    public void A_different_plc_is_not_reused()
    {
        var baseline = Baseline("D:/p.ap18", Row());
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(plc: "PLF-02A-PLC")));
    }

    [Fact]
    public void Identity_differences_are_not_reused()
    {
        var baseline = Baseline("D:/p.ap18", Row());
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(name: "DB_OTHER")));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(group: "COMM_LOGGING")));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(number: 21)));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(kind: "Type")));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(blockType: "FB")));
        Assert.Null(BaselineReuse.Find(baseline, "D:/p.ap18", Row(language: "STL")));
    }

    [Fact]
    public void The_newest_snapshot_of_the_same_project_is_the_baseline()
    {
        var root = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"));
        var snaps = Path.Combine(root, "snapshots");
        Directory.CreateDirectory(snaps);
        var a = Path.Combine(snaps, "20260101-000000"); Snapshot.Write(a, "D:/p.ap18", new List<PlcInfo>(),
            new List<ManifestEntry>());
        var b = Path.Combine(snaps, "20260102-000000"); Snapshot.Write(b, "D:/p.ap18", new List<PlcInfo>(),
            new List<ManifestEntry>());
        var c = Path.Combine(snaps, "20260103-000000"); Snapshot.Write(c, "D:/q.ap18", new List<PlcInfo>(),
            new List<ManifestEntry>());
        var found = BaselineReuse.NewestSnapshot(root, "D:/p.ap18", Path.Combine(snaps, "20260104-000000"));
        Assert.NotNull(found);
        Assert.Equal(b, found!.Dir);
    }
    [Fact]
        public void Unreadable_and_excluded_folders_are_skipped()
    {
        var root = Path.Combine(Path.GetTempPath(), "TiaMerge", "tests", Guid.NewGuid().ToString("N"));
        var snaps = Path.Combine(root, "snapshots");
        Directory.CreateDirectory(snaps);
        var old = Path.Combine(snaps, "20260101-000000");
        Snapshot.Write(old, "D:/p.ap18", new List<PlcInfo>(), new List<ManifestEntry>());
        var broken = Path.Combine(snaps, "20260102-000000");
        Directory.CreateDirectory(broken); // no snapshot.json -> unreadable
        var excluded = Path.Combine(snaps, "20260103-000000");
        Snapshot.Write(excluded, "D:/p.ap18", new List<PlcInfo>(), new List<ManifestEntry>());
        var found = BaselineReuse.NewestSnapshot(root, "D:/p.ap18", excluded);
        Assert.NotNull(found);
        Assert.Equal(old, found!.Dir);

    }

    [Fact]
    public void A_dated_copy_of_the_same_project_reuses_the_sibling_baseline()
    {
        var baseline = Baseline(@"D:\Projects\Plant 2026-12-16\Plant.ap18", Row());
        var found = BaselineReuse.Find(baseline, @"D:\Projects\Plant 2026-12-17\Plant.ap18", Row());
        Assert.NotNull(found);
        Assert.Equal("abc", found!.Hash);
    }

    [Fact]
    public void A_sister_project_with_the_same_file_name_is_not_reused()
    {
        var baseline = Baseline(@"D:\Projects\HIG\Plant.ap18", Row());
        Assert.Null(BaselineReuse.Find(baseline, @"D:\Elsewhere\BIO\Plant.ap18", Row()));
    }

    [Fact]
    public void SameProject_tells_the_dated_copies_of_one_project_from_sisters()
    {
        Assert.True(BaselineReuse.SameProject(@"D:\Projects\Plant 2026-12-16\Plant.ap18", @"D:\PROJECTS\plant 2026-12-17\PLANT.AP18"));
        Assert.False(BaselineReuse.SameProject(@"D:\Projects\HIG\Plant.ap18", @"D:\Elsewhere\HIG\Plant.ap18"));
        Assert.False(BaselineReuse.SameProject(@"D:\Projects\A\Plant.ap18", @"D:\Projects\A\Other.ap18"));
        Assert.False(BaselineReuse.SameProject(null, "D:/p.ap18"));
        Assert.False(BaselineReuse.SameProject("", "D:/p.ap18"));
    }

    [Fact]
    public void A_fresh_dated_copy_finds_the_newest_sibling_reading_as_its_baseline()
    {
        // The sibling's state folder under the root, the way MergeFolders lays the projects out.
        using var root = new TempDir();
        var snapDir = Path.Combine(root.Path, "Plant-old", "state", "snapshots", "20261217-070000-000");
        Snapshot.Write(snapDir, @"D:\Projects\Plant 2026-12-16\Plant.ap18", new List<PlcInfo>(), new List<ManifestEntry> { Row() });
        var fresh = @"D:\Projects\Plant 2026-12-17\Plant.ap18";
        var ownState = Path.Combine(root.Path, "Plant-fresh", "state");

        var newest = BaselineReuse.NewestSnapshot(ownState, fresh, Path.Combine(ownState, "snapshots", "now"), root.Path);
        Assert.NotNull(newest);
        Assert.Equal(@"D:\Projects\Plant 2026-12-16\Plant.ap18", newest!.ProjectPath);

        // A sister project in another parent folder is not a sibling.
        var sisterState = Path.Combine(root.Path, "Plant-sister", "state");
        var none = BaselineReuse.NewestSnapshot(sisterState, @"D:\Elsewhere\Plant 2026-12-16\Plant.ap18", Path.Combine(sisterState, "snapshots", "now"), root.Path);
        Assert.Null(none);
    }
}
