using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The grid with all PLCs of a group next to each other (design of 1 December 2026, rule 3), made from a reading
/// of five PLCs: PLC-01A, PLC-01B, PLC-02A, PLC-02B and PLC-08A of the group "g".
/// </summary>
public class PlcGridTests
{
    private const string Group = "g";
    private static readonly string[] Cells = { "01A", "01B", "02A", "02B", "08A" };

    /// <summary>The PLCs of the group; Plcs[i] is the PLC of Cells[i].</summary>
    private static readonly string[] Plcs = Cells.Select(cell => "PLC-" + cell).ToArray();

    private static string Plc(string cell) => "PLC-" + cell;

    private static FamilyConfig Family() => new() { Name = Group, PlcNamePattern = "^PLC-", Protected = { "DB_PROT" } };

    /// <summary>
    /// The reading of the test. FC_SAME is the same everywhere; FC_CHANGED is changed on 01A; FC_NEW is only on 01A
    /// and 02A; FC_OLD is an older version that 08A kept; UDT_HALF and UDT_TIE have two versions; DB_PROT is protected
    /// and has a version of its own on every PLC; OB_UNREAD is not compiled on 08A; the tags differ on 08A.
    /// </summary>
    private static string Reading(string temp)
    {
        var root = Path.Combine(temp, "snap");
        Directory.CreateDirectory(root);
        var specs = Plcs.Select(plc => PlcSpec.Create(plc, Group)).ToArray();
        void Add(ObjectKind kind, string name, string fixture, params string[] cells)
        {
            for (var i = 0; i < Plcs.Length; i++)
                if (cells.Contains(Cells[i])) specs[i].Objects.Add((kind, "", name, fixture + ".xml"));
        }
        Add(ObjectKind.Block, "FC_SAME", "stl_a", Cells);
        Add(ObjectKind.Block, "FC_CHANGED", "stl_a", "01B", "02A", "02B", "08A");
        Add(ObjectKind.Block, "FC_CHANGED", "stl_b", "01A");
        Add(ObjectKind.Block, "FC_NEW", "stl_b", "01A", "02A");
        Add(ObjectKind.Block, "FC_OLD", "stl_a", "01A", "01B", "02A", "02B");
        Add(ObjectKind.Block, "FC_OLD", "stl_b", "08A");
        Add(ObjectKind.Type, "UDT_HALF", "udt_a", "01A", "01B", "02A");
        Add(ObjectKind.Type, "UDT_HALF", "udt_b", "02B", "08A");
        Add(ObjectKind.Type, "UDT_TIE", "udt_a", "01A", "01B");
        Add(ObjectKind.Type, "UDT_TIE", "udt_b", "02A", "02B");
        Add(ObjectKind.Block, "OB_UNREAD", "stl_a", Cells);
        Add(ObjectKind.Block, "DB_PROT", "db_a", Cells);
        Add(ObjectKind.TagTable, "Default tag table", "tags_a", "01A", "01B", "02A", "02B");
        Add(ObjectKind.TagTable, "Default tag table", "tags_b", "08A");
        var built = SnapshotBuilder.Build(root, specs);

        // DB_PROT: a version of its own on every PLC (copies of db_a with another start value).
        var copies = Path.Combine(temp, "copies");
        Directory.CreateDirectory(copies);
        for (var i = 0; i < Plcs.Length; i++)
        {
            var copy = SnapshotBuilder.Copy(copies, "db-" + i + ".xml", Fixtures.File("db_a.xml"), text => text.Replace("<StartValue>", "<StartValue>" + (i + 1)));
            SnapshotBuilder.SetContent(built, Plcs[i], "DB_PROT", copy);
        }

        // The dates of the changes. DB_PROT has a date too: the newest of its own versions must not turn blue.
        foreach (var cell in Cells) SnapshotBuilder.SetModified(built, Plc(cell), "DB_PROT", "2026-11-10 09:00:00");
        SnapshotBuilder.SetModified(built, Plc("08A"), "DB_PROT", "2026-11-28 09:00:00");
        foreach (var cell in Cells) SnapshotBuilder.SetModified(built, Plc(cell), "FC_CHANGED", "2026-11-20 10:00:00");
        SnapshotBuilder.SetModified(built, Plc("01A"), "FC_CHANGED", "2026-11-25 14:30:15");
        foreach (var cell in new[] { "01A", "01B", "02A", "02B" }) SnapshotBuilder.SetModified(built, Plc(cell), "FC_OLD", "2026-11-20 10:00:00");
        SnapshotBuilder.SetModified(built, Plc("08A"), "FC_OLD", "2026-11-03 08:59:11");
        foreach (var cell in new[] { "01A", "02A" }) SnapshotBuilder.SetModified(built, Plc(cell), "FC_NEW", "2026-11-24 09:00:00");
        foreach (var cell in new[] { "01A", "01B" }) SnapshotBuilder.SetModified(built, Plc(cell), "UDT_TIE", "2026-11-01 08:00:00");
        foreach (var cell in new[] { "02A", "02B" }) SnapshotBuilder.SetModified(built, Plc(cell), "UDT_TIE", "2026-11-26 08:00:00");
        // OB_UNREAD cannot be read on 08A.
        SnapshotBuilder.SetStatus(built, Plc("08A"), "OB_UNREAD", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        return built;
    }

    private static PlcGrid Grid(string temp) => PlcGrid.Build(Family(), Snapshot.Load(Reading(temp)));

    private static GridCell Cell(PlcGrid grid, string name, string cell) => grid.Row(name)!.Cells[grid.Columns.ToList().IndexOf(grid.Column(Plc(cell))!)];

    private static string Kinds(PlcGrid grid, string name) =>
        string.Join(" ", grid.Row(name)!.Cells.Select(c => c.Kind.ToString() + (c.Number > 0 ? c.Number : "")));

    // ---- the columns --------------------------------------------------------------------------------------------------

    [Fact]
    public void The_columns_are_the_PLCs_of_the_group_in_the_order_of_their_cell_codes()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal(Cells.Select(Plc), grid.Columns.Select(c => c.Plc));
        Assert.Equal(Cells, grid.Columns.Select(c => c.Code));
    }

