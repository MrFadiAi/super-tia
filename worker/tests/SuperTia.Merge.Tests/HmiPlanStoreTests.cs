using SuperTia.Merge.Hmi;

namespace SuperTia.Merge.Tests;

public class HmiPlanStoreTests
{
    private const string Source = "PLF-01A-HMI_MTP700";

    private static HmiPlan APlan(string id)
    {
        var plan = HmiPlanBuilder.Build(HmiTestData.Project(), Source, id);
        plan.CreatedUtc = "2026-11-27T10:00:00Z";
        return plan;
    }

    private static HmiPlanTarget Target(HmiPlan plan, string hmi) => plan.Targets.Single(t => t.Hmi == hmi);

    [Fact]
    public void A_plan_is_saved_and_loaded_again_with_every_operation()
    {
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        var plan = APlan("20261127-100000");

        store.SavePlan(plan);

        var again = store.LoadPlan(plan.PlanId);
        Assert.Equal(plan.Source, again.Source);
        Assert.Equal(plan.ProjectPath, again.ProjectPath);
        Assert.Equal(plan.CreatedUtc, again.CreatedUtc);
        Assert.Equal(3, again.Targets.Count);
        // Two panels lack the internal tag: on both it is made.
        var made = again.Targets.SelectMany(t => t.Operations).Where(o => o.Create).ToList();
        Assert.Equal(2, made.Count);
        Assert.All(made, operation => Assert.Equal(HmiTagInfo.Internal, operation.Wanted.Connection));
        Assert.Equal(plan.Targets[0].Fingerprint, again.Targets[0].Fingerprint);
        Assert.Equal(plan.Targets[2].ConnectionsUsed, again.Targets[2].ConnectionsUsed);
        // The panel that is the same as the source has no operation; a made tag has no "before" in the file.
        Assert.Empty(again.Targets[0].Operations);
        Assert.Contains(again.Targets[1].Operations, operation => operation.Name == "T_INTERNAL");
        Assert.All(again.Targets.SelectMany(t => t.Operations), operation => Assert.Null(operation.Before));
    }

    [Fact]
    public void A_plan_id_is_a_time_and_never_one_that_exists()
    {
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        var first = store.NewPlanId();
        Assert.Matches(@"^\d{8}-\d{6}(-\d+)?$", first);

        var plan = APlan(first);
        store.SavePlan(plan);

        Assert.NotEqual(first, store.NewPlanId());
        Assert.Throws<InvalidDataException>(() => store.LoadPlan("19990101-000000"));
    }

    [Fact]
    public void A_journal_names_what_was_made_and_changed_and_is_saved_and_loaded()
    {
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        var plan = APlan("20261127-100000");
        var target = Target(plan, "PLF-03B-HMI_MTP700");

        var journal = HmiJournal.For(plan, target);

        Assert.Equal(plan.PlanId, journal.PlanId);
        Assert.Equal(plan.ProjectPath, journal.ProjectPath);
        Assert.Equal(plan.Source, journal.Source);
        Assert.Equal(target.Hmi, journal.Hmi);
        var entry = Assert.Single(journal.Entries);
        Assert.Equal("T_INTERNAL", entry.Name);
        Assert.True(entry.Created);
        Assert.Contains(entry.Changes, c => c.Property == "DataType" && c.Before == "" && c.After == "Bool");

        store.SaveJournal(journal);

        var again = store.LoadJournal(plan.PlanId, target.Hmi);
        Assert.Single(again.Entries);
        Assert.True(store.HasJournal(plan.PlanId, target.Hmi));
        Assert.False(store.HasJournal(plan.PlanId, "PLF-99Z-HMI_MTP700"));
    }

    [Fact]
    public void The_journal_of_a_changed_tag_holds_the_old_value_of_every_changed_property()
    {
        var reading = HmiTestData.Project();
        reading.Find("PLF-03B-HMI_MTP700")!.Tags.Single(t => t.Name == "TAG_B").AcquisitionCycle = "T1s";
        reading.Find("PLF-06A-HMI_MTP700")!.Tags.Single(t => t.Name == "TAG_B").AcquisitionCycle = "T1s";
        var plan = HmiPlanBuilder.Build(reading, Source, "20261127-100000");

        var journal = HmiJournal.For(plan, Target(plan, "PLF-03B-HMI_MTP700"));

        var changed = journal.Entries.Single(e => e.Name == "TAG_B");
        Assert.False(changed.Created);
        var record = Assert.Single(changed.Changes);
        Assert.Equal("AcquisitionCycle", record.Property);
        Assert.Equal("T1s", record.Before);
        Assert.Equal("T100ms", record.After);
    }

