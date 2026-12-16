using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// A PLC engineer who clicks and never types, with a fake TIA Portal.
/// Part 2: what will change, the copy, and the undo.
/// </summary>
public partial class WindowFlowTests
{
    private const string Heartbeat = "FC_HEARTBEAT_LOGGING_CHR";
    private const string PlanId = "20261126-100001";

    // ---- what will change ----------------------------------------------------------------------------

    [Fact]
    public void The_review_shows_the_objects_and_the_plcs_that_get_them_and_leaves_plcs_with_their_own_version_unticked()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);

        Assert.Equal(new[] { Heartbeat, "HOOFDPROGRAMMA", "DB_SETTINGS", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" }, flow.Objects.Select(o => o.Name));
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, flow.TickedTargets.OrderBy(p => p));
        Assert.Equal(2, flow.TargetCount);
        Assert.Equal(flow.Objects.Select(o => o.Name), flow.TickedObjects);
        // FC_MYC differs only on 08A and 08B, which are not ticked: it is in the list, but no ticked PLC gets it.
        var ownVersion = flow.Object("FC_MYC")!;
        Assert.Equal((0, 0), (ownVersion.NewOn, ownVersion.ReplacedOn));

        var rows = flow.TargetRows;
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, rows.Select(r => r.Plc));
        Assert.All(rows.Where(r => r.Plc.Contains("08")), row =>
        {
            Assert.False(row.Ticked);
            Assert.True(row.CanTick);
            Assert.Equal(new[] { "FC_MYC" }, row.OwnVersion);
        });
        Assert.All(rows, row => Assert.Empty(row.Problems));

        // What an object is and where it is new or replaced.
        var newBlock = flow.Object(Heartbeat)!;
        Assert.Equal((2, 0), (newBlock.NewOn, newBlock.ReplacedOn));
        var program = flow.Object("HOOFDPROGRAMMA")!;
        Assert.Equal((0, 2), (program.NewOn, program.ReplacedOn));
        Assert.NotEmpty(program.Changes);
        var settings = flow.Object("DB_SETTINGS")!;
        // What changes besides the values: the layout and members that come and go.
        Assert.Equal(new[] { "~ MemoryLayout: Optimized -> Standard", "+ member Static:OPTIES.ROBOT : Bool := false", "- member Static:NAAM : String" }, settings.Changes);
        Assert.Equal(new[] { "~ Static:PLATFORM_NUMMER : start value 1 -> 5", "~ Static:OPTIES.VISCON : start value false -> true" }, settings.ValueChanges);

        // Nothing is written before he says Copy: the reading was the only connection, and no plan exists.
        Assert.Empty(rig.Engine.Copied);
        Assert.False(Directory.Exists(Path.Combine(rig.StateDir, "plans")));
    }

    [Fact]
    public void Ticking_and_unticking_is_his_decision_on_top_of_what_the_plan_lets()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);

        flow.ToggleTarget("PLF-08A-PLC", true);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC", "PLF-08A-PLC" }, flow.TickedTargets.OrderBy(p => p));
        Assert.Contains(flow.Overview!.Plan.Targets.Single(t => t.Plc == "PLF-08A-PLC").Operations, o => o.Name == "FC_MYC");
        Assert.Equal(3, flow.TargetCount);
        // With 08A ticked its own FC_MYC is replaced: the object now counts for a ticked PLC, and he can leave it out.
        Assert.Equal((0, 1), (flow.Object("FC_MYC")!.NewOn, flow.Object("FC_MYC")!.ReplacedOn));

        flow.ToggleTarget("PLF-08A-PLC", false);
        Assert.Equal((0, 0), (flow.Object("FC_MYC")!.NewOn, flow.Object("FC_MYC")!.ReplacedOn));
        flow.ToggleTarget("PLF-02A-PLC", false);
        Assert.Equal(new[] { "PLF-02B-PLC" }, flow.TickedTargets);

        flow.ToggleObject("DB_SETTINGS", false);
        Assert.DoesNotContain("DB_SETTINGS", flow.TickedObjects);
        Assert.DoesNotContain(flow.Overview!.Plan.Targets.SelectMany(t => t.Operations), o => o.Name == "DB_SETTINGS");
        // The value changes of that DB are gone with it.
        Assert.Equal(new[] { "~ tag START : address %I0.0 -> %I0.1" }, flow.ValueChanges);

        flow.ToggleObject("DB_SETTINGS", true);
        flow.ToggleTarget("PLF-02A-PLC", true);
        flow.ToggleTarget("PLF-08A-PLC", true);
        Assert.Equal(3, flow.TickedTargets.Count);
        Assert.Equal(8, flow.TickedObjects.Count);
        flow.ToggleObject("FC_MYC", false);
        Assert.Equal(7, flow.TickedObjects.Count);
    }

    /// <summary>FC_CALLER uses FB_TIM; both differ between the two PLCs.</summary>
    private static string CallerAndTimer(string root) => SnapshotBuilder.Build(root,
        PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_b.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_b.xml")),
        PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_a.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_a.xml")));

    [Fact]
    public void An_object_that_another_copied_object_needs_cannot_be_left_out()
    {
        using var rig = new Rig(CallerAndTimer);
        var flow = ToReview(rig);
        Assert.True(flow.CanCopy);
        Assert.Equal(new[] { "FB_TIM", "FC_CALLER" }, flow.TickedObjects);

        flow.ToggleObject("FB_TIM", false);

        Assert.Equal("Solve the problems above first.", flow.CopyRefusal);
        Assert.Equal("FC_CALLER uses FB_TIM, which is not copied.", Assert.Single(flow.Overview!.MissingDependencies));
        Assert.False(flow.ConfirmCopy());
        Assert.Empty(rig.Engine.Copied);

        flow.ToggleObject("FC_CALLER", false);

        // Nothing is left to copy; the warning is gone with the object that needed it.
        Assert.Empty(flow.Overview!.MissingDependencies);
        Assert.Equal("Tick at least one object to copy.", flow.CopyRefusal);

        flow.ToggleObject("FB_TIM", true);
        Assert.Equal(new[] { "FB_TIM" }, flow.TickedObjects);
        Assert.True(flow.CanCopy, flow.CopyRefusal);
    }

    [Fact]
    public void Values_that_change_need_a_tick_before_the_copy()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);

        Assert.True(flow.NeedsValueCheck);
        Assert.Equal(3, flow.ValueChanges.Count);
        Assert.Equal("Tick 'I checked the values that will change' first.", flow.CopyRefusal);
        Assert.False(flow.ConfirmCopy());
        Assert.Empty(rig.Engine.Copied);

        flow.SetValueChecked(true);

        Assert.True(flow.CanCopy, flow.CopyRefusal);
        var confirmation = flow.CopyConfirmation();
        Assert.Equal("Copy to 2 PLCs?", confirmation.Title);
        Assert.Equal("Copy to 2 PLCs", confirmation.YesButton);
        Assert.Contains("2 PLCs are not ticked and get nothing: PLF-08A-PLC and PLF-08B-PLC.", confirmation.Text);
    }

    [Fact]
    public void The_project_must_be_saved_in_tia_portal()
    {
        using var rig = new Rig(WithChange, modified: true);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);

        // Known right after the reading; the window has no way to copy into an unsaved project.
        Assert.True(flow.ProjectModified);
        Assert.Equal("The project is not saved in TIA Portal. Save the project in TIA Portal (Ctrl+S), then click 'I saved it, check again'.", flow.CopyRefusal);
        flow.CheckSaved();
        Assert.False(flow.CanCopy);
        Assert.Empty(rig.Engine.Copied);

        // He saved in TIA Portal and says so: one short connection, and the screen stays.
        rig.Engine.Modified = false;
        flow.CheckSaved();

        Assert.Equal(WindowState.Review, flow.State);
        Assert.False(flow.ProjectModified);
        Assert.True(flow.CanCopy, flow.CopyRefusal);
    }

    [Fact]
    public void A_plc_with_a_problem_of_its_own_is_not_ticked_and_the_others_can_go_on()
    {
        using var rig = new Rig(WithChange);
        // On 02B the DB cannot be exported (know-how protected): there would be no backup for it.
        SnapshotBuilder.SetStatus(rig.SnapshotDir, "PLF-02B-PLC", "DB_SETTINGS", ExportStatus.Unsupported, "know-how protected (unsupported)");
        var flow = ToReview(rig);
        flow.SetValueChecked(true);

        Assert.Empty(flow.CommonProblems);
        Assert.Equal(new[] { "PLF-02A-PLC" }, flow.TickedTargets);
        var row = flow.TargetRows.Single(r => r.Plc == "PLF-02B-PLC");
        Assert.False(row.Ticked);
        Assert.False(row.CanTick);
        Assert.Equal(new[] { "DB_SETTINGS" }, row.ProblemObjects);
        Assert.Contains("no backup for it", Assert.Single(row.Problems));

        flow.ToggleTarget("PLF-02B-PLC", true);
        Assert.Equal(new[] { "PLF-02A-PLC" }, flow.TickedTargets);
        Assert.True(flow.CanCopy, flow.CopyRefusal);

        // Leaving the DB out solves it for 02B: then that PLC is ticked by itself. The values that change are
        // other ones now, so his tick that he checked them counts no longer.
        flow.ToggleObject("DB_SETTINGS", false);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, flow.TickedTargets.OrderBy(p => p));
        Assert.Equal("Tick 'I checked the values that will change' first.", flow.CopyRefusal);
        flow.SetValueChecked(true);
        Assert.True(flow.CanCopy, flow.CopyRefusal);
    }

    /// <summary>The project of the tests, and DB_LIJN with another structure on the PLC with the change.</summary>
    private static string WithOtherLijn(string root)
    {
        var cells = new[] { "01A", "02A", "02B", "08A", "08B" };
        var specs = cells.Select(cell => PlcSpec.Create("PLF-" + cell + "-PLC", "platform",
            (ObjectKind.Block, "", "FC_MYC", cell.StartsWith("08") ? "stl_a.xml" : "stl_b.xml"),
            (ObjectKind.Block, "", "HOOFDPROGRAMMA", cell == "01A" ? "stl_b.xml" : "stl_a.xml"),
            (ObjectKind.Block, "", "DB_SETTINGS", cell == "01A" ? "db_b.xml" : "db_a.xml"),
            (ObjectKind.Block, "", "DB_LIJN", cell == "01A" ? "db_b.xml" : "db_a.xml"),
            (ObjectKind.TagTable, "", "Default tag table", cell == "01A" ? "tags_b.xml" : "tags_a.xml"))).ToArray();
        return SnapshotBuilder.Build(root, specs);
    }

    [Fact]
    public void A_protected_object_that_differs_in_structure_blocks_every_plc_and_leaving_objects_out_does_not_help()
    {
        using var rig = new Rig(WithOtherLijn);
        var flow = ToReview(rig);

        Assert.Equal("Solve the problems above first.", flow.CopyRefusal);
        var problem = Assert.Single(flow.CommonProblems);
        Assert.Contains("'DB_LIJN' is protected and differs in structure", problem);
        Assert.Equal(new[] { "DB_LIJN" }, flow.ProtectedNames);
        Assert.All(flow.TargetRows, row =>
        {
            Assert.False(row.Ticked);
            Assert.False(row.CanTick);
            Assert.True(row.CommonProblem);
            Assert.Empty(row.Problems);
        });

        // It is not solved by leaving an object out: as long as a PLC gets anything, the problem is the protected DB itself.
        flow.ToggleObject("DB_SETTINGS", false);

        Assert.Single(flow.CommonProblems);
        Assert.Equal("Solve the problems above first.", flow.CopyRefusal);
    }

    [Fact]
    public void When_the_plc_with_the_change_is_behind_another_plc_the_window_says_so_and_can_switch()
    {
        // Two PLCs with two versions of FC_MYC and of HOOFDPROGRAMMA; 01A has the newer HOOFDPROGRAMMA.
        using var rig = new Rig(root => WindowRulesTests.Project(root, withCell8: false, withHeartbeat: false, "01A", "02A"));
        SnapshotBuilder.SetContent(rig.SnapshotDir, "PLF-02A-PLC", "FC_MYC", Fixtures.File("scl_a.xml"));
        SnapshotBuilder.SetContent(rig.SnapshotDir, "PLF-01A-PLC", "HOOFDPROGRAMMA", Fixtures.File("stl_b.xml"));
        SnapshotBuilder.SetModified(rig.SnapshotDir, "PLF-01A-PLC", "HOOFDPROGRAMMA", "2026-11-25 14:30:15");
        SnapshotBuilder.SetModified(rig.SnapshotDir, "PLF-02A-PLC", "HOOFDPROGRAMMA", "2026-11-02 09:00:00");
        var flow = ToReview(rig, "PLF-02A-PLC");

        // 01A has the newer HOOFDPROGRAMMA, so it is not ticked.
        Assert.Equal("PLF-01A-PLC has a later version of HOOFDPROGRAMMA (25-11-2026 14:30) than PLF-02A-PLC, the PLC with the change."
            + " Copying now replaces it with the older version of PLF-02A-PLC. Did you mean to copy from PLF-01A-PLC?", flow.BehindText);
        Assert.Equal("PLF-01A-PLC", flow.SwitchPlc);
        Assert.Empty(flow.TickedTargets);

        flow.SwitchSource();

        Assert.Equal("PLF-01A-PLC", flow.Source!.Plc);
        Assert.Equal(WindowState.Review, flow.State);
        Assert.Equal("", flow.BehindText);
        Assert.Equal(new[] { "PLF-02A-PLC" }, flow.TickedTargets);
    }

    [Fact]
    public void Always_keep_puts_an_object_on_the_protected_list_and_out_of_the_copy()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "tiamerge.json");
        Config().Save(file);
        using var rig = new Rig(TiaMergeConfig.Load(file), WithChange);
        // DB_SETTINGS of the PLC with the change differs only in values (db_c against db_a), so protecting it is allowed.
        SnapshotBuilder.SetContent(rig.SnapshotDir, "PLF-01A-PLC", "DB_SETTINGS", Fixtures.File("db_c.xml"));
        var flow = ToReview(rig);

        flow.AlwaysKeep("DB_SETTINGS");

        Assert.Equal("", flow.Error);
        Assert.DoesNotContain(flow.Objects, o => o.Name == "DB_SETTINGS");
        Assert.Equal(new[] { "DB_SETTINGS" }, flow.ProtectedNames);
        // It is in the settings file for good, and so it is for the command line too.
        Assert.Equal(new[] { "DB_LIJN", "DB_SETTINGS" }, TiaMergeConfig.Load(file).GetFamily("platform")!.Protected);
        Assert.EndsWith("Never touched: DB_LIJN, DB_SETTINGS.", flow.SettingsText);

        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);
        Assert.Equal(new[] { "DB_LIJN", "DB_SETTINGS" }, rig.Engine.ProtectedHeard.Single());
        Assert.DoesNotContain(rig.Engine.Copied.Single().Targets.SelectMany(t => t.Operations), o => o.Name == "DB_SETTINGS");
    }

    /// <summary>
    /// The project after a first part of a roll-out: 01A, 02A and 02B have the heartbeat; 03A to 04B and the PLCs
    /// of cell 8 still have the old version.
    /// </summary>
    private static string Staged(string root)
    {
        var specs = new List<PlcSpec>();
        foreach (var cell in new[] { "01A", "02A", "02B", "03A", "03B", "04A", "04B", "08A", "08B" })
        {
            var hasIt = cell == "01A" || cell == "02A" || cell == "02B";
            var spec = PlcSpec.Create("PLF-" + cell + "-PLC", "platform",
                (ObjectKind.Block, "", "FC_MYC", cell.StartsWith("08") ? "stl_a.xml" : "stl_b.xml"),
                (ObjectKind.Block, "", "HOOFDPROGRAMMA", hasIt ? "stl_b.xml" : "stl_a.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", hasIt ? "db_b.xml" : "db_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", hasIt ? "tags_b.xml" : "tags_a.xml"));
            if (hasIt) spec.Objects.Add((ObjectKind.Block, "COMM_LOGGING_CHR", Heartbeat, "stl_b.xml"));
            specs.Add(spec);
        }
        var built = SnapshotBuilder.Build(root, specs.ToArray());
        foreach (var plc in new[] { "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC" }) SnapshotBuilder.SetNumber(built, plc, Heartbeat, 37);
        return built;
    }

    [Fact]
    public void A_roll_out_in_steps_keeps_its_objects_ticked()
    {
        using var after = new TempDir();
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        // The first part: 02A and 02B get the change. The journals say which version they got.
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);

        // The next day: 02A and 02B have the change too; six other PLCs still have the old version.
        rig.Engine.SnapshotOf = () => Snapshot.Load(Staged(after.Path));
        flow.NewCopy();
        flow.Read();
        flow.Next();

        // The version is on 3 PLCs now, but on two of them because TiaMerge put it there: that is not a version somebody made by hand.
        Assert.Empty(flow.MinorityObjects);
        Assert.Equal("", flow.MinorityText);
        Assert.Equal(new[] { "PLF-03A-PLC", "PLF-03B-PLC", "PLF-04A-PLC", "PLF-04B-PLC" }, flow.TickedTargets.OrderBy(p => p));
        Assert.Equal(new[] { Heartbeat, "HOOFDPROGRAMMA", "DB_SETTINGS", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" }, flow.TickedObjects);
    }

    [Fact]
    public void What_an_older_version_of_tiamerge_imported_is_copied_again_so_that_the_compare_of_tia_portal_shows_it_as_identical()
    {
        using var after = new TempDir();
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        // An older version of TiaMerge wrote everything by an import.
        rig.Engine.ImportedTheOldWay = true;
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);

        // The next day: 02A and 02B have the change too. TIA Portal's compare shows their blocks as different.
        rig.Engine.SnapshotOf = () => Snapshot.Load(Staged(after.Path));
        rig.Engine.ImportedTheOldWay = false;
        flow.NewCopy();
        flow.Read();
        flow.Next();

        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, flow.TargetRows.Where(row => row.Again > 0).Select(row => row.Plc));
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC", "PLF-03A-PLC", "PLF-03B-PLC", "PLF-04A-PLC", "PLF-04B-PLC" }, flow.TickedTargets.OrderBy(p => p));
        // Everything 02A already has is only copied again; the other PLCs get the change itself.
        var again = flow.Overview!.Plan.Targets.Single(t => t.Plc == "PLF-02A-PLC");
        Assert.Equal(new[] { Heartbeat, "HOOFDPROGRAMMA", "DB_SETTINGS" }, again.Operations.Select(o => o.Name));
        Assert.All(again.Operations, op => Assert.True(op.Same));
        Assert.All(again.Operations, op => Assert.Empty(op.Changes));
        Assert.Equal(3, flow.TargetRows.Single(row => row.Plc == "PLF-02A-PLC").Again);
        Assert.All(flow.Overview.Plan.Targets.Single(t => t.Plc == "PLF-03A-PLC").Operations, op => Assert.False(op.Same));
        Assert.Equal("Copy to 6 PLCs?", flow.CopyConfirmation().Title);

        // He checks the values again, as on every review.
        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);
        Assert.Equal(6, rig.Engine.Copied.Last().TargetPlcs.Count);
        Assert.Equal("6 PLCs updated and checked", flow.Summary!.Title);
    }

    [Fact]
    public void The_same_plcs_with_the_same_version_and_no_copy_before_is_a_version_of_a_few_plcs()
    {
        // Nobody copied anything: then the version on 01A, 02A and 02B was made by hand on three PLCs.
        using var rig = new Rig(Staged);
        var flow = ToReview(rig);

        Assert.Equal(new[] { "HOOFDPROGRAMMA", "DB_SETTINGS" }, flow.MinorityObjects);
        Assert.Contains("a version that is on 3 PLCs: PLF-01A-PLC, PLF-02A-PLC and PLF-02B-PLC", flow.MinorityText);
        Assert.Equal(new[] { Heartbeat, "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" }, flow.TickedObjects);
    }

    [Fact]
    public void Read_again_comes_back_to_the_same_plc_with_the_change()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig, "PLF-08A-PLC");

        flow.ReadAgain();

        Assert.Equal(WindowState.Review, flow.State);
        Assert.Equal("PLF-08A-PLC", flow.Source!.Plc);
        Assert.Equal(10, rig.Engine.ProgressCalls);
    }

    // ---- copying -------------------------------------------------------------------------------------

    [Fact]
    public void Copying_writes_the_plan_carries_it_out_and_shows_the_result()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);

        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);

        var plan = Assert.Single(rig.Engine.Copied);
        Assert.Equal(PlanId, plan.PlanId);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, plan.TargetPlcs);
        Assert.Equal(new[] { "DB_LIJN" }, rig.Engine.ProtectedHeard.Single());
        Assert.True(File.Exists(Path.Combine(rig.StateDir, "plans", PlanId + ".json")));
        Assert.Equal(WindowState.Result, flow.State);
        Assert.False(flow.IsBusy);
        Assert.Equal("2 PLCs updated and checked", flow.Summary!.Title);
        Assert.True(File.Exists(flow.LastReportFile));
        Assert.Equal(new[] { "2 PLCs not ticked, they get nothing: PLF-08A-PLC and PLF-08B-PLC", "0 PLCs put back" }, flow.ResultLines());
        Assert.Contains(flow.RunLog, line => line.EndsWith("PLF-02B-PLC: synced"));
        Assert.Equal("", flow.StepLine);
        Assert.Null(flow.Step);
        Assert.True(flow.CanUndoLast);
    }

    [Fact]
    public void When_the_engine_refuses_nothing_is_written_and_the_window_stays_on_the_review()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        rig.Engine.RefuseCopy = new WindowRefusedException(
            new[] { "The project has unsaved changes. Save it in TIA Portal first, so that closing without saving undoes the whole sync." },
            RefusalReason.UnsavedProject);

        Assert.False(flow.ConfirmCopy());

        Assert.Equal(WindowState.Review, flow.State);
        Assert.StartsWith("The project has unsaved changes.", flow.Error);
        Assert.True(flow.ProjectModified);
        Assert.False(flow.CanCopy);
        Assert.Null(flow.Summary);
        Assert.False(flow.CanUndoLast);
        Assert.False(flow.IsBusy);
    }

    [Fact]
    public void A_plan_that_got_stale_is_refused_and_he_is_sent_to_read_again()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        rig.Engine.RefuseCopy = new WindowRefusedException(
            new[] { "The plan is stale, nothing was written.", "    PLF-02A-PLC is not as when the plan was made:" }, RefusalReason.Stale);

        Assert.False(flow.ConfirmCopy());

        Assert.Equal(WindowState.Review, flow.State);
        Assert.EndsWith("Click 'Read again' to read the PLCs as they are now.", flow.Error);
        Assert.Contains("nothing was written", flow.Error);
    }

    [Fact]
    public void A_copy_that_fails_on_the_way_leaves_an_error_and_tells_him_not_to_save()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        rig.Engine.FailOnCopy = new WindowException("The connection to TIA Portal was lost.");

        Assert.False(flow.ConfirmCopy());

        Assert.Equal(WindowState.Start, flow.State);
        Assert.StartsWith("The connection to TIA Portal was lost.", flow.Error);
        Assert.Contains("Do NOT save the project", flow.Error);
        Assert.Null(flow.Summary);
        Assert.False(flow.IsBusy);
        // The journal of the PLC it was working on is on disk: the copy can be undone from the start screen.
        flow.ShowUndo();
        var record = Assert.Single(flow.HistoryOfProject);
        Assert.Equal("sync interrupted on PLF-02A-PLC (1 PLC of 2 PLCs written)", record.State);
    }

    [Fact]
    public void Stop_after_this_plc_leaves_the_other_plcs_untouched_and_says_so()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        Assert.False(flow.StopAsked);
        flow.StopAfterThisPlc();
        Assert.False(flow.StopAsked);
        rig.Engine.DuringCopy = () =>
        {
            flow.StopAfterThisPlc();
            Assert.True(flow.StopAsked);
        };

        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);

        Assert.Equal(1, rig.Engine.StopQuestions);
        var lines = flow.ResultLines();
        var summary = flow.Summary!;
        Assert.Equal("1 PLC updated and checked", summary.Title);
        Assert.True(summary.NotTouched.SequenceEqual(new[] { "PLF-02B-PLC" }), string.Join(",", summary.NotTouched) + " | " + string.Join(" | ", lines));
        Assert.False(summary.HasAlarm);
        Assert.True(lines.Contains("Stopped as you asked. 1 PLC was not touched: PLF-02B-PLC."), string.Join(" | ", lines));
        Assert.False(flow.StopAsked);
    }

    [Fact]
    public void A_plc_that_could_not_take_the_change_is_put_back_and_named()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        rig.Engine.OutcomeOf = target => target.Plc == "PLF-02B-PLC" ? PlcSyncState.RolledBack : PlcSyncState.Succeeded;

        Assert.True(flow.ConfirmCopy());

        Assert.Equal("1 PLC updated and checked", flow.Summary!.Title);
        Assert.False(flow.Summary.HasAlarm);
        Assert.Equal(new[]
        {
            "2 PLCs not ticked, they get nothing: PLF-08A-PLC and PLF-08B-PLC",
            "1 PLC put back",
            "1 PLC could not take the change and was put back as it was: PLF-02B-PLC. Reason: the change does not compile on this PLC (1 compile error): X."
        }, flow.ResultLines());
    }

    // ---- undo ----------------------------------------------------------------------------------------

    [Fact]
    public void Undo_lists_the_copies_of_this_project_and_puts_the_ticked_plcs_back()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy());

        flow.NewCopy();
        Assert.Equal(WindowState.Start, flow.State);
        flow.ShowUndo();

        var record = Assert.Single(flow.HistoryOfProject);
        Assert.Equal("PLF-01A-PLC", record.SourcePlc);
        Assert.Equal("synced at 2026-11-26T10:01:00Z", record.State);
        flow.SelectRecord(record);
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, flow.TickedUndoPlcs.OrderBy(p => p));
        var confirmation = flow.UndoConfirmation();
        Assert.Equal("Undo 2 PLCs?", confirmation.Title);
        flow.ToggleUndoPlc("PLF-02B-PLC", false);
        Assert.Equal("Undo 1 PLC?", flow.UndoConfirmation().Title);

        Assert.True(flow.ConfirmUndo());

        var undo = Assert.Single(rig.Engine.Undone);
        Assert.Equal(PlanId, undo.Plan.PlanId);
        Assert.Equal(new[] { "PLF-02A-PLC" }, undo.Plcs);
        Assert.Equal(WindowState.Result, flow.State);
        Assert.True(flow.LastWasUndo);
        Assert.Equal("1 PLC put back as they were", flow.Summary!.Title);
        Assert.False(flow.CanUndoLast);
    }

    [Fact]
    public void Undo_this_copy_from_the_result_screen_only_ticked_the_plcs_that_were_updated()
    {
        using var rig = new Rig(WithChange);
        var flow = ToReview(rig);
        flow.SetValueChecked(true);
        rig.Engine.OutcomeOf = target => target.Plc == "PLF-02B-PLC" ? PlcSyncState.RolledBack : PlcSyncState.Succeeded;
        Assert.True(flow.ConfirmCopy());

        var confirmation = flow.UndoLastConfirmation();

        Assert.Equal("Undo 1 PLC", confirmation.YesButton);
        Assert.Equal(new[] { "PLF-02A-PLC" }, flow.TickedUndoPlcs);
        Assert.True(flow.UndoLast());
        Assert.Equal(new[] { "PLF-02A-PLC" }, rig.Engine.Undone.Single().Plcs);
        Assert.Equal("1 PLC put back as they were", flow.Summary!.Title);
    }

    [Fact]
    public void There_is_no_earlier_copy_to_undo_in_a_project_without_copies()
    {
        using var rig = new Rig(WithChange);
        rig.Flow.Search();

        rig.Flow.ShowUndo();

        Assert.Equal(WindowState.Undo, rig.Flow.State);
        Assert.Empty(rig.Flow.HistoryOfProject);
        Assert.Equal("There is no earlier copy in this project to undo.", rig.Flow.Notice);
        Assert.False(rig.Flow.CanUndo);
    }

    [Fact]
    public void A_listener_of_the_window_that_throws_cannot_reach_the_engine()
    {
        using var rig = new Rig(WithChange);
        var seen = 0;
        rig.Flow.Changed += () => { seen++; throw new InvalidOperationException("the window is gone"); };

        ToReview(rig);

        Assert.True(seen > 0);
        Assert.Equal(WindowState.Review, rig.Flow.State);
    }

    // ---- reading -------------------------------------------------------------------------------------

    [Fact]
    public void The_plcs_that_are_read_so_far_are_listed_in_order_also_while_the_reading_runs()
    {
        using var rig = new Rig(WithChange);
        rig.Flow.Search();
        // What the window thread reads each time the flow says that something changed while a PLC is being read.
        var seen = new List<string>();
        rig.Flow.Changed += () => { if (rig.Flow.Reading != null) seen.Add(string.Join(",", rig.Flow.ReadingDone)); };

        rig.Flow.Read();

        // Five PLCs: while the first is read nothing is named, while the last is read the four before it are.
        Assert.Equal(5, seen.Count);
        Assert.Equal("", seen[0]);
        Assert.Equal("PLF-01A-PLC,PLF-02A-PLC,PLF-02B-PLC,PLF-08A-PLC", seen[^1]);
        // After the reading the screen that lists them is gone.
        Assert.Empty(rig.Flow.ReadingDone);
    }
}