    [Fact]
    public void Under_a_column_stand_how_many_objects_differ_and_how_many_are_not_compiled_as_the_choice_of_the_PLC_counts_them()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        // 01A: FC_CHANGED, FC_NEW and the tie UDT_TIE; 01B: UDT_TIE; 02A: FC_NEW and UDT_TIE; 02B: UDT_HALF and UDT_TIE;
        // 08A: UDT_HALF, FC_OLD and the tags. DB_PROT is protected and does not count.
        Assert.Equal(new[] { 3, 1, 2, 2, 3 }, grid.Columns.Select(c => c.Different));
        Assert.Equal(new[] { 0, 0, 0, 0, 1 }, grid.Columns.Select(c => c.NotCompiled));
        // The same counts as "Which PLC has the change?" gives for these PLCs.
        var candidates = SourceCandidates.Find(Family(), Snapshot.Load(Reading(dir.Path)));
        Assert.Equal(candidates.Select(c => c.Plc + ":" + c.DifferingObjects + "/" + c.NotCompiled).OrderBy(x => x, StringComparer.Ordinal),
            grid.Columns.Where(c => c.Different > 0).Select(c => c.Plc + ":" + c.Different + "/" + c.NotCompiled).OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void A_cell_code_with_and_without_a_leading_zero_is_one_number_and_a_PLC_without_one_comes_last()
    {
        // Name order would put PLC-10A before PLC-9B; the grid goes by the number in the cell code.
        using var dir = new TempDir();
        var names = new[] { "PLC-10A", "PLC-9B", "PLC-SPECIAL", "PLC-08A" };
        var specs = names.Select(n => PlcSpec.Create(n, Group, (ObjectKind.Block, "", "FC_X", "stl_a.xml"))).ToArray();
        var root = SnapshotBuilder.Build(Path.Combine(dir.Path, "snap"), specs);

        var grid = PlcGrid.Build(Family(), Snapshot.Load(root));

        Assert.Equal(new[] { "PLC-08A", "PLC-9B", "PLC-10A", "PLC-SPECIAL" }, grid.Columns.Select(c => c.Plc));
        Assert.Equal(new[] { "08A", "9B", "10A", "PLC-SPECIAL" }, grid.Columns.Select(c => c.Code));
    }

    [Fact]
    public void A_PLC_of_the_group_that_has_no_objects_is_a_column_of_missing_squares()
    {
        using var dir = new TempDir();
        var specs = new[]
        {
            PlcSpec.Create("PLC-01A", Group, (ObjectKind.Block, "", "FC_X", "stl_a.xml")),
            PlcSpec.Create("PLC-01B", Group)
        };
        var root = SnapshotBuilder.Build(Path.Combine(dir.Path, "snap"), specs);

        var grid = PlcGrid.Build(Family(), Snapshot.Load(root));

        Assert.Equal(2, grid.Columns.Count);
        Assert.Equal("Missing", Cell(grid, "FC_X", "01B").Kind.ToString());
    }

    [Fact]
    public void Without_a_reading_the_grid_is_empty()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(Path.Combine(dir.Path, "snap"));

        var grid = PlcGrid.Build(Family(), Snapshot.Load(root));

        Assert.Empty(grid.Columns);
        Assert.Empty(grid.Rows);
    }

