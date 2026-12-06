using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Tests;

/// <summary>
/// The plan store is what the command line and the window share: where plans, reports and backups live, and
/// which earlier syncs can still be undone.
/// </summary>
public class PlanStoreTests
{
    private const string PlanId = "20261126-100000";

    private static PlanStore Store(TempDir dir) => new(Path.Combine(dir.Path, "state"));

    private static SyncPlan Plan(string id = PlanId, params string[] targets)
    {
        var plan = new SyncPlan
        {
            PlanId = id, SourcePlc = "PLF-01A-PLC", ProjectPath = @"D:\Proj\Test.ap18", SnapshotDir = @"D:\Proj\snap",
            SourceFingerprint = new string('a', 64)
        };
        foreach (var target in targets)
            plan.Targets.Add(new PlanTarget { Plc = target, Fingerprint = new string('b', 64) });
        return plan;
    }

    /// <summary>What sync and rollback write into the backup folder of a plan.</summary>
    private static void Journal(PlanStore store, string planId, string plc, string syncedUtc = "2026-11-26T10:01:00Z", string rolledBackUtc = "", string rollbackStartedUtc = "")
    {
        var journal = new BackupJournal
        {
            PlanId = planId, Plc = plc, SyncedUtc = syncedUtc, RolledBackUtc = rolledBackUtc, RollbackStartedUtc = rollbackStartedUtc
        };
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", Applied = true });
        journal.Save(BackupJournal.Folder(store.BackupsDir, planId, plc));
    }

    [Fact]
    public void A_new_plan_id_is_the_time_and_gets_a_serial_number_when_it_is_taken()
    {
        using var dir = new TempDir();
        var store = Store(dir);

        var first = store.NewPlanId();
        Assert.Matches(@"^\d{8}-\d{6}(-\d+)?$", first);

        Directory.CreateDirectory(store.PlansDir);
        File.WriteAllText(store.PlanFilePath(first), "{}");
        var second = store.NewPlanId();
        Assert.NotEqual(first, second);

        Directory.CreateDirectory(Path.Combine(store.BackupsDir, second));
        var third = store.NewPlanId();
        Assert.NotEqual(first, third);
        Assert.NotEqual(second, third);
    }

    [Fact]
    public void Saving_a_plan_writes_its_file_and_its_report_and_optionally_a_copy()
    {
        using var dir = new TempDir();
        var store = Store(dir);

        var files = store.Save(Plan(), null);

        Assert.Equal(store.PlanFilePath(PlanId), files.PlanFile);
        Assert.Equal("", files.CopyFile);
        Assert.True(File.Exists(files.PlanFile));
        Assert.Equal(Path.Combine(store.ReportsDir, "plan-" + PlanId + ".md"), files.ReportFile);
        Assert.StartsWith("# Super Tia plan " + PlanId, File.ReadAllText(files.ReportFile));

        var copy = Path.Combine(dir.Path, "elsewhere", "rollout.json");
        var withCopy = store.Save(Plan(PlanId + "-1"), copy);
        Assert.Equal(copy, withCopy.CopyFile);
        Assert.Equal(File.ReadAllText(withCopy.PlanFile), File.ReadAllText(copy));
    }

    [Fact]
    public void A_plan_is_found_by_id_and_by_file_path()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        store.Save(Plan(), null);

        Assert.Equal(PlanId, store.LoadPlan(PlanId).PlanId);
        Assert.Equal(PlanId, store.LoadPlan(store.PlanFilePath(PlanId)).PlanId);
        Assert.Equal(new string('a', 64), store.LoadPlan(PlanId).SourceFingerprint);

