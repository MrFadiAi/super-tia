using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Tests for what an independent review of the write path found (2026-11-26): errors a PLC already had, DBs
/// that change with a data type or an FB although the plan does not name them, and plan files edited by hand.
/// </summary>
public class ReviewFixTests
{
    private const string Hash8 = "\"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef\"";

    private const string PlanStart = "{\"planId\": \"20261126-100000\", \"sourcePlc\": \"PLF-01A-PLC\", \"projectPath\": \"D:\\\\p.ap18\", \"snapshotDir\": \"D:\\\\s\",";

    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    /// <summary>03A has two data types, one that uses another, a DB that uses them, an FB with an instance DB, and an FC that calls another FB.</summary>
    private static string Project(string root) => SnapshotBuilder.Build(root,
        PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Type, "", "UDT_B", "udt_a.xml"),
            (ObjectKind.Type, "", "UDT_C", "udt_a.xml"),
            (ObjectKind.Type, "", "UDT_A", "udt_uses_b.xml"),
            (ObjectKind.Block, "", "DB_INSTELLINGEN", "db_uses_udt.xml"),
            (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
            (ObjectKind.Block, "", "FB_TEST", "scl_a.xml"),
            (ObjectKind.Block, "", "FB_TEST_DB", "idb_test.xml"),
            (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));

    [Fact]
    public void A_db_changes_with_the_data_types_it_uses_also_through_other_data_types()
    {
        using var dir = new TempDir();
        var index = new ExportIndex(Snapshot.Load(Project(dir.Path)));

        // PLC data types are quoted in an export ("UDT_A"), also as the element type of an array.
        var throughAnotherType = Dependents.DbsUsingType(index, "PLF-02A-PLC", "UDT_B");
        Assert.Equal(new[] { "DB_INSTELLINGEN" }, throughAnotherType.Select(e => e.Name));
        // As the element type of an array, and the data type itself is not used by any DB.
        Assert.Equal(new[] { "DB_INSTELLINGEN" }, Dependents.DbsUsingType(index, "PLF-02A-PLC", "UDT_C").Select(e => e.Name));
        Assert.Empty(Dependents.DbsUsingType(index, "PLF-02A-PLC", "String"));
        Assert.Empty(Dependents.DbsUsingType(index, "PLF-02A-PLC", "Int"));
        Assert.Empty(Dependents.DbsUsingType(index, "PLF-99Z-PLC", "UDT_B"));
    }

    [Fact]
    public void The_instance_dbs_of_an_fb_and_the_objects_that_use_a_name_are_known()
    {
        using var dir = new TempDir();
        var index = new ExportIndex(Snapshot.Load(Project(dir.Path)));

        Assert.Equal(new[] { "FB_TEST_DB" }, Dependents.InstanceDbsOf(index, "PLF-02A-PLC", "FB_TEST").Select(e => e.Name));
        Assert.Empty(Dependents.InstanceDbsOf(index, "PLF-02A-PLC", "FB_TIM"));

        // An FB is used through its instance DBs; a called FB through the caller; a data type through the DB that uses it.
        Assert.Equal(new[] { "FB_TEST_DB" }, Dependents.UsersOf(index, "PLF-02A-PLC", "FB_TEST", isFb: true));
        Assert.Empty(Dependents.UsersOf(index, "PLF-02A-PLC", "FB_TEST", isFb: false));
        Assert.Equal(new[] { "FC_TEST" }, Dependents.UsersOf(index, "PLF-02A-PLC", "FB_TIM", isFb: false));
        Assert.Equal(new[] { "DB_INSTELLINGEN" }, Dependents.UsersOf(index, "PLF-02A-PLC", "UDT_A", isFb: false));
        // The object itself is never its own user, and a name nothing refers to has none.
        Assert.Empty(Dependents.UsersOf(index, "PLF-02A-PLC", "DB_INSTELLINGEN", isFb: false));
        Assert.Empty(Dependents.UsersOf(index, "PLF-02A-PLC", "FC_TEST", isFb: false));
    }

    [Fact]
    public void The_errors_a_change_adds_are_judged_by_their_texts_when_every_error_has_one()
    {
        // An error that replaced another one is seen: the number of errors stayed the same.
        var replaced = ErrorComparison.NewErrors(afterCount: 1, afterLines: new[] { "Network 8: block X missing" }, beforeCount: 1, beforeLines: new[] { "Network 3: tag Y missing" });
        Assert.Equal(new[] { "Network 8: block X missing" }, replaced);

        // Errors the PLC already had are not the change's, also when more of them appeared and others went.
        Assert.Empty(ErrorComparison.NewErrors(1, new[] { "Network 3: tag Y missing" }, 2, new[] { "Network 3: tag Y missing", "Network 5: tag Z missing" }));
        Assert.Equal(new[] { "Network 9: tag W missing" }, ErrorComparison.NewErrors(2, new[] { "Network 3: tag Y missing", "Network 9: tag W missing" }, 1, new[] { "Network 3: tag Y missing" }));
    }

