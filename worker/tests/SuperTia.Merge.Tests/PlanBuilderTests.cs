using System.Text;
using System.Text.RegularExpressions;
using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Tests;

/// <summary>The plan turns a diff into explicit operations and names every risk before anything is written.</summary>
public class PlanBuilderTests
{
    private const string PlanId = "20261126-100000";

    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    private static SyncPlan Build(string root, string source, params string[] targets) => Build(root, source, Array.Empty<string>(), targets);

    private static SyncPlan Build(string root, string source, string[] only, params string[] targets)
    {
        var snapshot = Snapshot.Load(root);
        var infos = snapshot.Plcs.Where(p => targets.Contains(p.Plc, StringComparer.OrdinalIgnoreCase)).ToList();
        return PlanBuilder.Build(snapshot, source, infos, Family(), only, @"D:\Proj\Test.ap18", PlanId);
    }

    private static ManifestEntry Entry(TempDir dir, string plc, string name) =>
        Snapshot.Load(dir.Path).Entries.Single(e => e.Plc == plc && e.Name == name);

    private static PlanTarget Target(SyncPlan plan, string plc) => plan.Targets.Single(t => t.Plc == plc);

    [Fact]
    public void Turns_a_diff_into_operations_and_leaves_protected_and_extra_objects_alone()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_c.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
                (ObjectKind.Block, "COMM_LOGGING_CHR", "FC_NEW", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_SAME", "stl_a.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_b.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_SAME", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_TARGET_ONLY", "stl_a.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml")));
        // The new block has a number of its own; the fixture is the export of FC_TEST (number 10).
        SnapshotBuilder.SetNumber(root, "PLF-01A-PLC", "FC_NEW", 11);
        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var target = Assert.Single(plan.Targets);
        Assert.Equal("PLF-02A-PLC", target.Plc);
        Assert.Empty(target.Problems);
        Assert.Equal("platform", plan.Family);
        Assert.Equal("PLF-01A-PLC", plan.SourcePlc);
        Assert.Equal(@"D:\Proj\Test.ap18", plan.ProjectPath);
        Assert.Equal(PlanId, plan.PlanId);

        // Types, then FBs, FCs, OBs, global DBs, then tags and constants.
        Assert.Equal(
            new[]
            {
                PlanOperationKind.ImportType,
                PlanOperationKind.ImportBlock, PlanOperationKind.ImportBlock,
                PlanOperationKind.UpsertTag, PlanOperationKind.UpsertTag,
                PlanOperationKind.UpsertConstant, PlanOperationKind.UpsertConstant
            },
            target.Operations.Select(o => o.Kind));
        Assert.Equal(
            new[] { "UDT_TEST", "FC_NEW", "FC_TEST", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE" },
            target.Operations.Select(o => o.Name));

        var test = target.Operations.Single(o => o.Name == "FC_TEST");
        Assert.Equal(PlanOperationKind.ImportBlock, test.Kind);
        Assert.False(test.Create);
        Assert.Equal("STL", test.Description.Split(' ')[0]);
        Assert.Equal("STL FC 10", test.Description);
        Assert.Equal(Entry(dir, "PLF-01A-PLC", "FC_TEST").Hash, test.SourceHash);
        Assert.Equal(Entry(dir, "PLF-02A-PLC", "FC_TEST").Hash, test.TargetHash);
        Assert.Equal("", test.TargetGroupPath);
        Assert.Contains("  ~ = MOTOR_RUN    was: = MOTOR", test.Changes);

        var created = target.Operations.Single(o => o.Name == "FC_NEW");
        Assert.True(created.Create);
        Assert.Equal(11, created.Number);
        Assert.Equal("COMM_LOGGING_CHR", created.TargetGroupPath);
        Assert.Equal("COMM_LOGGING_CHR", created.SourceGroupPath);
        Assert.Equal("", created.TargetHash);

        var stop = target.Operations.Single(o => o.Name == "STOP");
        Assert.Equal(PlanOperationKind.UpsertTag, stop.Kind);
        Assert.True(stop.Create);
        Assert.Contains("%I0.2", stop.Description);
        Assert.Equal("Default tag table", stop.TargetGroupPath);
        Assert.Equal("Default tag table", stop.TargetTable);

        var start = target.Operations.Single(o => o.Name == "START");
        Assert.False(start.Create);
        var max = target.Operations.Single(o => o.Kind == PlanOperationKind.UpsertConstant && o.Name == "MAX_HOOGTE");
        Assert.False(max.Create);
        Assert.Contains("1915 -> 2000", max.Changes[0]);
        var min = target.Operations.Single(o => o.Name == "MIN_HOOGTE");
        Assert.Equal(PlanOperationKind.UpsertConstant, min.Kind);
        Assert.True(min.Create);
        Assert.Equal("Int := 0", min.Description);

        // Protected DB, identical block, objects only on one side: no operation.
        Assert.DoesNotContain(target.Operations, o => o.Name == "DB_LIJN");
        Assert.DoesNotContain(target.Operations, o => o.Name == "FC_SAME");
        Assert.Contains("FC_TARGET_ONLY", target.LeftUntouched);
        Assert.Empty(target.NotInScope);
        Assert.Equal(new[] { "DB_LIJN" }, target.Protected.Select(p => p.Name));
        Assert.Contains("~ Static:PLATFORM_NUMMER : start value 1 -> 9", target.Protected[0].Changes);
        Assert.False(plan.HasProblems);
        Assert.False(plan.NeedsAcceptance);
        Assert.Equal(64, target.Fingerprint.Length);
    }

    [Fact]
    public void Operations_are_ordered_types_fbs_fcs_obs_dbs_tags_constants()
    {
        using var dir = new TempDir();
        var plan = Build(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "HOOFDPROGRAMMA", "private/real/ob1-plf-01a.xml"),
                (ObjectKind.Block, "", "FB_TEST", "scl_b.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", "db_b.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_b.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "HOOFDPROGRAMMA", "private/real/ob1-plf-02a.xml"),
                (ObjectKind.Block, "", "FB_TEST", "scl_a.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", "db_a.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"))),
            "PLF-01A-PLC", "PLF-02A-PLC");

        Assert.Equal(
            new[]
            {
                PlanOperationKind.ImportType, PlanOperationKind.ImportBlock, PlanOperationKind.ImportBlock,
                PlanOperationKind.ImportBlock, PlanOperationKind.ImportBlock, PlanOperationKind.UpsertTag,
                PlanOperationKind.UpsertTag, PlanOperationKind.UpsertConstant, PlanOperationKind.UpsertConstant
            },
            plan.Targets[0].Operations.Select(o => o.Kind));
        Assert.Equal(new[] { "UDT_TEST", "FB_TEST", "FC_TEST", "HOOFDPROGRAMMA", "DB_SETTINGS" }, plan.Targets[0].Operations.Take(5).Select(o => o.Name));
        Assert.Equal(new[] { "FB", "FC", "OB", "GlobalDB" }, plan.Targets[0].Operations.Skip(1).Take(4).Select(o => o.BlockType));
    }

    [Fact]
    public void A_relocated_block_is_replaced_where_it_lives_in_the_target()
    {
        using var dir = new TempDir();
        var plan = Build(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "G1", "FC_MOVED", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_MOVED", "stl_a.xml"))),
            "PLF-01A-PLC", "PLF-02A-PLC");

        var op = Assert.Single(plan.Targets[0].Operations);
        Assert.Equal(PlanOperationKind.ImportBlock, op.Kind);
        Assert.False(op.Create);
        Assert.Equal("", op.TargetGroupPath);
        Assert.Equal("G1", op.SourceGroupPath);
        Assert.Contains(plan.Targets[0].Warnings, w => w.Kind == PlanWarningKind.Relocated && !w.NeedsAcceptance && w.ObjectName == "FC_MOVED");
        Assert.False(plan.NeedsAcceptance);
    }

    [Fact]
    public void A_block_with_the_same_content_in_another_group_is_not_touched()
    {
        using var dir = new TempDir();
        var plan = Build(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "G1", "FC_MOVED", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_MOVED", "stl_a.xml"))),
            "PLF-01A-PLC", "PLF-02A-PLC");

        Assert.Empty(plan.Targets[0].Operations);
        Assert.Empty(plan.Targets[0].Warnings);
    }

    [Fact]
    public void A_block_whose_name_differs_only_in_case_is_replaced_in_the_same_group()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        SnapshotBuilder.Rename(root, "PLF-02A-PLC", "FC_TEST", "Fc_Test");
        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var op = Assert.Single(plan.Targets[0].Operations);
        Assert.Equal("FC_TEST", op.Name);
        Assert.Equal("Fc_Test", op.TargetName);
        Assert.False(op.Create);
        Assert.Equal(Entry(dir, "PLF-02A-PLC", "Fc_Test").Hash, op.TargetHash);
    }

    [Fact]
    public void Only_remarks_restrict_the_plan_and_a_call_to_something_outside_the_plan_is_a_warning()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
                (ObjectKind.Block, "", "FB_TIM", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
                (ObjectKind.Block, "", "FB_TIM", "stl_a.xml")));

        var plan = Build(root, "PLF-01A-PLC", new[] { "FC_*" }, "PLF-02A-PLC");

        var target = plan.Targets[0];
        Assert.Equal(new[] { "FC_TEST" }, target.Operations.Select(o => o.Name));
        Assert.Contains("FB_TIM", target.NotInScope);
        var warning = Assert.Single(target.Warnings, w => w.Kind == PlanWarningKind.DependencyNotInPlan);
        Assert.Contains("FB_TIM", warning.Message);
        Assert.Equal("FC_TEST", warning.ObjectName);
        Assert.False(warning.NeedsAcceptance);
        Assert.Equal(new[] { "FC_*" }, plan.Only);
    }

    [Fact]
    public void A_block_that_calls_a_block_the_target_lacks_is_a_warning_only_when_that_block_is_not_in_the_plan()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "HOOFDPROGRAMMA", "private/real/ob1-plf-01a.xml"),
                (ObjectKind.Block, "", "FC_HEARTBEAT_LOGGING_CHR", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "HOOFDPROGRAMMA", "private/real/ob1-plf-02a.xml")));

        var complete = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");
        Assert.Equal(new[] { "FC_HEARTBEAT_LOGGING_CHR", "HOOFDPROGRAMMA" }, complete.Targets[0].Operations.Select(o => o.Name));
        Assert.DoesNotContain(complete.Targets[0].Warnings, w => w.Kind == PlanWarningKind.DependencyNotInPlan);

        var partial = Build(root, "PLF-01A-PLC", new[] { "HOOFDPROGRAMMA" }, "PLF-02A-PLC");
        var warning = Assert.Single(partial.Targets[0].Warnings, w => w.Kind == PlanWarningKind.DependencyNotInPlan);
        Assert.Contains("FC_HEARTBEAT_LOGGING_CHR", warning.Message);
        Assert.Contains("does not exist in the target", warning.Message);
    }

    [Fact]
    public void A_target_that_was_modified_after_the_source_and_a_target_with_its_own_version_need_acceptance()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"), (ObjectKind.Block, "", "FC_VAR", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_VAR", "stl_a.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_VAR", "stl_b.xml")));
        // FC_TEST on 02A was changed later than on the source; FC_VAR on 02A is a version nobody else has.
        SnapshotBuilder.SetModified(root, "PLF-01A-PLC", "FC_TEST", "2026-11-02 09:45:09");
        SnapshotBuilder.SetModified(root, "PLF-01A-PLC", "FC_VAR", "2026-11-02 09:45:09");
        SnapshotBuilder.SetModified(root, "PLF-02A-PLC", "FC_TEST", "2026-11-03 08:59:11");
        SnapshotBuilder.SetModified(root, "PLF-03A-PLC", "FC_VAR", "2026-11-01 08:00:00");

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC", "PLF-03A-PLC");

        var second = Target(plan, "PLF-02A-PLC");
        Assert.Contains(second.Warnings, w => w.Kind == PlanWarningKind.TargetNewer && w.NeedsAcceptance && w.ObjectName == "FC_TEST");
        Assert.Contains(second.Warnings, w => w.Kind == PlanWarningKind.UniqueTargetVariant && w.NeedsAcceptance && w.ObjectName == "FC_VAR");
        // FC_TEST exists only on the source and on 02A: there is no family majority, so 02A has no "version of its own".
        Assert.DoesNotContain(second.Warnings, w => w.Kind == PlanWarningKind.UniqueTargetVariant && w.ObjectName == "FC_TEST");
        var third = Target(plan, "PLF-03A-PLC");
        Assert.True(plan.NeedsAcceptance);
        // 03A has the same version as most others: no acceptance needed there.
        Assert.DoesNotContain(third.Warnings, w => w.NeedsAcceptance);
        // The source's own date is older than the target's: no warning the other way round.
        Assert.DoesNotContain(third.Warnings, w => w.Kind == PlanWarningKind.TargetNewer);
    }

    [Fact]
    public void A_version_that_tiamerge_imported_itself_is_not_a_later_change()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        // 02A got its version back through a rollback of TiaMerge: the date is the time of that rollback.
        SnapshotBuilder.SetModified(root, "PLF-01A-PLC", "FC_TEST", "2026-11-02 09:45:09");
        SnapshotBuilder.SetModified(root, "PLF-02A-PLC", "FC_TEST", "2026-11-25 23:41:24");
        var snapshot = Snapshot.Load(root);
        var targets = new[] { snapshot.Plcs.Single(p => p.Plc == "PLF-02A-PLC") };
        var targetVersion = Entry(dir, "PLF-02A-PLC", "FC_TEST").EqualityHash;

        var withoutHistory = PlanBuilder.Build(snapshot, "PLF-01A-PLC", targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId);
        Assert.Contains(withoutHistory.Targets[0].Warnings, w => w.Kind == PlanWarningKind.TargetNewer && w.ObjectName == "FC_TEST");

        // The history names the version the rollback left in 02A: its date is not someone's later change.
        var journals = new JournalImportHistory(Path.Combine(dir.Path, "backups"));
        var rolledBack = new BackupJournal { PlanId = "20261125-230000", Plc = "PLF-02A-PLC", RolledBackUtc = "2026-11-25T23:41:27Z" };
        rolledBack.Entries.Add(new BackupEntry
        {
            Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", File = "blocks/01-FC_TEST.xml", HashAfter = new string('f', 64), HashRestored = targetVersion
        });
        rolledBack.Save(BackupJournal.Folder(Path.Combine(dir.Path, "backups"), rolledBack.PlanId, rolledBack.Plc));

        var withHistory = PlanBuilder.Build(snapshot, "PLF-01A-PLC", targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, journals);
        Assert.Empty(withHistory.Targets[0].Warnings);
        Assert.False(withHistory.NeedsAcceptance);

        // A history that names another version does not hide the later date.
        Assert.False(journals.WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('f', 64)));
        Assert.False(journals.WasImported("PLF-02A-PLC", PlanOperationKind.ImportType, "FC_TEST", targetVersion));
        Assert.False(journals.WasImported("PLF-03B-PLC", PlanOperationKind.ImportBlock, "FC_TEST", targetVersion));
    }

    [Fact]
    public void The_history_names_the_version_a_completed_sync_left_and_the_one_a_rollback_put_back()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "backups");
        var synced = new BackupJournal { PlanId = "20261125-220000", Plc = "PLF-02A-PLC", SyncedUtc = "2026-11-25T22:01:00Z" };
        synced.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", HashAfter = new string('a', 64) });
        synced.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportType, Name = "UDT_TEST", HashAfter = new string('b', 64) });
        synced.Save(BackupJournal.Folder(root, synced.PlanId, synced.Plc));

        // A sync that was interrupted before it completed proves nothing.
        var interrupted = new BackupJournal { PlanId = "20261125-221000", Plc = "PLF-03B-PLC" };
        interrupted.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", HashAfter = new string('c', 64) });
        interrupted.Save(BackupJournal.Folder(root, interrupted.PlanId, interrupted.Plc));

        var history = new JournalImportHistory(root);

        Assert.True(history.WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('a', 64)));
        Assert.True(history.WasImported("plf-02a-plc", PlanOperationKind.ImportType, "udt_test", new string('b', 64)));
        Assert.False(history.WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('d', 64)));
        Assert.False(history.WasImported("PLF-03B-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('c', 64)));
        Assert.False(history.WasImported("PLF-05A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('a', 64)));
        Assert.False(new JournalImportHistory(Path.Combine(dir.Path, "nowhere")).WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('a', 64)));
        Assert.False(new NoImportHistory().WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('a', 64)));
    }

    [Fact]
    public void The_history_gives_the_right_answer_when_several_threads_ask_for_one_plc_at_once()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "backups");
        var synced = new BackupJournal { PlanId = "20261125-220000", Plc = "PLF-02A-PLC", SyncedUtc = "2026-11-25T22:01:00Z" };
        synced.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", HashAfter = new string('a', 64) });
        synced.Save(BackupJournal.Folder(root, synced.PlanId, synced.Plc));

        // The window asks from its worker thread and from the thread that draws, the first time both at once.
        for (var round = 0; round < 300; round++)
        {
            var history = new JournalImportHistory(root);
            Parallel.For(0, 8, _ => Assert.True(history.WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('a', 64))));
        }
    }

    [Fact]
    public void A_journal_with_null_where_an_entry_belongs_is_no_backup_journal_and_is_left_out()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "backups");
        var synced = new BackupJournal { PlanId = "20261125-220000", Plc = "PLF-02A-PLC", SyncedUtc = "2026-11-25T22:01:00Z" };
        synced.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", HashAfter = new string('a', 64) });
        synced.Save(BackupJournal.Folder(root, synced.PlanId, synced.Plc));
        // A good journal of the PLC that also gets a bad one: the bad one must not hide it.
        var other = new BackupJournal { PlanId = "20261125-220500", Plc = "PLF-03B-PLC", SyncedUtc = "2026-11-25T22:05:00Z" };
        other.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_OTHER", HashAfter = new string('d', 64) });
        other.Save(BackupJournal.Folder(root, other.PlanId, other.Plc));
        // A hand put null where the entry belongs: TiaMerge never writes this.
        var edited = new BackupJournal { PlanId = "20261125-221000", Plc = "PLF-03B-PLC", SyncedUtc = "2026-11-25T22:01:00Z" };
        edited.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", HashAfter = new string('c', 64) });
        var folder = BackupJournal.Folder(root, edited.PlanId, edited.Plc);
        edited.Save(folder);
        var file = BackupJournal.FileIn(folder);
        File.WriteAllText(file, Regex.Replace(File.ReadAllText(file), "\"entries\":\\s*\\[", "\"entries\": [ null,"));

        // It is no backup journal, like a file that is no JSON.
        Assert.Throws<InvalidDataException>(() => BackupJournal.Load(folder));
        // And the history leaves it out, without a word: only what it names is not known; the other journals still count.
        var history = new JournalImportHistory(root);
        Assert.False(history.WasImported("PLF-03B-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('c', 64)));
        Assert.True(history.WasImported("PLF-03B-PLC", PlanOperationKind.ImportBlock, "FC_OTHER", new string('d', 64)));
        Assert.True(history.WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", new string('a', 64)));
    }

    [Fact]
    public void Two_plcs_that_share_a_variant_are_still_flagged_when_they_are_not_the_majority()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_MYC", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_MYC", "stl_a.xml")),
            PlcSpec.Create("PLF-02B-PLC", "platform", (ObjectKind.Block, "", "FC_MYC", "stl_a.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_MYC", "stl_b.xml")),
            PlcSpec.Create("PLF-03B-PLC", "platform", (ObjectKind.Block, "", "FC_MYC", "stl_b.xml")));

        var plan = Build(root, "PLF-03A-PLC", "PLF-01A-PLC", "PLF-02A-PLC", "PLF-02B-PLC", "PLF-03B-PLC");

        // 01A and 03B have the source's version: nothing to do there.
        Assert.Empty(Target(plan, "PLF-01A-PLC").Operations);
        Assert.Empty(Target(plan, "PLF-03B-PLC").Operations);
        foreach (var name in new[] { "PLF-02A-PLC", "PLF-02B-PLC" })
        {
            var warning = Target(plan, name).Warnings.Single(w => w.Kind == PlanWarningKind.UniqueTargetVariant);
            Assert.True(warning.NeedsAcceptance);
            Assert.Contains("2A", warning.Message);
            Assert.Contains("3 PLCs", warning.Message);
        }
        Assert.True(plan.NeedsAcceptance);
    }

    [Fact]
    public void Problems_are_blocking_and_explained()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FC_NEW", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_BROKEN", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_CHANGING", "stl_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_writable_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_CHANGING", "stl_b.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_t1001.xml")));
        // FC_TEST (number 10) occupies the number of the new block; FC_BROKEN is not compiled in the source;
        // FC_CHANGING is know-how protected in the target but differs; the new tag's address is taken.
        SnapshotBuilder.SetStatus(root, "PLF-01A-PLC", "FC_BROKEN", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        SnapshotBuilder.SetStatus(root, "PLF-02A-PLC", "FC_CHANGING", ExportStatus.Unsupported, "know-how protected (unsupported)");

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var problems = plan.Targets[0].Problems;
        Assert.True(plan.HasProblems);
        Assert.Equal(4, problems.Count);
        var number = problems.Single(p => p.Kind == PlanProblemKind.NumberInUse);
        Assert.Equal("FC_NEW", number.ObjectName);
        Assert.Contains("FC_TEST", number.Message);
        var source = problems.Single(p => p.Kind == PlanProblemKind.InconsistentSource);
        Assert.Equal("FC_BROKEN", source.ObjectName);
        Assert.Contains("Compile the source PLC", source.Message);
        var notExportable = problems.Single(p => p.Kind == PlanProblemKind.TargetNotExportable);
        Assert.Equal("FC_CHANGING", notExportable.ObjectName);
        // Objects that cannot be replaced or created are not operations.
        Assert.DoesNotContain(plan.Targets[0].Operations, o => o.Name == "FC_CHANGING");
        Assert.DoesNotContain(plan.Targets[0].Operations, o => o.Name == "FC_BROKEN");
    }

    [Fact]
    public void A_target_that_is_only_not_compiled_is_planned_and_compiled_before_the_copy()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_NEW", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_NEW", "stl_a.xml")));
        SnapshotBuilder.SetStatus(root, "PLF-02A-PLC", "FC_NEW", ExportStatus.Inconsistent, "not compiled (inconsistent)");

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");
        var target = plan.Targets[0];

        // The copy compiles the target before it writes, so its uncompiled block can be backed up then: the
        // plan carries the object and warns about the compile instead of holding the copy.
        Assert.DoesNotContain(target.Problems, p => p.ObjectName == "FC_NEW");
        var operation = Assert.Single(target.Operations);
        Assert.Equal("FC_NEW", operation.Name);
        Assert.False(operation.Create);
        Assert.Contains(target.Warnings, w => w.Kind == PlanWarningKind.InconsistentTarget);
    }

    [Fact]
    public void A_protected_object_whose_target_version_is_not_compiled_is_never_written()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
                (ObjectKind.Block, "", "FC_A", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_c.xml"),
                (ObjectKind.Block, "", "FC_A", "stl_b.xml")));
        // The target's DB_LIJN is not compiled: its version cannot be exported or compared.
        SnapshotBuilder.SetStatus(root, "PLF-02A-PLC", "DB_LIJN", ExportStatus.Inconsistent, "inconsistent (not compiled)");

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");
        var target = plan.Targets[0];

        // A protected object is never written, not even when the target's version cannot be exported and
        // the plan otherwise plans an unreadable target like a new object: without the check the plan
        // carried a write to the protected object, and the sync refused the whole roll-out.
        Assert.DoesNotContain(target.Operations, o => o.Name == "DB_LIJN");
        Assert.Equal("DB_LIJN", Assert.Single(target.Protected).Name);
        Assert.False(plan.HasProblems);
        // The not-compiled path still plans writable objects normally.
        Assert.Contains(target.Operations, o => o.Name == "FC_A");
    }

    [Fact]
    public void A_tag_whose_new_address_is_taken_by_a_tag_outside_the_plan_is_a_problem()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_writable_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_t1001.xml")));

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var problem = Assert.Single(plan.Targets[0].Problems);
        Assert.Equal(PlanProblemKind.AddressInUse, problem.Kind);
        Assert.Equal("WACHT_OP_GET_DATA_IN_CAMERA_AANWEZIG", problem.ObjectName);
        Assert.Contains("OTHER_TIMER", problem.Message);
        Assert.Contains("%T1001", problem.Message);
    }

    [Fact]
    public void A_tag_that_frees_an_address_in_the_same_plan_does_not_block_the_tag_that_takes_it()
    {
        // In the source OTHER_TIMER moved from %T1001 to %T606, and the new timer took %T1001: no conflict.
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_writable_a.xml"),
                (ObjectKind.TagTable, "ALGEMEEN", "ALGEMEEN", "tags_other_t606.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_t1001.xml")));

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        Assert.Empty(plan.Targets[0].Problems);
        Assert.Equal(new[] { "OTHER_TIMER", "WACHT_OP_GET_DATA_IN_CAMERA_AANWEZIG" }, plan.Targets[0].Operations.Select(o => o.Name));
    }

    [Fact]
    public void A_protected_object_may_differ_in_values_but_not_in_structure()
    {
        using var dir = new TempDir();
        var valuesOnly = Build(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_c.xml"))),
            "PLF-01A-PLC", "PLF-02A-PLC");
        Assert.Empty(valuesOnly.Targets[0].Problems);
        Assert.Empty(valuesOnly.Targets[0].Operations);
        var protectedEntry = Assert.Single(valuesOnly.Targets[0].Protected);
        Assert.Equal("DB_LIJN", protectedEntry.Name);
        Assert.Equal(new[] { "~ Static:PLATFORM_NUMMER : start value 9 -> 1" }, protectedEntry.Changes);
        Assert.False(valuesOnly.HasProblems);

        using var other = new TempDir();
        var structure = Build(SnapshotBuilder.Build(other.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"))),
            "PLF-01A-PLC", "PLF-02A-PLC");
        var problem = Assert.Single(structure.Targets[0].Problems);
        Assert.Equal(PlanProblemKind.ProtectedStructure, problem.Kind);
        Assert.Equal("DB_LIJN", problem.ObjectName);
        Assert.True(structure.HasProblems);
        Assert.Empty(structure.Targets[0].Operations);
        // The values that differ are still listed.
        var entry = Assert.Single(structure.Targets[0].Protected);
        Assert.Contains("~ Static:PLATFORM_NUMMER : start value 1 -> 5", entry.Changes);
    }

    [Fact]
    public void A_protected_object_is_never_created_and_tags_in_a_protected_table_are_never_written()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml")));
        var snapshot = Snapshot.Load(root);
        var family = Family();
        family.Protected.Add("Default tag table");
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, family, Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId);

        var target = plan.Targets[0];
        Assert.Empty(target.Operations);
        Assert.Empty(target.Problems);
        Assert.Equal(new[] { "DB_LIJN", "START", "STOP", "MAX_HOOGTE", "MIN_HOOGTE" }, target.Protected.Select(p => p.Name));
        Assert.Contains(target.Protected[0].Changes, c => c.Contains("not created because it is protected"));
    }

    [Fact]
    public void An_fb_with_a_changed_interface_and_a_value_change_are_warnings_without_acceptance()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FB_TEST", "scl_b.xml"), (ObjectKind.Block, "", "DB_SETTINGS", "db_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FB_TEST", "scl_a.xml"), (ObjectKind.Block, "", "DB_SETTINGS", "db_a.xml"),
                (ObjectKind.Block, "", "FB_TEST_DB", "idb_test.xml")));

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var target = plan.Targets[0];
        var instance = target.Warnings.Single(w => w.Kind == PlanWarningKind.InstanceDbAffected);
        Assert.Equal("FB_TEST", instance.ObjectName);
        Assert.Contains("FB_TEST_DB", instance.Message);
        var values = target.Warnings.Single(w => w.Kind == PlanWarningKind.ValueChange);
        Assert.Equal("DB_SETTINGS", values.ObjectName);
        Assert.Contains("Static:PLATFORM_NUMMER : start value 1 -> 5", values.Message);
        Assert.False(plan.NeedsAcceptance);
    }

    [Fact]
    public void An_instance_db_is_never_an_operation()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Block, "", "FB_TEST", "scl_b.xml"), (ObjectKind.Block, "", "FB_TEST_DB", "idb_test.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FB_TEST", "scl_a.xml")));
        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        Assert.Equal(new[] { "FB_TEST" }, plan.Targets[0].Operations.Select(o => o.Name));
        Assert.Contains(plan.Targets[0].LeftUntouched, n => n.Contains("FB_TEST_DB") && n.Contains("instance DB"));
    }

    [Fact]
    public void Nothing_is_deleted_and_a_tag_in_another_table_only_is_not_a_change()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_src_default.xml"),
                (ObjectKind.TagTable, "", "ALGEMEEN", "tags_src_algemeen.xml"),
                (ObjectKind.Block, "", "FC_ONLY_IN_SOURCE", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.TagTable, "", "Default tag table", "tags_tgt_default.xml"),
                (ObjectKind.Block, "", "FC_ONLY_IN_TARGET", "stl_a.xml")));
        SnapshotBuilder.SetNumber(root, "PLF-01A-PLC", "FC_ONLY_IN_SOURCE", 12);
        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var target = plan.Targets[0];
        Assert.Equal(new[] { "FC_ONLY_IN_SOURCE" }, target.Operations.Select(o => o.Name));
        // TIMER_STOP lives in "ALGEMEEN" in the source and in the default table in the target: nothing to do.
        Assert.Contains("FC_ONLY_IN_TARGET", target.LeftUntouched);
        Assert.Empty(target.Problems);
    }

    [Fact]
    public void A_target_with_uncompiled_objects_gets_a_warning()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_UNRELATED", "stl_a.xml")));
        SnapshotBuilder.SetStatus(root, "PLF-02A-PLC", "FC_UNRELATED", ExportStatus.Inconsistent, "inconsistent (not compiled)");

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var warning = plan.Targets[0].Warnings.Single(w => w.Kind == PlanWarningKind.InconsistentTarget);
        Assert.Contains("1 object is not compiled", warning.Message);
        Assert.False(warning.NeedsAcceptance);
        Assert.False(plan.HasProblems);
    }

    [Fact]
    public void The_plan_file_round_trips()
    {
        using var dir = new TempDir();
        var plan = Build(SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"), (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml"))),
            "PLF-01A-PLC", "PLF-02A-PLC");
        var file = Path.Combine(dir.Path, "plans", PlanId + ".Plan.json");

        PlanFile.Write(plan, file);
        var loaded = PlanFile.Read(file);

        Assert.Equal(plan.PlanId, loaded.PlanId);
        Assert.Equal(plan.SourcePlc, loaded.SourcePlc);
        Assert.Equal(plan.ProjectPath, loaded.ProjectPath);
        Assert.Equal(plan.SnapshotDir, loaded.SnapshotDir);
        Assert.Equal(plan.Targets[0].Fingerprint, loaded.Targets[0].Fingerprint);
        Assert.Equal(plan.Targets[0].Operations.Select(o => o.Name + "|" + o.SourceHash + "|" + o.TargetHash + "|" + o.Kind + "|" + o.TargetGroupPath),
            loaded.Targets[0].Operations.Select(o => o.Name + "|" + o.SourceHash + "|" + o.TargetHash + "|" + o.Kind + "|" + o.TargetGroupPath));
        Assert.Equal(
            plan.Targets[0].Operations.SelectMany(o => o.Changes).Concat(plan.Targets[0].Protected.SelectMany(p => p.Changes)),
            loaded.Targets[0].Operations.SelectMany(o => o.Changes).Concat(loaded.Targets[0].Protected.SelectMany(p => p.Changes)));
        Assert.Equal(plan.Targets[0].Protected.Select(p => p.Name), loaded.Targets[0].Protected.Select(p => p.Name));
        Assert.Equal(plan.Targets[0].LeftUntouched, loaded.Targets[0].LeftUntouched);
        Assert.Equal(plan.Targets[0].Device, loaded.Targets[0].Device);
        Assert.Equal(plan.Targets[0].Warnings.Select(w => w.Kind + "|" + w.ObjectName + "|" + w.Message + "|" + w.NeedsAcceptance),
            loaded.Targets[0].Warnings.Select(w => w.Kind + "|" + w.ObjectName + "|" + w.Message + "|" + w.NeedsAcceptance));
        Assert.Equal(plan.NeedsAcceptance, loaded.NeedsAcceptance);
        Assert.Equal(plan.HasProblems, loaded.HasProblems);
        Assert.Equal(plan.Only, loaded.Only);
    }

    [Fact]
    public void A_file_that_is_not_a_complete_plan_is_refused()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "plan.json");

        File.WriteAllText(file, "{\"hello\": \"world\"}");
        Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));

        File.WriteAllText(file, "{\"formatVersion\": 99, \"sourcePlc\": \"PLF-01A-PLC\", \"planId\": \"x\", \"projectPath\": \"D:\\\\Proj\\\\p.ap18\", \"snapshotDir\": \"D:\\\\s\"}");
        var error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("format version 99", error.Message);

        File.WriteAllText(file, "{\"formatVersion\": 1, \"sourcePlc\": \"PLF-01A-PLC\", \"planId\": \"x\", \"projectPath\": \"D:\\\\Proj\\\\p.ap18\", \"snapshotDir\": \"D:\\\\s\","
            + "\"targets\": [{\"plc\": \"PLF-02A-PLC\", \"fingerprint\": \"" + new string('a', 64) + "\","
            + "\"operations\": [{\"kind\": \"importBlock\", \"name\": \"FC_X\", \"sourceHash\": \"not-a-hash\"}]}]}");
        error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("FC_X", error.Message);

        Assert.Throws<FileNotFoundException>(() => PlanFile.Read(Path.Combine(dir.Path, "missing.json")));
    }

    [Fact]
    public void The_fingerprint_of_a_plc_is_independent_of_row_order_and_device_name_and_survives_an_import()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_X", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_X", "stl_b.xml")));
        var snapshot = Snapshot.Load(root);
        var first = PlcFingerprint.Compute(snapshot, "PLF-01A-PLC");

        Assert.Equal(first, PlcFingerprint.Compute(Snapshot.Load(root), "PLF-01A-PLC"));
        // The PLC name, the order of the manifest rows and the device name do not matter.
        Assert.Equal(first, PlcFingerprint.Compute(snapshot, "PLF-02A-PLC"));
        SnapshotBuilder.ReverseRows(root);
        SnapshotBuilder.SetDevice(root, "PLF-02A-PLC", "PLF-99Z-PLC_1");
        Assert.Equal(first, PlcFingerprint.Compute(Snapshot.Load(root), "PLF-02A-PLC"));

        // 01A got its blocks through an import: other statement ids, same content.
        SnapshotBuilder.SetContent(root, "PLF-01A-PLC", "FC_X", SnapshotBuilder.Renumbered(root, Fixtures.File("stl_b.xml")));
        var imported = Snapshot.Load(root);
        Assert.Equal(first, PlcFingerprint.Compute(imported, "PLF-01A-PLC"));

        // A real change, or an object that is no longer compiled, changes the fingerprint.
        SnapshotBuilder.SetContent(root, "PLF-01A-PLC", "FC_X", Fixtures.File("stl_a.xml"));
        var changed = PlcFingerprint.Compute(Snapshot.Load(root), "PLF-01A-PLC");
        Assert.NotEqual(first, changed);
        SnapshotBuilder.SetStatus(root, "PLF-01A-PLC", "FC_X", ExportStatus.Inconsistent, "inconsistent (not compiled)");
        Assert.NotEqual(first, PlcFingerprint.Compute(Snapshot.Load(root), "PLF-01A-PLC"));
        Assert.NotEqual(changed, PlcFingerprint.Compute(Snapshot.Load(root), "PLF-01A-PLC"));
    }

    [Fact]
    public void Staleness_names_the_objects_that_were_added_or_removed_since_the_plan()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path, PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "G1", "FC_ADDED", "stl_a.xml")));
        var current = Snapshot.Load(root);
        SnapshotBuilder.Remove(root, "PLF-02A-PLC", "FC_ADDED");
        var planned = Snapshot.Load(root);

        Assert.Equal(new[] { "+ Block: G1/FC_ADDED (added since the plan)" }, PlanStaleness.ChangedObjects(planned, "PLF-02A-PLC", current));
        Assert.Equal(new[] { "- Block: G1/FC_ADDED (removed since the plan)" }, PlanStaleness.ChangedObjects(current, "PLF-02A-PLC", planned));
    }

    [Fact]
    public void Staleness_sees_a_real_change_and_a_lost_export_but_not_a_block_that_came_from_an_import()
    {
        using var plannedDir = new TempDir();
        using var currentDir = new TempDir();
        var current = Snapshot.Load(SnapshotBuilder.Build(currentDir.Path, PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Block, "", "FC_IMPORTED", "stl_a.xml"), (ObjectKind.Block, "", "FC_CHANGED", "stl_b.xml"), (ObjectKind.Block, "", "FC_UNCOMPILED", "stl_a.xml"))));
        SnapshotBuilder.Build(plannedDir.Path, PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Block, "", "FC_IMPORTED", "stl_a.xml"), (ObjectKind.Block, "", "FC_CHANGED", "stl_a.xml"), (ObjectKind.Block, "", "FC_UNCOMPILED", "stl_a.xml")));
        // When the plan was made, FC_IMPORTED had other statement ids (it had just been imported) and FC_UNCOMPILED was not compiled.
        SnapshotBuilder.SetContent(plannedDir.Path, "PLF-02A-PLC", "FC_IMPORTED", SnapshotBuilder.Renumbered(plannedDir.Path, Fixtures.File("stl_a.xml")));
        SnapshotBuilder.SetStatus(plannedDir.Path, "PLF-02A-PLC", "FC_UNCOMPILED", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        var planned = Snapshot.Load(plannedDir.Path);

        Assert.Equal(
            new[] { "~ Block: FC_CHANGED (changed)", "~ Block: FC_UNCOMPILED (changed; was not compiled (inconsistent))" },
            PlanStaleness.ChangedObjects(planned, "PLF-02A-PLC", current));
    }

    [Fact]
    public void Tag_changes_are_structured()
    {
        var source = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_b.xml") } });
        var target = TagSet.Read(new[] { new TableSource { Name = "Default tag table", Path = Fixtures.File("tags_a.xml") } });

        var changes = TagSetDiff.Changes(source, target);

        var stop = changes.Single(c => c.Name == "STOP");
        Assert.Equal(TagChangeKind.TagAdded, stop.Kind);
        Assert.Equal("Default tag table", stop.Table);
        Assert.Equal("%I0.2", stop.Address);
        Assert.Equal("Bool", stop.DataType);
        Assert.Empty(stop.Fields);
        Assert.Contains(changes, c => c.Kind == TagChangeKind.TagRemoved && c.Name == "TIMER_STOP");
        var start = changes.Single(c => c.Name == "START");
        Assert.Equal(TagChangeKind.TagChanged, start.Kind);
        Assert.Equal("%I0.1", start.Address);
        Assert.Equal(new[] { TagField.Address, TagField.Comment }, start.Fields);
        Assert.Contains(changes, c => c.Kind == TagChangeKind.ConstantAdded && c.Name == "MIN_HOOGTE" && c.Value == "0");
        var max = changes.Single(c => c.Name == "MAX_HOOGTE");
        Assert.Equal(TagChangeKind.ConstantChanged, max.Kind);
        Assert.Equal("2000", max.Value);
        Assert.Equal(new[] { "~ constant MAX_HOOGTE : value 1915 -> 2000" }, max.Lines());

        // The lines of the changes are the lines of the report.
        Assert.Equal(TagSetDiff.Describe(source, target), changes.SelectMany(c => c.Lines()));
    }

    [Fact]
    public void The_console_report_names_everything_that_will_happen()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"), (ObjectKind.Block, "", "FC_NEW", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "FC_TARGET_ONLY", "stl_a.xml")));
        SnapshotBuilder.SetNumber(root, "PLF-01A-PLC", "FC_NEW", 11);
        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var lines = PlanReport.ToConsoleLines(plan);

        Assert.Contains(lines, l => l.Contains("source PLF-01A-PLC") && l.Contains("1 target"));
        Assert.Contains(lines, l => l.Contains("replace") && l.Contains("FC_TEST"));
        Assert.Contains(lines, l => l.Contains("create") && l.Contains("FC_NEW"));
        Assert.Contains(lines, l => l.Contains("FC_TARGET_ONLY") && l.Contains("left untouched"));
        Assert.Contains(lines, l => l.Contains("nothing is deleted"));
        Assert.Contains(lines, l => l.Contains("not saved"));
    }

    [Fact]
    public void The_console_report_names_warnings_problems_and_what_needs_acceptance()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_NEW", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"), (ObjectKind.Block, "", "DB_LIJN", "db_a.xml")));
        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");
        Assert.True(plan.HasProblems);

        var lines = PlanReport.ToConsoleLines(plan);
        var text = string.Join("\n", lines);

        Assert.Contains("problem: FC_NEW: 'FC_NEW' would get number 10", text);
        Assert.Contains("problem: DB_LIJN: 'DB_LIJN' is protected and differs in structure", text);
        Assert.Contains("protected, never written: DB_LIJN", text);
        Assert.Contains("2 problems", text);
        Assert.Contains("sync refuses this plan", text);
        Assert.StartsWith("# Super Tia plan " + PlanId, PlanReport.ToMarkdown(plan));
    }

    [Fact]
    public void A_plan_id_or_plc_name_that_would_lead_out_of_the_backup_folder_is_refused()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "plan.json");
        const string hash = "\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\"";

        // The plan id and the PLC names become folder names under state\backups.
        File.WriteAllText(file, "{\"planId\": \"..\\\\..\\\\elsewhere\", \"sourcePlc\": \"PLF-01A-PLC\", \"projectPath\": \"D:\\\\p.ap18\", \"snapshotDir\": \"D:\\\\s\","
            + "\"targets\": [{\"plc\": \"PLF-02A-PLC\", \"fingerprint\": " + hash + "}]}");
        var error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("plan id", error.Message);

        File.WriteAllText(file, "{\"planId\": \"20261126-100000\", \"sourcePlc\": \"PLF-01A-PLC\", \"projectPath\": \"D:\\\\p.ap18\", \"snapshotDir\": \"D:\\\\s\","
            + "\"targets\": [{\"plc\": \"..\\\\..\\\\PLF-02A-PLC\", \"fingerprint\": " + hash + "}]}");
        error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("plain folder name", error.Message);

        // Relative project and snapshot paths would make the plan depend on the folder it is run from.
        File.WriteAllText(file, "{\"planId\": \"20261126-100000\", \"sourcePlc\": \"PLF-01A-PLC\", \"projectPath\": \"p.ap18\", \"snapshotDir\": \"D:\\\\s\","
            + "\"targets\": [{\"plc\": \"PLF-02A-PLC\", \"fingerprint\": " + hash + "}]}");
        error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("absolute paths", error.Message);
    }

    [Fact]
    public void A_tag_comment_change_alone_is_an_operation()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_comments.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "", "ALGEMEEN", "tags_comments.xml")));
        // Same tags and addresses; on 02A only the Dutch comment of the first timer differs.
        var other = SnapshotBuilder.Copy(dir.Path, "other.xml", Fixtures.File("tags_comments.xml"), text => text.Replace("Stop na stilstand", "Stopp na stilstand"));
        SnapshotBuilder.SetContent(root, "PLF-02A-PLC", "ALGEMEEN", other);

        var plan = Build(root, "PLF-01A-PLC", "PLF-02A-PLC");

        var op = Assert.Single(plan.Targets[0].Operations);
        Assert.Equal(PlanOperationKind.UpsertTag, op.Name == "TIMER_STILSTAND" ? op.Kind : PlanOperationKind.ImportBlock);
        Assert.Equal("TIMER_STILSTAND", op.Name);
        Assert.False(op.Create);
        Assert.Equal("ALGEMEEN", op.TargetTable);
    }
}