    [Fact]
    public void Earlier_copies_are_listed_newest_first_with_what_can_still_be_undone()
    {
        using var dir = new TempDir();
        var store = new HmiPlanStore(dir.Path);
        var older = APlan("20261126-090000");
        var newer = APlan("20261127-100000");
        store.SavePlan(older);
        store.SavePlan(newer);
        HmiJournal Journal(HmiPlan plan, string hmi) => HmiJournal.For(plan, Target(plan, hmi));
        // As the copy leaves the journals: every tag it wrote is Done.
        var synced = Journal(newer, "PLF-03B-HMI_MTP700");
        synced.SyncedUtc = "2026-11-27T10:01:00Z";
        foreach (var entry in synced.Entries) entry.Done = true;
        store.SaveJournal(synced);
        var undone = Journal(newer, "PLF-06A-HMI_MTP700");
        undone.SyncedUtc = "2026-11-27T10:01:00Z";
        undone.UndoneUtc = "2026-11-27T10:05:00Z";
        store.SaveJournal(undone);
        var putBack = Journal(newer, "PLF-02A-HMI_MTP700");
        putBack.PutBackUtc = "2026-11-27T10:01:30Z";
        store.SaveJournal(putBack);
        // A copy that was interrupted (TIA Portal closed) after it wrote one tag of a panel, and before it wrote anything to another.
        var interrupted = Journal(older, "PLF-03B-HMI_MTP700");
        interrupted.StartedUtc = "2026-11-26T09:00:10Z";
        interrupted.Entries[0].Done = true;
        store.SaveJournal(interrupted);
        var nothing = Journal(older, "PLF-06A-HMI_MTP700");
        nothing.StartedUtc = "2026-11-26T09:00:12Z";
        store.SaveJournal(nothing);

        var records = store.List(newer.ProjectPath);

        Assert.Equal(2, records.Count);
        Assert.Equal(newer.PlanId, records[0].PlanId);
        Assert.Equal(older.PlanId, records[1].PlanId);
        Assert.Equal(newer.Source, records[0].Source);
        Assert.Equal(newer.CreatedUtc, records[0].CreatedUtc);
        Assert.Equal(3, records[0].Targets.Count);
        Assert.True(records[0].Panels.Single(p => p.Hmi == "PLF-03B-HMI_MTP700").CanUndo);
        Assert.Contains("copied", records[0].Panels.Single(p => p.Hmi == "PLF-03B-HMI_MTP700").State);
        Assert.False(records[0].Panels.Single(p => p.Hmi == "PLF-06A-HMI_MTP700").CanUndo);
        Assert.Contains("undone", records[0].Panels.Single(p => p.Hmi == "PLF-06A-HMI_MTP700").State);
        Assert.False(records[0].Panels.Single(p => p.Hmi == "PLF-02A-HMI_MTP700").CanUndo);
        Assert.Contains("put back", records[0].Panels.Single(p => p.Hmi == "PLF-02A-HMI_MTP700").State);
        // What an interrupted copy wrote is in its journal, so it can be put back; a panel it wrote nothing to cannot.
        Assert.True(records[1].Panels.Single(p => p.Hmi == "PLF-03B-HMI_MTP700").CanUndo);
        Assert.Contains("interrupted", records[1].Panels.Single(p => p.Hmi == "PLF-03B-HMI_MTP700").State);
        Assert.Contains("did not finish", records[1].Panels.Single(p => p.Hmi == "PLF-03B-HMI_MTP700").State);
        Assert.False(records[1].Panels.Single(p => p.Hmi == "PLF-06A-HMI_MTP700").CanUndo);
        Assert.Contains("wrote nothing", records[1].Panels.Single(p => p.Hmi == "PLF-06A-HMI_MTP700").State);
        Assert.Empty(store.List(@"D:\Other.ap18"));
    }

    [Fact]
    public void The_name_of_a_panel_becomes_a_file_name()
    {
        Assert.Equal("PLF-01A-HMI_MTP700", HmiPlanStore.FileNameOf("PLF-01A-HMI_MTP700"));
        Assert.DoesNotContain(":", HmiPlanStore.FileNameOf("A:B/C\\D"));
        Assert.Equal("PLF-01A-HMI_MTP700.json", Path.GetFileName(new HmiPlanStore("state").JournalFile("20261127-100000", "PLF-01A-HMI_MTP700")));
    }
}
