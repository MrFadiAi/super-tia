using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>Part 5 of the course of the window: the grid with all PLCs of a group next to each other.</summary>
public partial class WindowFlowTests
{
    /// <summary>Two platform PLCs and two carrousel PLCs, each with FC_ONE; in carrousel 02A has another version of it.</summary>
    private static string TwoGroupsOneDifference(string root) => SnapshotBuilder.Build(root,
        PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
        PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
        PlcSpec.Create("PLF_01A_PLC_CARROUSEL", "carrousel", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
        PlcSpec.Create("PLF_02A_PLC_CARROUSEL", "carrousel", (ObjectKind.Block, "", "FC_ONE", "stl_b.xml")));

    private static int RowOf(WindowFlow flow, string name) => flow.GridRows.ToList().FindIndex(r => r.Name == name);

    private static WindowFlow ToGrid(Func<string, string> project)
    {
        using var rig = new Rig(project);
        rig.Flow.Search();
        rig.Flow.Read();
        rig.Flow.ShowGrid();
        return rig.Flow;
    }

    [Fact]
    public void From_the_choice_of_the_PLC_the_grid_shows_the_group_that_is_listed_there()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        Assert.Equal(WindowState.Pick, flow.State);

        flow.ShowGrid();

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.Equal("platform", flow.GridGroup);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, flow.GridColumns.Select(c => c.Plc));
        Assert.Equal(new[] { "01A", "02A", "02B", "08A", "08B" }, flow.GridColumns.Select(c => c.Code));
        // What differs, as the choice of the PLC lists it; the tags as one row.
        Assert.Equal(new[] { "DB_SETTINGS", "FC_HEARTBEAT_LOGGING_CHR", "FC_MYC", "HOOFDPROGRAMMA", TagSummary.Name }, flow.GridRows.Select(r => r.Name));
        Assert.Equal(0, flow.GridHidden);
        // 01A: HOOFDPROGRAMMA, DB_SETTINGS, the new FC and the tags; 08A and 08B: their own FC_MYC.
        Assert.Equal(new[] { 4, 0, 0, 1, 1 }, flow.GridColumns.Select(c => c.Different));
        Assert.Empty(flow.GridDetail);
        Assert.Equal("PLF-01A-PLC", flow.GridChosenPlc);
    }

    [Fact]
    public void The_grid_shows_for_each_PLC_which_version_it_has()
    {
        // The new FC has a change date: that is what makes it the newest change.
        using var dir = new TempDir();
        var snapshot = WithChange(dir.Path);
        SnapshotBuilder.SetModified(snapshot, "PLF-01A-PLC", "FC_HEARTBEAT_LOGGING_CHR", "2026-11-25 14:31:20");
        using var rig = new Rig(AllTheSame);
        rig.Engine.SnapshotOf = () => Snapshot.Load(snapshot);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.ShowGrid();

        var fcMyc = flow.GridRows.Single(r => r.Name == "FC_MYC");
        Assert.Equal("Common Common Common Other1 Other1", string.Join(" ", fcMyc.Cells.Select(c => c.Kind.ToString() + (c.Number > 0 ? c.Number : ""))));
        var heartbeat = flow.GridRows.Single(r => r.Name == "FC_HEARTBEAT_LOGGING_CHR");
        Assert.Equal(GridKind.Newest, heartbeat.Cells[0].Kind);
        Assert.Equal(GridKind.Missing, heartbeat.Cells[1].Kind);
    }

    [Fact]
    public void A_clicked_square_says_what_that_PLC_has_for_the_object()
    {
        var flow = ToGrid(WithChange);

        flow.ClickGridSquare(RowOf(flow, "FC_MYC"), "PLF-08B-PLC");

        Assert.StartsWith("FC_MYC on PLF-08B-PLC: another version (version 1).", flow.GridDetail[0]);
        Assert.Equal("The other 4 PLCs: 3 have the same version; version 1 is on PLF-08A-PLC.", flow.GridDetail[1]);
        Assert.Equal(WindowState.Grid, flow.State);
    }

    [Fact]
    public void The_tick_box_shows_also_the_objects_that_are_the_same_on_every_PLC()
    {
        var flow = ToGrid(AllTheSame);
        Assert.Empty(flow.GridRows);
        // The three blocks, and the tags and constants as one row.
        Assert.Equal(4, flow.GridHidden);

        flow.TickGridAlsoSame(true);

        Assert.Equal(new[] { "DB_SETTINGS", "FC_MYC", "HOOFDPROGRAMMA", TagSummary.Name }, flow.GridRows.Select(r => r.Name));
        Assert.True(flow.GridAlsoSame);
    }

    [Fact]
    public void From_the_start_screen_the_grid_shows_the_first_group_and_Back_goes_to_the_start()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        Assert.False(flow.CanShowGrid);
        flow.Search();
        flow.Read();
        flow.Back();
        Assert.Equal(WindowState.Start, flow.State);
        Assert.True(flow.CanShowGrid);

        flow.ShowGrid();
        Assert.Equal(WindowState.Grid, flow.State);
        flow.Back();

        Assert.Equal(WindowState.Start, flow.State);
    }

    [Fact]
    public void Back_from_the_grid_that_came_from_the_choice_of_the_PLC_goes_back_there()
    {
        var flow = ToGrid(WithChange);

        flow.Back();

        Assert.Equal(WindowState.Pick, flow.State);
    }

    [Fact]
    public void Another_group_is_shown_with_how_many_of_its_PLCs_differ()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroupsOneDifference);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        Assert.Equal("carrousel", flow.GroupName);
        flow.ShowGrid();

        Assert.Equal("carrousel", flow.GridGroup);
        Assert.Equal(new[] { "PLF_01A_PLC_CARROUSEL", "PLF_02A_PLC_CARROUSEL" }, flow.GridColumns.Select(c => c.Plc));
        Assert.Equal(new[] { "01A", "02A" }, flow.GridColumns.Select(c => c.Code));
        Assert.Equal(new[] { ("platform", 0) }, flow.OtherGridGroups);

        flow.ShowGridGroup("platform");

        Assert.Equal("platform", flow.GridGroup);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC" }, flow.GridColumns.Select(c => c.Plc));
        Assert.Empty(flow.GridRows);
        // Two versions, one PLC each: both differ from the other.
        Assert.Equal(new[] { ("carrousel", 2) }, flow.OtherGridGroups);
        Assert.Empty(flow.GridDetail);
    }

    [Fact]
    public void A_column_that_can_be_chosen_makes_that_PLC_the_one_with_the_change_and_goes_back_to_the_choice()
    {
        var flow = ToGrid(WithChange);

        flow.ClickGridColumn("PLF-08B-PLC");

        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Equal("PLF-08B-PLC", flow.Source!.Plc);
        Assert.Equal("", flow.Error);
    }

    [Fact]
    public void From_the_start_screen_a_column_can_be_chosen_too_when_something_differs()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.Back();
        flow.ShowGrid();

        flow.ClickGridColumn("PLF-08A-PLC");

        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Equal("PLF-08A-PLC", flow.Source!.Plc);
    }

    [Fact]
    public void A_column_of_a_PLC_that_is_the_same_as_the_others_keeps_the_grid_and_says_so()
    {
        var flow = ToGrid(WithChange);

        flow.ClickGridColumn("PLF-02A-PLC");

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.Equal("PLF-02A-PLC has exactly the same objects as the other 4 PLCs. There is nothing to copy from it.", flow.Error);
    }

    [Fact]
    public void A_column_of_a_PLC_with_an_object_that_is_not_compiled_keeps_the_grid_and_says_so()
    {
        using var dir = new TempDir();
        var snapshot = WithChange(dir.Path);
        SnapshotBuilder.SetStatus(snapshot, "PLF-08A-PLC", "DB_SETTINGS", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        using var rig = new Rig(AllTheSame);
        rig.Engine.SnapshotOf = () => Snapshot.Load(snapshot);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.ShowGrid();

        flow.ClickGridColumn("PLF-08A-PLC");

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.StartsWith("PLF-08A-PLC has 1 object that is not compiled, so Super Tia can no longer read what changed on it.", flow.Error);
    }

    [Fact]
    public void When_all_PLCs_are_the_same_no_column_can_be_chosen_and_the_grid_says_so()
    {
        using var rig = new Rig(AllTheSame);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        Assert.Equal(WindowState.Start, flow.State);
        flow.ShowGrid();
        Assert.Equal(WindowState.Grid, flow.State);

        flow.ClickGridColumn("PLF-01A-PLC");

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.Equal("All PLCs are the same. There is nothing to copy.", flow.Error);
    }

    [Fact]
    public void Without_a_reading_the_grid_cannot_be_shown()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        flow.Search();

        flow.ShowGrid();

        Assert.Equal(WindowState.Start, flow.State);
        Assert.False(flow.CanShowGrid);
    }

    [Fact]
    public void The_grid_writes_nothing()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.ShowGrid();
        flow.TickGridAlsoSame(true);
        flow.ClickGridSquare(RowOf(flow, "FC_MYC"), "PLF-08B-PLC");
        flow.ShowGridGroup("platform");

        Assert.Empty(rig.Engine.Copied);
        Assert.Empty(rig.Engine.Undone);
        Assert.Equal(WindowState.Grid, flow.State);
    }

    // ---- what a review found -------------------------------------------------------------------------------------------

    /// <summary>A reading on which he clicked: so that a square and a column of the grid can be clicked.</summary>
    private static WindowFlow ToGridOn(string snapshot)
    {
        using var rig = new Rig(AllTheSame);
        rig.Engine.SnapshotOf = () => Snapshot.Load(snapshot);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        if (flow.State == WindowState.Pick) flow.ShowGrid();
        else
        {
            Assert.Equal(WindowState.Start, flow.State);
            flow.ShowGrid();
        }
        Assert.Equal(WindowState.Grid, flow.State);
        return flow;
    }

    [Fact]
    public void A_column_of_a_PLC_whose_only_problem_is_an_object_that_is_not_compiled_says_so()
    {
        using var dir = new TempDir();
        var snapshot = AllTheSame(dir.Path);
        SnapshotBuilder.SetStatus(snapshot, "PLF-02A-PLC", "FC_MYC", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        var flow = ToGridOn(snapshot);
        Assert.Equal(1, flow.GridColumns.Single(c => c.Plc == "PLF-02A-PLC").NotCompiled);
        Assert.Equal(0, flow.GridColumns.Single(c => c.Plc == "PLF-02A-PLC").Different);

        flow.ClickGridColumn("PLF-02A-PLC");

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.Equal("PLF-02A-PLC has 1 object that is not compiled, so Super Tia can no longer read what changed on it."
            + " Compile the PLC — from Super Tia or in TIA Portal — and read the PLCs again; or use it anyway:"
            + " the objects that cannot be read are left out of the copy.", flow.Error);
    }

    [Fact]
    public void Clicking_a_column_when_the_grid_shows_differences_that_TiaMerge_cannot_copy_says_that()
    {
        // Four PLCs have FC_MYC and 02A lacks it: the window finds nothing it can copy (an older rule), but the grid shows it.
        using var dir = new TempDir();
        var snapshot = AllTheSame(dir.Path);
        SnapshotBuilder.Remove(snapshot, "PLF-02A-PLC", "FC_MYC");
        var flow = ToGridOn(snapshot);
        Assert.Equal(GridKind.Missing, flow.GridRows.Single(r => r.Name == "FC_MYC").Cells[1].Kind);

        flow.ClickGridColumn("PLF-02A-PLC");

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.Equal("There is nothing to copy: Super Tia found no difference it can copy."
            + " An object that only some PLCs have is not copied to the PLCs that lack it.", flow.Error);
    }

    [Fact]
    public void Two_rows_with_one_name_are_clicked_apart()
    {
        // FC_X in the root group on 01A and 02A, and FC_X in the group Sub on 01B.
        using var dir = new TempDir();
        var snapshot = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_X", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_X", "stl_b.xml")),
            PlcSpec.Create("PLF-01B-PLC", "platform", (ObjectKind.Block, "Sub", "FC_X", "stl_a.xml")));
        var flow = ToGridOn(snapshot);
        var inRoot = flow.GridRows.ToList().FindIndex(r => r.Ref.GroupPath == "");
        var inSub = flow.GridRows.ToList().FindIndex(r => r.Ref.GroupPath == "Sub");
        Assert.Equal("FC_X", flow.GridRows[inRoot].Name);
        Assert.Equal("FC_X", flow.GridRows[inSub].Name);

        flow.ClickGridSquare(inSub, "PLF-01B-PLC");

        Assert.StartsWith("FC_X on PLF-01B-PLC: another version (version 1)", flow.GridDetail[0]);

        flow.ClickGridSquare(inRoot, "PLF-01A-PLC");

        Assert.StartsWith("FC_X on PLF-01A-PLC: the same version as 1 other PLC", flow.GridDetail[0]);
    }

    [Fact]
    public void Outside_the_grid_the_grid_actions_change_nothing()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        Assert.Equal(WindowState.Pick, flow.State);
        var source = flow.Source;

        flow.ClickGridSquare(0, "PLF-01A-PLC");
        flow.ClickGridColumn("PLF-08B-PLC");
        flow.ShowGridGroup("platform");
        flow.TickGridAlsoSame(true);

        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Empty(flow.GridDetail);
        Assert.False(flow.GridAlsoSame);
        Assert.Same(source, flow.Source);
    }

    [Fact]
    public void A_group_that_is_not_in_the_reading_is_not_shown()
    {
        var flow = ToGrid(WithChange);

        flow.ShowGridGroup("carrousel");

        Assert.Equal(WindowState.Grid, flow.State);
        Assert.Equal("platform", flow.GridGroup);
    }

    [Fact]
    public void Changing_the_group_empties_the_line_under_the_grid()
    {
        using var dir = new TempDir();
        using var rig = new Rig(Groups(dir.Path), TwoGroupsOneDifference);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.ShowGrid();
        flow.ClickGridSquare(RowOf(flow, "FC_ONE"), "PLF_02A_PLC_CARROUSEL");
        Assert.NotEmpty(flow.GridDetail);

        flow.ShowGridGroup("platform");

        Assert.Empty(flow.GridDetail);
    }

    [Fact]
    public void The_reason_of_a_column_that_cannot_be_chosen_goes_away_when_a_square_is_clicked_and_when_the_grid_opens_again()
    {
        using var rig = new Rig(WithChange);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.ShowGrid();
        flow.ClickGridColumn("PLF-02A-PLC");
        Assert.NotEqual("", flow.Error);

        flow.ClickGridSquare(RowOf(flow, "FC_MYC"), "PLF-08B-PLC");
        Assert.Equal("", flow.Error);

        flow.ClickGridColumn("PLF-02A-PLC");
        Assert.NotEqual("", flow.Error);
        flow.Back();
        flow.ShowGrid();

        Assert.Equal("", flow.Error);
        Assert.Empty(flow.GridDetail);
    }

    [Fact]
    public void A_project_without_PLC_groups_gets_the_grid_of_its_one_group()
    {
        using var dir = new TempDir();
        var snapshot = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "", (ObjectKind.Block, "", "FC_ONE", "stl_a.xml")),
            PlcSpec.Create("PLF-01B-PLC", "", (ObjectKind.Block, "", "FC_ONE", "stl_b.xml")));
        using var rig = new Rig(new TiaMergeConfig { ProjectPath = Project, ConfigFilePath = Path.Combine(dir.Path, "tiamerge.json") }, AllTheSame);
        rig.Engine.SnapshotOf = () => Snapshot.Load(snapshot);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.ShowGrid();

        Assert.Equal("", flow.GridGroup);
        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-01B-PLC" }, flow.GridColumns.Select(c => c.Plc));
        Assert.Single(flow.GridRows);
    }

    [Fact]
    public void A_reading_without_PLC_software_does_not_get_a_grid()
    {
        using var dir = new TempDir();
        var snapshot = SnapshotBuilder.Build(Path.Combine(dir.Path, "snap"));
        using var rig = new Rig(AllTheSame);
        rig.Engine.SnapshotOf = () => Snapshot.Load(snapshot);
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        Assert.Equal(WindowState.Start, flow.State);

        Assert.False(flow.CanShowGrid);
        flow.ShowGrid();
        Assert.Equal(WindowState.Start, flow.State);
    }
}