    [Fact]
    public void Errors_without_a_text_are_counted()
    {
        // TIA Portal counts 3 errors, two of which have a text; the PLC had 1 before: 2 are new, and 2 lines say so.
        var newErrors = ErrorComparison.NewErrors(3, new[] { "Network 1: tag A missing", "Network 1: tag B missing" }, 1, new[] { "Network 1: tag A missing" });
        Assert.Equal(2, newErrors.Count);
        Assert.Contains("(an error without a text)", newErrors);
        Assert.Equal(new[] { "(an error without a text)", "(an error without a text)" }, ErrorComparison.NewErrors(2, Array.Empty<string>(), 0, Array.Empty<string>()));
        // Fewer errors than before is never an added one.
        Assert.Empty(ErrorComparison.NewErrors(0, Array.Empty<string>(), 2, new[] { "a", "b" }));
    }

    [Fact]
    public void A_replaced_data_type_names_the_dbs_that_change_with_it()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Type, "", "UDT_A", "udt_b.xml"),
                (ObjectKind.Block, "", "DB_INSTELLINGEN", "db_uses_udt.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Type, "", "UDT_A", "udt_uses_b.xml"),
                (ObjectKind.Block, "", "DB_INSTELLINGEN", "db_uses_udt.xml")));
        var snapshot = Snapshot.Load(root);

        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", "20261126-100000");

        var warning = Assert.Single(plan.Targets[0].Warnings);
        Assert.Equal(PlanWarningKind.ValueChange, warning.Kind);
        Assert.Equal("UDT_A", warning.ObjectName);
        Assert.Contains("1 DB of the target uses it (DB_INSTELLINGEN)", warning.Message);
        Assert.Contains("lose their start value", warning.Message);
        Assert.Contains("rollback restores these DBs", warning.Message);
    }

    [Fact]
    public void A_db_that_cannot_be_exported_blocks_a_plan_that_replaces_a_data_type()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Type, "", "UDT_A", "udt_b.xml"), (ObjectKind.Block, "", "FC_NEW", "stl_a.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Type, "", "UDT_A", "udt_a.xml"), (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
                (ObjectKind.Block, "", "DB_OLD", "db_a.xml")));
        // The target has a DB that cannot be exported (not compiled); FC_TEST is number 10 like the new block.
        SnapshotBuilder.SetNumber(root, "PLF-01A-PLC", "FC_NEW", 11);
        SnapshotBuilder.SetStatus(root, "PLF-02A-PLC", "DB_OLD", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        var snapshot = Snapshot.Load(root);

        var withType = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", "20261126-100000");
        var problem = Assert.Single(withType.Targets[0].Problems, p => p.ObjectName == "DB_OLD");
        Assert.Equal(PlanProblemKind.TargetNotExportable, problem.Kind);
        Assert.Contains("cannot be exported", problem.Message);
        Assert.Contains("no backup for a rollback", problem.Message);

        // Without a replaced data type or FB the DB cannot change with the plan.
        var blocksOnly = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), new[] { "FC_*" }, @"D:\Proj\Test.ap18", "20261126-100000");
        Assert.Empty(blocksOnly.Targets[0].Problems);
    }

    [Fact]
    public void A_new_tag_goes_to_the_table_the_target_already_has_even_when_it_is_in_another_group()
    {
        using var dir = new TempDir();
        var plan = PlanBuilder.Build(Snapshot.Load(SnapshotBuilder.Build(dir.Path,
                PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
                PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.TagTable, "TAGS", "Default tag table", "tags_a.xml")))),
            "PLF-01A-PLC", new[] { new PlcInfo { Plc = "PLF-02A-PLC", Family = "platform" } }, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", "20261126-100000");

        var stop = plan.Targets[0].Operations.Single(o => o.Name == "STOP");
        Assert.True(stop.Create);
        Assert.Equal("TAGS/Default tag table", stop.TargetGroupPath);
        Assert.Equal("Default tag table", stop.TargetTable);
        Assert.Equal("", stop.TargetHash);
    }

    [Fact]
    public void The_plan_says_among_how_many_plcs_versions_are_compared()
    {
        using var dir = new TempDir();
        var root = SnapshotBuilder.Build(dir.Path,
            PlcSpec.Create("PLF-01A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")),
            PlcSpec.Create("PLF-03A-PLC", "platform", (ObjectKind.Block, "", "FC_TEST", "stl_a.xml")));
        var snapshot = Snapshot.Load(root);
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", "20261126-100000");

        Assert.Equal(3, plan.FamilyPlcsInSnapshot);
        Assert.Contains(PlanReport.ToConsoleLines(plan), l => l == "Versions are compared among the 3 PLCs of the family that the snapshot holds.");
    }

    [Fact]
    public void A_plan_file_with_null_texts_or_a_plc_twice_is_refused_not_crashed()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "plan.json");

        File.WriteAllText(file, PlanStart
            + "\"targets\": [{\"plc\": \"PLF-02A-PLC\", \"fingerprint\": " + Hash8 + ", \"operations\": [null, {\"kind\": \"importBlock\", \"name\": null, \"sourceHash\": " + Hash8 + "}]}]}");
        var error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("incomplete operation", error.Message);

        File.WriteAllText(file, PlanStart
            + "\"targets\": [{\"plc\": \"PLF-02A-PLC\", \"fingerprint\": " + Hash8 + "}, {\"plc\": \"plf-02a-plc\", \"fingerprint\": " + Hash8 + "}]}");
        error = Assert.Throws<InvalidDataException>(() => PlanFile.Read(file));
        Assert.Contains("named twice", error.Message);

        File.WriteAllText(file, PlanStart + "\"targets\": null}");
        var empty = PlanFile.Read(file);
        Assert.Empty(empty.Targets);
        Assert.Empty(empty.Only ?? new List<string>());
    }

    [Fact]
    public void A_journal_round_trips_what_a_rollback_and_a_later_plan_need_to_know()
    {
        using var dir = new TempDir();
        var journal = new BackupJournal
        {
            PlanId = "20261126-100000", Plc = "PLF-03B-PLC", SyncedUtc = "2026-11-26T10:01:00Z",
            ErrorsBeforeSync = 2, ErrorsBeforeSyncLines = { "Network 1: tag A missing", "Network 1: tag B missing" },
            CreatedContainers = { new CreatedContainer("TagTable", "", "TIAMERGE_TAGS") { RollbackDone = true } }
        };
        journal.Entries.Add(new BackupEntry
        {
            Kind = PlanOperationKind.ImportBlock, Name = "FB_PULSMETING_DB", BlockType = "InstanceDB", Indirect = true, DependsOn = "FB_PULSMETING",
            File = "dependent/03-FB_PULSMETING_DB.xml", HashBefore = new string('a', 64)
        });
        journal.Entries.Add(new BackupEntry
        {
            Kind = PlanOperationKind.ImportBlock, Name = "FB_PULSMETING", BlockType = "FB", Applied = true, RollbackDone = true,
            File = "blocks/01-FB_PULSMETING.xml", HashAfter = new string('b', 64), HashRestored = new string('c', 64)
        });
        journal.Save(BackupJournal.Folder(dir.Path, journal.PlanId, journal.Plc));

        var loaded = BackupJournal.Load(BackupJournal.Folder(dir.Path, journal.PlanId, journal.Plc));

        Assert.Equal(2, loaded.ErrorsBeforeSync);
        Assert.Equal(2, loaded.ErrorsBeforeSyncLines.Count);
        Assert.True(loaded.CreatedContainers[0].RollbackDone);
        var instanceDb = loaded.Entries[0];
        Assert.True(instanceDb.Indirect);
        Assert.Equal("FB_PULSMETING", instanceDb.DependsOn);
        Assert.True(instanceDb.IsFile);
        Assert.False(instanceDb.Applied);
        var fb = loaded.Entries[1];
        Assert.Equal("FB", fb.BlockType);
        Assert.True(fb.Applied);
        Assert.True(fb.RollbackDone);
        Assert.Equal(new string('c', 64), fb.HashRestored);
        Assert.Equal("dependent/03-FB_PULSMETING_DB.xml", instanceDb.File);
    }

    [Fact]
    public void The_report_names_a_plc_that_was_skipped_and_the_rollback_is_a_success_when_nothing_is_left()
    {
        var report = new SyncReport { PlanId = "20261126-100000" };
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.RolledBack, Message = "rolled back with the rollback command." });
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-03A-PLC", State = PlcSyncState.Skipped, Message = "no backup of a sync was found; nothing to roll back." });

        Assert.Contains(SyncReportText.ToConsoleLines(report, "Super Tia rollback of plan 20261126-100000"), l => l == "PLF-03A-PLC: skipped. no backup of a sync was found; nothing to roll back.");
        Assert.True(report.NothingLeftToFix);
        Assert.False(report.AllSucceeded);

        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-03B-PLC", State = PlcSyncState.Stopped, Message = "not rolled back: something changed after the sync." });
        Assert.False(report.NothingLeftToFix);
    }
}