        Assert.Throws<FileNotFoundException>(() => store.LoadPlan("20261126-235959"));
        Assert.Throws<InvalidDataException>(() => PlanFile.Read(Files(store)));
    }

    private static string Files(PlanStore store)
    {
        var broken = Path.Combine(store.PlansDir, "20261126-100500.json");
        File.WriteAllText(broken, "{\"hello\": \"world\"}");
        return broken;
    }

    [Fact]
    public void The_report_of_a_sync_is_a_markdown_file_in_the_reports_folder()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        var report = new SyncReport { PlanId = PlanId, ProjectPath = @"D:\Proj\Test.ap18" };
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.RolledBack });

        var file = store.SaveReport(report, rollback: true);

        Assert.Equal(store.ReportsDir, Path.GetDirectoryName(file));
        Assert.StartsWith("rollback-" + PlanId + "-", Path.GetFileName(file));
        Assert.EndsWith(".md", file);
        Assert.StartsWith("# Super Tia rollback of plan " + PlanId, File.ReadAllText(file));
        Assert.StartsWith("sync-" + PlanId + "-", Path.GetFileName(store.SaveReport(report, rollback: false)));
    }

    [Fact]
    public void Earlier_syncs_are_listed_newest_first_with_what_can_still_be_undone()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        Assert.Empty(store.ListSyncs());

        // A plan that was never synced is not an earlier sync.
        store.Save(Plan("20261126-090000", "PLF-02A-PLC"), null);
        Assert.Empty(store.ListSyncs());

        store.Save(Plan("20261126-100000", "PLF-02A-PLC", "PLF-02B-PLC"), null);
        Journal(store, "20261126-100000", "PLF-02A-PLC");
        Journal(store, "20261126-100000", "PLF-02B-PLC", rolledBackUtc: "2026-11-26T11:00:00Z");

        store.Save(Plan("20261126-110000", "PLF-03A-PLC", "PLF-03B-PLC"), null);
        Journal(store, "20261126-110000", "PLF-03A-PLC");

        store.Save(Plan("20261126-120000", "PLF-04A-PLC"), null);
        Journal(store, "20261126-120000", "PLF-04A-PLC", rolledBackUtc: "2026-11-26T13:00:00Z", rollbackStartedUtc: "2026-11-26T12:59:00Z");

        store.Save(Plan("20261126-130000", "PLF-05A-PLC"), null);
        Journal(store, "20261126-130000", "PLF-05A-PLC", rollbackStartedUtc: "2026-11-26T14:00:00Z");

        // A plan file that is not a plan is skipped.
        Files(store);

        var syncs = store.ListSyncs();

        Assert.Equal(new[] { "20261126-130000", "20261126-120000", "20261126-110000", "20261126-100000" }, syncs.Select(s => s.PlanId));
        Assert.Equal("PLF-01A-PLC", syncs[0].SourcePlc);

        var first = syncs[3];
        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, first.Targets);
        Assert.True(first.CanRollback);
        Assert.False(first.WasRolledBack);
        Assert.False(first.Interrupted);
        Assert.Equal("synced at 2026-11-26T10:01:00Z (1 PLC of 2 PLCs rolled back)", first.State);
        Assert.True(first.Plc("PLF-02A-PLC")!.CanRollback);
        Assert.False(first.Plc("PLF-02B-PLC")!.CanRollback);

        // The sync stopped after the first of two targets, between two PLCs: nothing is partly changed, and it is said so.
        var stopped = syncs[2];
        Assert.True(stopped.Interrupted);
        Assert.False(stopped.InterruptedOnPlc);
        Assert.True(stopped.CanRollback);
        Assert.Equal("stopped after 1 PLC of 2 PLCs", stopped.State);

        // A journal without a sync time: the sync stopped in the middle of that PLC.
        var halfway = new SyncRecord
        {
            PlanId = "20261126-140000", Targets = new[] { "PLF-06A-PLC", "PLF-06B-PLC" },
            Plcs = new[] { new SyncRecordPlc { Plc = "PLF-06A-PLC", SyncedUtc = "", BackupDir = @"D:\b" } }
        };
        Assert.True(halfway.InterruptedOnPlc);
        Assert.Equal(new[] { "PLF-06A-PLC" }, halfway.InterruptedPlcs);
        Assert.Equal("sync interrupted on PLF-06A-PLC (1 PLC of 2 PLCs written)", halfway.State);

        var undone = syncs[1];
        Assert.True(undone.WasRolledBack);
        Assert.False(undone.CanRollback);
        Assert.Equal("rolled back at 2026-11-26T13:00:00Z", undone.State);

        // A rollback that was started and did not finish is continued by the next one.
        var half = syncs[0];
        Assert.True(half.Interrupted);
        Assert.True(half.CanRollback);
        Assert.Equal("rollback interrupted at 2026-11-26T14:00:00Z", half.State);
        Assert.Equal(1, half.Plc("PLF-05A-PLC")!.Operations);
    }

    [Fact]
    public void A_second_copy_of_a_plan_under_the_plans_folder_is_listed_once()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        // The plan command can write a second copy next to the plan (--out); it is the same plan.
        store.Save(Plan("20261126-100000", "PLF-02A-PLC"), null);
        store.Save(Plan("20261126-100000", "PLF-02A-PLC"), Path.Combine(store.PlansDir, "p1.json"));
        Journal(store, "20261126-100000", "PLF-02A-PLC");

        var record = Assert.Single(store.ListSyncs());

        // By its own file, so that undoing works also when the other copy is moved or deleted.
        Assert.Equal(store.PlanFilePath("20261126-100000"), record.PlanFile);
    }

    [Fact]
    public void A_broken_journal_does_not_hide_the_other_plcs_of_the_plan()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        store.Save(Plan(PlanId, "PLF-02A-PLC", "PLF-02B-PLC"), null);
        Journal(store, PlanId, "PLF-02A-PLC");
        var broken = BackupJournal.Folder(store.BackupsDir, PlanId, "PLF-02B-PLC");
        Directory.CreateDirectory(broken);
        File.WriteAllText(BackupJournal.FileIn(broken), "not json");

        var sync = Assert.Single(store.ListSyncs());

        Assert.Equal("PLF-02A-PLC", Assert.Single(sync.Plcs).Plc);
    }

    [Fact]
    public void A_plan_remembers_the_state_of_the_plc_whose_changes_it_rolls_out()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        var snapshot = Snapshot.Load(root);
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] },
            new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" }, Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId);

        Assert.Equal(PlcFingerprint.Compute(snapshot, "PLF-01A-PLC"), plan.SourceFingerprint);

        var file = Path.Combine(dir.Path, "plan.json");
        PlanFile.Write(plan, file);
        Assert.Equal(plan.SourceFingerprint, PlanFile.Read(file).SourceFingerprint);
    }

    [Fact]
    public void A_sync_that_is_no_longer_in_the_project_is_listed_as_such()
    {
        using var dir = new TempDir();
        var store = Store(dir);
        store.Save(Plan(PlanId, "PLF-02A-PLC"), null);
        Journal(store, PlanId, "PLF-02A-PLC", rolledBackUtc: "2026-11-26T11:00:00Z");
        var folder = BackupJournal.Folder(store.BackupsDir, PlanId, "PLF-02A-PLC");
        var journal = BackupJournal.Load(folder);
        journal.RollbackNote = "The sync was no longer in the project: every object was as it was before the sync. Nothing was restored.";
        journal.Save(folder);

        var sync = Assert.Single(store.ListSyncs());

        Assert.False(sync.CanRollback);
        Assert.True(sync.WasRolledBack);
        Assert.Equal("not in the project any more (it was closed without saving, or the PLCs were put back)", sync.State);
        Assert.Contains("no longer in the project", sync.Plc("PLF-02A-PLC")!.RollbackNote);
    }

    [Fact]
    public void A_source_plc_that_was_edited_after_the_plan_is_named_with_what_changed()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"), (ObjectKind.Block, "", "FC_X", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        var snapshot = Snapshot.Load(root);
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] },
            new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF" }, Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId);

        // Nothing was edited in the meantime.
        Assert.Empty(PlanStaleness.SourceChanged(snapshot, plan, snapshot));

        // The engineer went on editing the PLC whose changes the plan rolls out.
        SnapshotBuilder.SetContent(root, "PLF-01A-PLC", "FC_X", Fixtures.File("stl_b.xml"));
        var lines = PlanStaleness.SourceChanged(snapshot, plan, Snapshot.Load(root));
        Assert.Equal("PLF-01A-PLC (the PLC whose changes are rolled out) changed since the plan was made:"
            + " what was reviewed is not what would be imported.", lines[0]);
        Assert.Equal("    ~ Block: FC_X (changed)", lines[1]);

        // A block that came from an import (other statement ids) is not an edit.
        SnapshotBuilder.SetContent(root, "PLF-01A-PLC", "FC_X", SnapshotBuilder.Renumbered(dir.Path, Fixtures.File("stl_a.xml")));
        Assert.Empty(PlanStaleness.SourceChanged(snapshot, plan, Snapshot.Load(root)));

        // A plan file from before this check has no fingerprint: nothing is compared then.
        Assert.Empty(PlanStaleness.SourceChanged(snapshot, new SyncPlan { SourcePlc = "PLF-01A-PLC" }, Snapshot.Load(root)));
    }
}
