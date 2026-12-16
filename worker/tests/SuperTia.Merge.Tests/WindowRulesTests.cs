using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The rules of the window, without the window: which PLC has the change, which PLCs are off by default,
/// what the result is called. The user is a PLC engineer who clicks and never types.
/// </summary>
public class WindowRulesTests
{
    private const string PlanId = "20261126-100000";

    internal static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    /// <summary>
    /// Five platform PLCs. 01A has the heartbeat (a new FC, a changed OB1 and DB, other tags); 08A and 08B have
    /// their own version of FC_MYC; the rest is the same everywhere.
    /// </summary>
    internal static string Project(string root, bool withCell8 = true, bool withHeartbeat = true, params string[] cells)
    {
        var specs = new List<PlcSpec>();
        foreach (var cell in cells.Length > 0 ? cells : new[] { "01A", "02A", "02B", "08A", "08B" })
        {
            var objects = new List<(ObjectKind, string, string, string)>
            {
                (ObjectKind.Block, "", "FC_MYC", withCell8 && (cell == "08A" || cell == "08B") ? "stl_a.xml" : "stl_b.xml"),
                (ObjectKind.Block, "", "HOOFDPROGRAMMA", "stl_a.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", "db_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml")
            };
            if (withHeartbeat && cell == "01A")
            {
                objects.Add((ObjectKind.Block, "COMM_LOGGING_CHR", "FC_HEARTBEAT_LOGGING_CHR", "stl_b.xml"));
                objects[1] = (ObjectKind.Block, "", "HOOFDPROGRAMMA", "stl_b.xml");
                objects[2] = (ObjectKind.Block, "", "DB_SETTINGS", "db_b.xml");
                objects[3] = (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml");
            }
            specs.Add(PlcSpec.Create("PLF-" + cell + "-PLC", "platform", objects.ToArray()));
        }
        var built = SnapshotBuilder.Build(root, specs.ToArray());
        // The new FC has its own number; the fixture is the export of FC 10, which FC_MYC has too.
        if (withHeartbeat) SnapshotBuilder.SetNumber(built, "PLF-01A-PLC", "FC_HEARTBEAT_LOGGING_CHR", 37);
        return built;
    }

    [Fact]
    public void The_plcs_that_differ_from_the_others_are_listed_newest_change_first()
    {
        using var dir = new TempDir();
        var root = Project(dir.Path);
        SnapshotBuilder.SetModified(root, "PLF-01A-PLC", "HOOFDPROGRAMMA", "2026-11-25 14:30:15");
        SnapshotBuilder.SetModified(root, "PLF-01A-PLC", "FC_HEARTBEAT_LOGGING_CHR", "2026-11-25 14:31:20");
        SnapshotBuilder.SetModified(root, "PLF-08A-PLC", "FC_MYC", "2026-11-03 08:59:11");
        SnapshotBuilder.SetModified(root, "PLF-08B-PLC", "FC_MYC", "2026-11-03 08:59:08");

        var candidates = SourceCandidates.Find(Family(), Snapshot.Load(root));

        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-08A-PLC", "PLF-08B-PLC" }, candidates.Select(c => c.Plc));
        var first = candidates[0];
        Assert.Equal(4, first.DifferingObjects);
        Assert.Equal(4, first.Others);
        Assert.Equal("2026-11-25 14:31:20", first.LastModified);
        Assert.Equal(new[] { "FC_HEARTBEAT_LOGGING_CHR (only on this PLC)", "HOOFDPROGRAMMA", "DB_SETTINGS", "Tags and constants" }, first.Objects);
        // The preselected PLC is the one with the newest change.
        Assert.Equal("PLF-01A-PLC", SourceCandidates.Newest(candidates)!.Plc);
        Assert.Equal(new[] { "FC_MYC (on 2 PLCs, the others have another version)" }, candidates[1].Objects);
    }

    [Fact]
    public void A_plc_with_objects_that_cannot_be_read_is_not_offered_as_the_plc_with_the_change()
    {
        using var dir = new TempDir();
        var root = Project(dir.Path);
        // 08B has the newest change, but one of its differing blocks is not compiled: nobody can tell what changed.
        SnapshotBuilder.SetContent(root, "PLF-08B-PLC", "FC_MYC", Fixtures.File("scl_b.xml"));
        SnapshotBuilder.SetModified(root, "PLF-08B-PLC", "FC_MYC", "2026-11-26 09:00:00");
        SnapshotBuilder.SetStatus(root, "PLF-08B-PLC", "DB_SETTINGS", ExportStatus.Inconsistent, "not compiled (inconsistent)");

        var candidates = SourceCandidates.Find(Family(), Snapshot.Load(root));

        var notCompiled = candidates.Single(c => c.Plc == "PLF-08B-PLC");
        Assert.True(notCompiled.CannotBeSource);
        Assert.Equal(1, notCompiled.NotCompiled);
        Assert.Equal("PLF-08B-PLC", candidates[0].Plc);
        // The newest change nobody can read is skipped; the PLC with the newest readable change is offered.
        Assert.Equal("PLF-01A-PLC", SourceCandidates.Newest(candidates)!.Plc);
    }

    [Fact]
    public void When_all_plcs_are_the_same_there_is_no_plc_with_a_change()
    {
        using var dir = new TempDir();
        var root = Project(dir.Path, withCell8: false, withHeartbeat: false);

        Assert.Empty(SourceCandidates.Find(Family(), Snapshot.Load(root)));
        Assert.Null(SourceCandidates.Newest(new List<SourceCandidate>()));
    }

    [Fact]
    public void Two_plcs_with_two_versions_are_both_listed_because_there_is_no_majority()
    {
        using var dir = new TempDir();
        var root = Project(dir.Path, withCell8: false, withHeartbeat: false, "01A", "02A");
        SnapshotBuilder.SetContent(root, "PLF-02A-PLC", "FC_MYC", Fixtures.File("scl_a.xml"));

        var candidates = SourceCandidates.Find(Family(), Snapshot.Load(root));

        Assert.Equal(new[] { "PLF-01A-PLC", "PLF-02A-PLC" }, candidates.Select(c => c.Plc));
        Assert.All(candidates, c => Assert.Equal(1, c.DifferingObjects));
        Assert.All(candidates, c => Assert.Equal(1, c.Others));
    }

    [Fact]
    public void A_plc_that_is_already_the_same_is_not_a_target_and_one_with_its_own_version_is_off_by_default()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Project(dir.Path));
        var others = snapshot.Plcs.Where(p => p.Plc != "PLF-01A-PLC").ToList();