    // ---- the rows -----------------------------------------------------------------------------------------------------

    [Fact]
    public void Only_the_objects_that_differ_are_shown_and_with_the_tick_all_of_them_the_same_ones_below()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal(new[] { "UDT_HALF", "UDT_TIE", "DB_PROT", "FC_CHANGED", "FC_NEW", "FC_OLD", "OB_UNREAD", TagSummary.Name },
            grid.Shown(alsoSame: false).Select(r => r.Name));
        Assert.Equal(1, grid.Hidden);
        Assert.Equal(grid.Rows.Select(r => r.Name), grid.Shown(alsoSame: true).Select(r => r.Name));
        Assert.Equal("FC_SAME", grid.Rows[^1].Name);
        // PLC data types, then blocks, then the tags; by name in each part. The objects that are the same everywhere below all of it.
        Assert.Equal(new[] { "UDT_HALF", "UDT_TIE", "DB_PROT", "FC_CHANGED", "FC_NEW", "FC_OLD", "OB_UNREAD", TagSummary.Name, "FC_SAME" },
            grid.Rows.Select(r => r.Name));
    }

    [Fact]
    public void A_row_says_what_the_object_is_whether_it_is_never_touched_and_whether_every_PLC_has_its_own_version()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal("STL FC 10", grid.Row("FC_CHANGED")!.What);
        Assert.Equal("PLC data type", grid.Row("UDT_HALF")!.What);
        Assert.True(grid.Row("DB_PROT")!.Protected);
        Assert.False(grid.Row("FC_CHANGED")!.Protected);
        Assert.True(grid.Row("DB_PROT")!.OwnVersionOnEveryPlc);
        Assert.False(grid.Row("UDT_TIE")!.OwnVersionOnEveryPlc);
        Assert.Equal(5, grid.Row("DB_PROT")!.Versions.Count);
        Assert.Equal(2, grid.Row("FC_CHANGED")!.Versions.Count);
        Assert.Equal("GlobalDB 5", grid.Row("DB_PROT")!.What);
    }

    // ---- the squares --------------------------------------------------------------------------------------------------

    [Fact]
    public void The_version_of_the_most_PLCs_is_plain_and_another_version_is_orange_with_a_number()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        // Changed on 01A: there the newest change, on the others the version of the most PLCs.
        Assert.Equal("Newest1 Common Common Common Common", Kinds(grid, "FC_CHANGED"));
        // An older version that 08A kept: another version, number 1. The others are plain.
        Assert.Equal("Common Common Common Common Other1", Kinds(grid, "FC_OLD"));
        // Two versions, 3 against 2: the version of 3 PLCs is plain, the other has number 1.
        Assert.Equal("Common Common Common Other1 Other1", Kinds(grid, "UDT_HALF"));
        // The date of the version the PLC has.
        Assert.Equal("2026-11-25 14:30:15", Cell(grid, "FC_CHANGED", "01A").Modified);
        Assert.Equal("2026-11-20 10:00:00", Cell(grid, "FC_CHANGED", "01B").Modified);
        Assert.Equal("2026-11-03 08:59:11", Cell(grid, "FC_OLD", "08A").Modified);
    }

    [Fact]
    public void A_version_on_exactly_half_of_the_group_is_not_the_version_of_the_most_PLCs()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        // UDT_TIE: two against two, 08A has it not. No plain square; the newer version is number 1 and the newest change.
        Assert.Equal("Other2 Other2 Newest1 Newest1 Missing", Kinds(grid, "UDT_TIE"));
        Assert.Equal(new[] { "PLC-02A", "PLC-02B" }, grid.Row("UDT_TIE")!.Versions[0].Plcs);
    }

    [Fact]
    public void A_new_object_that_only_some_PLCs_have_is_the_newest_change_there_and_missing_on_the_others()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal("Newest1 Missing Newest1 Missing Missing", Kinds(grid, "FC_NEW"));
        Assert.Equal("2026-11-24 09:00:00", Cell(grid, "FC_NEW", "02A").Modified);
    }

    [Fact]
    public void An_object_with_a_version_of_its_own_on_every_PLC_gets_numbers_and_no_blue()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        // All versions are on one PLC, so the newest comes first (08A), then the others in the order of the columns.
        Assert.Equal("Other2 Other3 Other4 Other5 Other1", Kinds(grid, "DB_PROT"));
        // The newest of the own versions is on 08A, and it does not turn blue.
        Assert.Equal("2026-11-28 09:00:00", Cell(grid, "DB_PROT", "08A").Modified);
        Assert.All(grid.Row("DB_PROT")!.Versions, v => Assert.False(v.Newest));
    }

    [Fact]
    public void An_object_that_is_not_compiled_on_a_PLC_says_so_and_the_others_stay_plain()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal("Common Common Common Common Unreadable", Kinds(grid, "OB_UNREAD"));
        Assert.Equal("not compiled (inconsistent)", Cell(grid, "OB_UNREAD", "08A").Reason);
    }

    [Fact]
    public void The_tags_are_one_row_without_a_date_and_without_a_newest_change()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal("Common Common Common Common Other1", Kinds(grid, TagSummary.Name));
        Assert.All(grid.Row(TagSummary.Name)!.Cells, cell => Assert.Equal("", cell.Modified));
    }

    [Fact]
    public void An_object_that_is_the_same_everywhere_is_plain_everywhere()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal("Common Common Common Common Common", Kinds(grid, "FC_SAME"));
        Assert.False(grid.Row("FC_SAME")!.Differs);
    }

    // ---- the line under the grid --------------------------------------------------------------------------------------

    private static IReadOnlyList<string> Said(PlcGrid grid, string name, string cell) => grid.Describe(grid.Row(name)!, grid.Column(Plc(cell))!);

    [Fact]
    public void The_line_says_what_a_PLC_has_for_an_object_and_when_it_was_changed()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal(new[]
        {
            "FC_CHANGED on PLC-01A: the newest change (version 1), last changed 25-11-2026 14:30.",
            "The other 4 PLCs: 4 have the same version (last changed 20-11-2026 10:00)."
        }, Said(grid, "FC_CHANGED", "01A"));
        Assert.Equal(new[]
        {
            "FC_CHANGED on PLC-01B: the same version as 3 other PLCs, last changed 20-11-2026 10:00.",
            "The other 4 PLCs: 3 have the same version (last changed 20-11-2026 10:00); version 1 is on PLC-01A (last changed 25-11-2026 14:30)."
        }, Said(grid, "FC_CHANGED", "01B"));
        Assert.Equal(new[]
        {
            "FC_OLD on PLC-08A: another version (version 1), last changed 03-11-2026 08:59.",
            "The other 4 PLCs: 4 have the same version (last changed 20-11-2026 10:00)."
        }, Said(grid, "FC_OLD", "08A"));
    }

    [Fact]
    public void The_line_names_the_PLCs_of_a_version_on_a_few_PLCs_and_counts_the_rest()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal(new[]
        {
            "FC_NEW on PLC-01A: the newest change (version 1), last changed 24-11-2026 09:00.",
            "The other 4 PLCs: version 1 is on PLC-02A (last changed 24-11-2026 09:00); 3 do not have it."
        }, Said(grid, "FC_NEW", "01A"));
        Assert.Equal(new[]
        {
            "UDT_HALF on PLC-02B: another version (version 1).",
            "The other 4 PLCs: 3 have the same version; version 1 is on PLC-08A."
        }, Said(grid, "UDT_HALF", "02B"));
        // The same on a PLC that has it not.
        Assert.Equal(new[] { "FC_NEW is not on PLC-08A.", "The other 4 PLCs: 2 have the same version (last changed 24-11-2026 09:00); 2 do not have it." },
            Said(grid, "FC_NEW", "08A"));
    }

    [Fact]
    public void The_line_says_that_an_object_could_not_be_read()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal(new[] { "OB_UNREAD on PLC-08A could not be read: not compiled (inconsistent).", "The other 4 PLCs: 4 have the same version." },
            Said(grid, "OB_UNREAD", "08A"));
        Assert.Equal(new[] { "OB_UNREAD on PLC-01A: the same version as 3 other PLCs.", "The other 4 PLCs: 3 have the same version; 1 could not be read." },
            Said(grid, "OB_UNREAD", "01A"));
    }

    [Fact]
    public void With_many_versions_the_line_does_not_name_them_all()
    {
        using var dir = new TempDir();

        var grid = Grid(dir.Path);

        Assert.Equal(new[] { "DB_PROT on PLC-01A: another version (version 2), last changed 10-11-2026 09:00.", "The other 4 PLCs have 4 other versions, on 1 PLC each." },
            Said(grid, "DB_PROT", "01A"));
        Assert.Equal(new[] { "FC_SAME on PLC-01A: the same version as 4 other PLCs.", "The other 4 PLCs: 4 have the same version." },
            Said(grid, "FC_SAME", "01A"));
    }

    // ---- what a review found ---------------------------------------------------------------------------------------------

    /// <summary>A reading of the given cells with the given objects ("*" is every cell).</summary>
    private static string ReadingOf(string temp, string[] cells, params (ObjectKind Kind, string Name, string Fixture, string Cells)[] lines)
    {
        var root = Path.Combine(temp, "snap");
        Directory.CreateDirectory(root);
        var specs = cells.Select(cell => PlcSpec.Create("PLC-" + cell, Group)).ToArray();
        foreach (var line in lines)
        {
            // "Sub/FC_X" is the block FC_X in the group Sub.
            var slash = line.Name.LastIndexOf('/');
            var inGroup = slash >= 0 ? line.Name.Substring(0, slash) : "";
            var name = slash >= 0 ? line.Name.Substring(slash + 1) : line.Name;
            for (var i = 0; i < cells.Length; i++)
                if (line.Cells == "*" || line.Cells.Split(',').Contains(cells[i])) specs[i].Objects.Add((line.Kind, inGroup, name, line.Fixture + ".xml"));
        }
        return SnapshotBuilder.Build(root, specs);
    }

    private static PlcGrid GridOf(string root) => PlcGrid.Build(Family(), Snapshot.Load(root));

    [Fact]
    public void A_PLC_whose_only_problem_is_an_object_that_is_not_compiled_gets_the_mark_under_its_column()
    {
        using var dir = new TempDir();
        var cells = new[] { "01A", "02A", "03A" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_SAME", "stl_a", "*"),
            (ObjectKind.Block, "FC_A", "stl_a", "01A,02A"), (ObjectKind.Block, "FC_A", "stl_b", "03A"),
            (ObjectKind.Block, "FC_B", "stl_a", "*"));
        SnapshotBuilder.SetStatus(root, "PLC-02A", "FC_B", ExportStatus.Inconsistent, "not compiled (inconsistent)");

        var grid = GridOf(root);

        // 03A differs in FC_A; 02A differs in nothing, but one of its objects cannot be read.
        Assert.Equal(new[] { 0, 0, 1 }, grid.Columns.Select(c => c.Different));
        Assert.Equal(new[] { 0, 1, 0 }, grid.Columns.Select(c => c.NotCompiled));
    }

    [Fact]
    public void Two_objects_with_the_same_name_are_two_rows_and_each_says_what_its_own_PLCs_have()
    {
        // A block in the root group on 01A and 02A, and a block with the same name in a group "Sub" on 01B.
        using var dir = new TempDir();
        var cells = new[] { "01A", "01B", "02A" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_X", "stl_b", "01A,02A"), (ObjectKind.Block, "Sub/FC_X", "stl_a", "01B"));

        var grid = GridOf(root);

        Assert.Equal(new[] { "FC_X", "FC_X" }, grid.Shown(alsoSame: false).Select(r => r.Name));
        var inRoot = grid.Rows.Single(r => r.Ref.GroupPath == "");
        var inSub = grid.Rows.Single(r => r.Ref.GroupPath == "Sub");
        Assert.StartsWith("FC_X on PLC-01B: another version (version 1)", grid.Describe(inSub, grid.Column("PLC-01B")!)[0]);
        Assert.StartsWith("FC_X on PLC-01A: the same version as 1 other PLC", grid.Describe(inRoot, grid.Column("PLC-01A")!)[0]);
    }

    [Fact]
    public void The_line_under_the_grid_names_at_most_three_PLCs_and_counts_the_rest()
    {
        using var dir = new TempDir();
        var cells = new[] { "01A", "01B", "02A", "02B", "03A", "03B", "04A", "04B", "05A", "05B", "06A" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_WIDE", "stl_a", "01A,01B,02A,02B,03A,03B"),
            (ObjectKind.Block, "FC_WIDE", "scl_a", "04A"),
            (ObjectKind.Block, "FC_WIDE", "stl_b", "04B,05A,05B,06A"));
        var grid = GridOf(root);

        // Clicked: the version on 04A alone. The version of the most PLCs is on 6, version 1 on 4 PLCs.
        var said = grid.Describe(grid.Row("FC_WIDE")!, grid.Column("PLC-04A")!);

        Assert.Equal("The other 10 PLCs: 6 have the same version; version 1 is on PLC-04B, PLC-05A, PLC-05B and 1 more.", said[1]);
    }

    [Fact]
    public void In_a_group_of_two_PLCs_the_line_says_which_PLC_it_means()
    {
        using var dir = new TempDir();
        var cells = new[] { "01A", "02A" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_A", "stl_b", "01A"), (ObjectKind.Block, "FC_A", "stl_a", "02A"),
            (ObjectKind.Block, "FC_NEW", "stl_a", "01A"),
            (ObjectKind.Block, "FC_SAME", "stl_a", "*"),
            (ObjectKind.Block, "OB_UNREAD", "stl_a", "*"));
        foreach (var cell in cells) SnapshotBuilder.SetModified(root, "PLC-" + cell, "FC_A", "2026-11-20 10:00:00");
        SnapshotBuilder.SetStatus(root, "PLC-02A", "OB_UNREAD", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        var grid = GridOf(root);
        var gridColumn = grid.Column("PLC-01A")!;

        Assert.Equal("The other PLC, PLC-02A, has version 2 (last changed 20-11-2026 10:00).", grid.Describe(grid.Row("FC_A")!, gridColumn)[1]);
        Assert.Equal("The other PLC, PLC-02A, has the same version.", grid.Describe(grid.Row("FC_SAME")!, gridColumn)[1]);
        Assert.Equal("The other PLC, PLC-02A, does not have it.", grid.Describe(grid.Row("FC_NEW")!, gridColumn)[1]);
        Assert.Equal("The other PLC, PLC-02A, could not be read.", grid.Describe(grid.Row("OB_UNREAD")!, gridColumn)[1]);
    }

    [Fact]
    public void A_reason_that_ends_in_a_period_does_not_get_a_second_one()
    {
        // The tags of 08A could not be exported: the reason of the reading ends in a period.
        using var dir = new TempDir();
        var root = Reading(dir.Path);
        SnapshotBuilder.SetStatus(root, Plc("08A"), "Default tag table", ExportStatus.Failed, "The export failed.");

        var grid = GridOf(root);
        var tagsRow = grid.Row(TagSummary.Name)!;
        var said = grid.Describe(tagsRow, grid.Column(Plc("08A"))!);

        Assert.Equal("Unreadable", Cell(grid, TagSummary.Name, "08A").Kind.ToString());
        Assert.Equal("Tags and constants (all tag tables) on PLC-08A could not be read: Default tag table (The export failed).", said[0]);
    }

    [Fact]
    public void Nothing_is_the_newest_change_when_a_version_has_no_date()
    {
        // Three PLCs without a date and one with an older version: the date of the three is not known, so which
        // change is the newest is not known either.
        using var dir = new TempDir();
        var cells = new[] { "01A", "01B", "02A", "02B" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Type, "UDT_U", "udt_a", "01A,01B,02A"), (ObjectKind.Type, "UDT_U", "udt_b", "02B"));
        SnapshotBuilder.SetModified(root, "PLC-02B", "UDT_U", "2025-03-15 08:59:00");

        var grid = GridOf(root);

        Assert.Equal("Common Common Common Other1", string.Join(" ", grid.Row("UDT_U")!.Cells.Select(c => c.Kind.ToString() + (c.Number > 0 ? c.Number : ""))));
        Assert.StartsWith("UDT_U on PLC-02B: another version (version 1), last changed 15-03-2025 08:59.", grid.Describe(grid.Row("UDT_U")!, grid.Column("PLC-02B")!)[0]);
    }

    [Fact]
    public void A_row_with_a_PLC_that_has_nothing_at_all_differs_and_is_shown()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(Path.Combine(dir.Path, "snap"),
            PlcSpec.Create("PLC-01A", Group, (ObjectKind.Block, "", "FC_X", "stl_a.xml")),
            PlcSpec.Create("PLC-01B", Group));

        var grid = GridOf(root);

        Assert.True(grid.Row("FC_X")!.Differs);
        Assert.Single(grid.Shown(alsoSame: false));
        Assert.Equal(0, grid.Hidden);
    }

    [Fact]
    public void A_version_on_exactly_half_of_six_PLCs_is_not_the_version_of_the_most_PLCs()
    {
        using var dir = new TempDir();
        var cells = new[] { "01A", "01B", "02A", "02B", "03A", "03B" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_TIE", "stl_a", "01A,01B,02A"), (ObjectKind.Block, "FC_TIE", "stl_b", "02B,03A,03B"),
            (ObjectKind.Block, "FC_MOST", "stl_a", "01A,01B,02A,02B"), (ObjectKind.Block, "FC_MOST", "stl_b", "03A,03B"));
        var grid = GridOf(root);

        // Three against three: no plain square. Four against two: plain on the four.
        Assert.Equal("Other1 Other1 Other1 Other2 Other2 Other2", Kinds(grid, "FC_TIE"));
        Assert.Equal("Common Common Common Common Other1 Other1", Kinds(grid, "FC_MOST"));
    }

    [Fact]
    public void The_same_newest_date_on_two_versions_gives_no_newest_change()
    {
        using var dir = new TempDir();
        var cells = new[] { "01A", "01B", "02A", "02B" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_TIE", "stl_a", "01A,01B"), (ObjectKind.Block, "FC_TIE", "stl_b", "02A,02B"));
        foreach (var cell in cells) SnapshotBuilder.SetModified(root, "PLC-" + cell, "FC_TIE", "2026-11-20 10:00:00");

        var grid = GridOf(root);

        Assert.Equal("Other1 Other1 Other2 Other2", Kinds(grid, "FC_TIE"));
        Assert.All(grid.Row("FC_TIE")!.Versions, v => Assert.False(v.Newest));
    }

    [Fact]
    public void An_object_that_only_two_PLCs_have_is_not_own_version_on_every_PLC_and_its_newer_version_is_blue()
    {
        // A block that exists on two PLCs of a group, in two versions: the newer one is a change, like anywhere else.
        using var dir = new TempDir();
        var cells = new[] { "01A", "01B", "02A", "02B" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_TWO", "stl_b", "01A"), (ObjectKind.Block, "FC_TWO", "stl_a", "02A"));
        SnapshotBuilder.SetModified(root, "PLC-01A", "FC_TWO", "2026-11-25 12:00:00");
        SnapshotBuilder.SetModified(root, "PLC-02A", "FC_TWO", "2026-11-20 12:00:00");
        var grid = GridOf(root);

        Assert.False(grid.Row("FC_TWO")!.OwnVersionOnEveryPlc);
        Assert.Equal("Newest1 Missing Other2 Missing", Kinds(grid, "FC_TWO"));
        Assert.True(grid.Row("FC_TWO")!.Versions[0].Newest);
        Assert.False(grid.Row("FC_TWO")!.Versions[1].Newest);
    }

    [Fact]
    public void An_object_with_a_version_of_its_own_on_three_PLCs_has_no_newest_change()
    {
        // Two PLCs with a version each is a change; three and more is a version of its own everywhere.
        using var dir = new TempDir();
        var cells = new[] { "01A", "02A", "03A" };
        var root = ReadingOf(dir.Path, cells,
            (ObjectKind.Block, "FC_A", "stl_a", "01A"), (ObjectKind.Block, "FC_A", "stl_b", "02A"), (ObjectKind.Block, "FC_A", "scl_a", "03A"));
        SnapshotBuilder.SetModified(root, "PLC-03A", "FC_A", "2026-11-25 12:00:00");
        var grid = GridOf(root);

        Assert.True(grid.Row("FC_A")!.OwnVersionOnEveryPlc);
        // Number 1 is the dated one, then the columns.
        Assert.Equal("Other2 Other3 Other1", Kinds(grid, "FC_A"));
    }
}