        var overview = CopyOverview.Make(snapshot, "PLF-01A-PLC", others, Family(), null, @"D:\Proj\Test.ap18", PlanId, new NoImportHistory());

        // 08A and 08B have their own version of FC_MYC: copying would replace it, so they are not ticked unless the user ticks them.
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, overview.Ready.Select(t => t.Plc));
        Assert.Equal(new[] { "PLF-08A-PLC", "PLF-08B-PLC" }, overview.NeedsDecision.Select(t => t.Plc));
        Assert.Empty(overview.AlreadyTheSame);
        Assert.False(overview.Blocked);
        // Start values and a tag address change, so he must tick that he checked the values.
        Assert.True(overview.NeedsValueCheck);
        Assert.Equal(
            new[] { "~ Static:PLATFORM_NUMMER : start value 1 -> 5", "~ Static:OPTIES.VISCON : start value false -> true", "~ tag START : address %I0.0 -> %I0.1" },
            overview.ValueChanges);
        Assert.Empty(overview.Behind);
        Assert.Equal(1, overview.Ready[0].Operations.Count(o => o.Name == "FC_HEARTBEAT_LOGGING_CHR"));
        Assert.Equal(4, overview.TargetCount);
        Assert.Equal("PLF-01A-PLC", overview.Plan.SourcePlc);
    }

    [Fact]
    public void Values_that_change_need_a_tick_and_problems_block_the_copy()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FC_BROKEN", "stl_a.xml"), (ObjectKind.Block, "", "DB_SETTINGS", "db_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FC_BROKEN", "stl_b.xml"), (ObjectKind.Block, "", "DB_SETTINGS", "db_a.xml")));
        // The block on the PLC with the change is not compiled; the DB differs only in start values.
        SnapshotBuilder.SetStatus(root, "PLF-01A-PLC", "FC_BROKEN", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        var snapshot = Snapshot.Load(root);

        var overview = CopyOverview.Make(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), null, @"D:\Proj\Test.ap18", PlanId, new NoImportHistory());

        Assert.True(overview.Blocked);
        var problem = Assert.Single(overview.Problems);
        Assert.StartsWith("CANNOT COPY YET:", problem);
        Assert.Contains("FC_BROKEN", problem);
        Assert.True(overview.NeedsValueCheck);
        Assert.Equal(new[] { "~ Static:PLATFORM_NUMMER : start value 1 -> 5", "~ Static:OPTIES.VISCON : start value false -> true" }, overview.ValueChanges);
    }

    [Fact]
    public void A_source_that_is_behind_another_plc_is_named()
    {
        using var dir = new TempDir();
        var root = Project(dir.Path);
        SnapshotBuilder.SetModified(root, "PLF-01A-PLC", "HOOFDPROGRAMMA", "2026-11-25 14:30:15");
        SnapshotBuilder.SetModified(root, "PLF-02A-PLC", "HOOFDPROGRAMMA", "2026-11-02 09:00:00");
        var snapshot = Snapshot.Load(root);

        // He picks 02A, which has the older HOOFDPROGRAMMA; 01A has the newer one.
        var overview = CopyOverview.Make(snapshot, "PLF-02A-PLC", new[] { snapshot.Plcs[0] }, Family(), null, @"D:\Proj\Test.ap18", PlanId, new NoImportHistory());

        var behind = Assert.Single(overview.Behind);
        Assert.Equal("PLF-01A-PLC", behind.Plc);
        Assert.Equal(new[] { "HOOFDPROGRAMMA" }, behind.Objects);
        Assert.Equal(new[] { "PLF-01A-PLC" }, overview.NeedsDecision.Select(t => t.Plc));
    }

    [Fact]
    public void An_unticked_object_is_named_when_another_copied_object_needs_it()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_b.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_a.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_a.xml"))));

        // He unticks FB_TIM: FC_CALLER is copied but needs FB_TIM.
        var overview = CopyOverview.Make(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), new[] { "FC_CALLER" }, @"D:\Proj\Test.ap18", PlanId, new NoImportHistory());

        Assert.Equal(new[] { "FC_CALLER" }, overview.Ready[0].Operations.Select(o => o.Name));
        Assert.False(overview.NeedsValueCheck);
        Assert.Equal("FC_CALLER uses FB_TIM, which is not copied. The PLC will not compile; it is put back.", Assert.Single(overview.Notes));
        Assert.Equal(new[] { "FB_TIM" }, overview.LeftOut);
    }

    [Fact]
    public void The_result_is_counted_per_plc_and_named_for_a_person()
    {
        var report = new SyncReport { PlanId = PlanId };
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.Succeeded, Verified = true });
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02B-PLC", State = PlcSyncState.Succeeded, Verified = true });
        report.Plcs.Add(new SyncPlcResult
        {
            Plc = "PLF-03A-PLC", State = PlcSyncState.RolledBack,
            Message = "the change was undone, because the change does not compile on this PLC (1 compile error): X.."
        });

        var summary = CopySummary.Of(report);

        Assert.Equal("2 PLCs updated and checked", summary.Title);
        Assert.Equal(2, summary.Updated);
        Assert.Equal(1, summary.PutBack);
        Assert.Equal("1 PLC could not take the change and was put back as it was: PLF-03A-PLC. Reason: the change does not compile on this PLC (1 compile error): X.",
            Assert.Single(summary.Reasons));
        Assert.False(summary.HasAlarm);
        Assert.Equal("The project is NOT saved yet, and nothing is downloaded to a PLC.", CopySummary.NotSavedLine);
    }

    [Fact]
    public void A_plc_that_is_partly_changed_or_a_lost_connection_is_an_alarm()
    {
        var report = new SyncReport { PlanId = PlanId };
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.Succeeded });
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-03A-PLC", State = PlcSyncState.Stopped, Message = "the connection to TIA Portal was lost while working on PLF-03A-PLC." });

        var summary = CopySummary.Of(report);

        Assert.True(summary.HasAlarm);
        Assert.StartsWith("! The connection to TIA Portal was lost while working on PLF-03A-PLC. 1 PLC is updated; PLF-03A-PLC may be partly changed.", Assert.Single(summary.Alarms));
        Assert.Equal(1, summary.NotDone);

        var undo = CopySummary.OfUndo(new SyncReport
        {
            Plcs = { new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.RolledBack }, new SyncPlcResult { Plc = "PLF-03A-PLC", State = PlcSyncState.RolledBack } }
        });
        Assert.Equal("2 PLCs put back as they were", undo.Title);
        Assert.Equal("1 PLC updated and checked", CopySummary.Of(new SyncReport { Plcs = { new SyncPlcResult { Plc = "A", State = PlcSyncState.Succeeded } } }).Title);
        Assert.Equal("0 PLCs updated and checked", CopySummary.Of(new SyncReport()).Title);
    }

    [Fact]
    public void A_protected_object_that_differs_on_every_plc_is_not_a_difference()
    {
        using var dir = new TempDir();
        var cells = new[] { "01A", "02A", "02B", "08A", "08B" };
        var dbs = new[] { "db_a.xml", "db_b.xml", "db_c.xml" };
        var root = SnapshotBuilder.Build(dir.Path, cells.Select((cell, i) => PlcSpec.Create("PLF-" + cell + "-PLC", "platform",
            (ObjectKind.Block, "", "FC_MYC", "stl_a.xml"),
            (ObjectKind.Block, "", "DB_LIJN", dbs[i % 3]),
            (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"))).ToArray());
        // DB_LIJN is the newest change on 02A; cells 8 have their own FC_MYC.
        SnapshotBuilder.SetModified(root, "PLF-02A-PLC", "DB_LIJN", "2026-11-26 07:58:00");
        SnapshotBuilder.SetModified(root, "PLF-08A-PLC", "FC_MYC", "2026-11-03 08:59:11");
        SnapshotBuilder.SetModified(root, "PLF-08B-PLC", "FC_MYC", "2026-11-03 08:59:08");
        SnapshotBuilder.SetContent(root, "PLF-08A-PLC", "FC_MYC", Fixtures.File("stl_b.xml"));
        SnapshotBuilder.SetContent(root, "PLF-08B-PLC", "FC_MYC", Fixtures.File("stl_b.xml"));

        var candidates = SourceCandidates.Find(Family(), Snapshot.Load(root));

        // Without the rule every PLC would be "different from the others" because of DB_LIJN alone.
        Assert.Equal(new[] { "PLF-08A-PLC", "PLF-08B-PLC" }, candidates.Select(c => c.Plc));
        Assert.Equal("FC_MYC (on 2 PLCs, the others have another version)", Assert.Single(candidates[0].Objects));
        Assert.Equal("PLF-08A-PLC", SourceCandidates.Newest(candidates)!.Plc);
    }

    [Fact]
    public void The_objects_of_the_plan_are_listed_once_with_where_they_are_new_or_replaced()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Project(dir.Path));
        var others = snapshot.Plcs.Where(p => p.Plc != "PLF-01A-PLC").ToList();

        var objects = CopyObjects.Of(PlanBuilder.Build(snapshot, "PLF-01A-PLC", others, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId));

        Assert.Equal(new[] { "FC_HEARTBEAT_LOGGING_CHR", "HOOFDPROGRAMMA", "DB_SETTINGS", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE", "FC_MYC" },
            objects.Select(o => o.Name));
        var created = objects[0];
        Assert.Equal((4, 0), (created.NewOn, created.ReplacedOn));
        Assert.Empty(created.Changes);
        var program = objects[1];
        Assert.Equal((0, 4), (program.NewOn, program.ReplacedOn));
        Assert.NotEmpty(program.Changes);
        var settings = objects[2];
        // A line that is the same on every target counts once.
        Assert.Equal(new[] { "~ Static:PLATFORM_NUMMER : start value 1 -> 5", "~ Static:OPTIES.VISCON : start value false -> true" }, settings.ValueChanges);
        Assert.Equal(new[] { "~ tag START : address %I0.0 -> %I0.1" }, objects[3].ValueChanges);
        // The version of 01A is on one PLC; the version the others have on four.
        Assert.Equal((1, 4), (program.SourceVersionPlcs, program.TargetVersionPlcs));
    }

    [Fact]
    public void A_plc_with_a_problem_is_not_ready_and_a_copied_object_that_needs_an_unticked_one_keeps_the_copy_off()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_b.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_a.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_a.xml")),
            PlcSpec.Create("PLF-02B-PLC", "platform", (ObjectKind.Block, "", "FC_CALLER", "stl_a.xml"), (ObjectKind.Block, "", "FB_TIM", "scl_a.xml")));
        // FB_TIM on 02B cannot be exported (know-how protected): there is no backup for it.
        SnapshotBuilder.SetStatus(root, "PLF-02B-PLC", "FB_TIM", ExportStatus.Unsupported, "know-how protected (unsupported)");
        var snapshot = Snapshot.Load(root);
        var targets = new[] { snapshot.Plcs[1], snapshot.Plcs[2] };

        var all = CopyOverview.Make(snapshot, "PLF-01A-PLC", targets, Family(), null, @"D:\Proj\Test.ap18", PlanId, null);

        Assert.Equal(new[] { "PLF-02A-PLC" }, all.Ready.Select(t => t.Plc));
        var withProblem = Assert.Single(all.WithProblems);
        Assert.Equal("PLF-02B-PLC", withProblem.Plc);
        Assert.True(all.Blocked);

        var partial = CopyOverview.Make(snapshot, "PLF-01A-PLC", targets, Family(), new[] { "FC_CALLER" }, @"D:\Proj\Test.ap18", PlanId, null);

        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, partial.Ready.Select(t => t.Plc));
        // 02B's problem is gone with FB_TIM, but now FC_CALLER needs FB_TIM, which is not copied.
        Assert.DoesNotContain(partial.Problems, p => p.Contains("FB_TIM"));
        Assert.Equal("FC_CALLER uses FB_TIM, which is not copied.", Assert.Single(partial.MissingDependencies));
        Assert.True(partial.Blocked);
    }

    [Fact]
    public void The_overview_names_plcs_with_objects_that_are_not_compiled_and_the_protected_objects_that_differ()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_c.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
                (ObjectKind.Block, "", "FC_BROKEN", "stl_a.xml")));
        // 02A has a block that is not compiled, next to everything it would get.
        SnapshotBuilder.SetStatus(root, "PLF-02A-PLC", "FC_BROKEN", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        var snapshot = Snapshot.Load(root);

        var overview = CopyOverview.Make(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), null, @"D:\Proj\Test.ap18", PlanId, null);

        var notCompiled = Assert.Single(overview.NotCompiled);
        Assert.Equal("PLF-02A-PLC", notCompiled.Plc);
        Assert.Equal(1, notCompiled.Count);
        Assert.Equal(new[] { "DB_LIJN" }, overview.ProtectedNames);
        Assert.False(overview.Blocked);
    }
}
