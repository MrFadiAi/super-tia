using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;
using SuperTia.Merge.Window;
using Xunit;

namespace SuperTia.Merge.Tests;

/// <summary>
/// When a plan replaces a PLC data type, a compile adapts the blocks that use it to the changed type and gives them new
/// dates on every PLC at its own time. TIA Portal's compare then calls them different after the copy although nothing in
/// them differs (measured on the project copy). The plan copies them again the way TIA Portal copies, which makes the
/// compare say identical.
/// </summary>
public class CopyAgainForTypesTests
{
    private const string PlanId = "20261127-010000";

    private static FamilyConfig Family(params string[] protectedObjects) =>
        new() { Name = "platform", PlcNamePattern = "^PLF", Protected = protectedObjects.ToList() };

    /// <summary>
    /// 01A and 02A have the type UDT_A, which uses UDT_B, and the global DB DB_INSTELLINGEN, which uses UDT_A. On 02A,
    /// UDT_B is the version without the Int member; on 01A it has it.
    /// </summary>
    private static string Project(string root, string targetDb = "db_uses_udt.xml", string targetDbGroup = "", bool targetHasType = true) =>
        SnapshotBuilder.Build(root,
            PlcSpec.Create("PLF-01A-PLC", "platform",
                (ObjectKind.Type, "", "UDT_B", "udt_b.xml"),
                (ObjectKind.Type, "", "UDT_A", "udt_uses_b.xml"),
                (ObjectKind.Block, "", "DB_INSTELLINGEN", "db_uses_udt.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                targetHasType ? (ObjectKind.Type, "", "UDT_B", "udt_a.xml") : (ObjectKind.Block, "", "FC_FILLER", "stl_a.xml"),
                (ObjectKind.Type, "", "UDT_A", "udt_uses_b.xml"),
                (ObjectKind.Block, targetDbGroup, "DB_INSTELLINGEN", targetDb)));

    private static SyncPlan Plan(string root, FamilyConfig family, string[]? only = null)
    {
        var snapshot = Snapshot.Load(Project(root));
        return PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, family, only ?? Array.Empty<string>(), snapshot.ProjectPath, PlanId);
    }

    [Fact]
    public void The_type_that_uses_the_replaced_type_and_the_DB_that_uses_it_are_copied_again()
    {
        using var dir = new TempDir();
        var plan = Plan(Path.Combine(dir.Path, "snap"), Family());

        var operations = Assert.Single(plan.Targets).Operations;
        Assert.Equal(new[] { "UDT_A", "UDT_B", "DB_INSTELLINGEN" }, operations.Select(o => o.Name));
        var replaced = operations.Single(o => o.Name == "UDT_B");
        Assert.False(replaced.Same);
        Assert.Equal("", replaced.SameBecause);
        foreach (var name in new[] { "UDT_A", "DB_INSTELLINGEN" })
        {
            var again = operations.Single(o => o.Name == name);
            Assert.True(again.Same);
            Assert.Equal("UDT_B", again.SameBecause);
            Assert.False(again.Create);
            Assert.Empty(again.Changes);
            Assert.Equal(again.SourceHash, again.TargetHash);
        }
        Assert.Equal(PlanOperationKind.ImportType, operations.Single(o => o.Name == "UDT_A").Kind);
        Assert.Equal(PlanOperationKind.ImportBlock, operations.Single(o => o.Name == "DB_INSTELLINGEN").Kind);
    }

    [Fact]
    public void They_are_left_out_when_the_target_has_another_version_of_them_or_them_in_another_group_or_when_they_are_protected()
    {
        using var dir = new TempDir();
        string[] names(SyncPlan plan) => Assert.Single(plan.Targets).Operations.Select(o => o.Name).ToArray();

        // Another version of the DB on the target: the plan replaces it like any other object; it is not "copied again".
        var otherSnapshot = Snapshot.Load(Project(Path.Combine(dir.Path, "other"), targetDb: "db_b.xml"));
        var otherVersion = PlanBuilder.Build(otherSnapshot, "PLF-01A-PLC", new[] { otherSnapshot.Plcs[1] }, Family(), new[] { "UDT_B", "DB_INSTELLINGEN" },
            otherSnapshot.ProjectPath, PlanId);
        Assert.Equal(new[] { "UDT_A", "UDT_B", "DB_INSTELLINGEN" }, names(otherVersion));
        Assert.False(Assert.Single(otherVersion.Targets).Operations.Single(o => o.Name == "DB_INSTELLINGEN").Same);
        // The DB in another group on the target: left out, as for every object that is only copied again.
        var groupSnapshot = Snapshot.Load(Project(Path.Combine(dir.Path, "group"), targetDbGroup: "G1"));
        var otherGroup = PlanBuilder.Build(groupSnapshot, "PLF-01A-PLC", new[] { groupSnapshot.Plcs[1] }, Family(), new[] { "UDT_B" }, groupSnapshot.ProjectPath, PlanId);
        var groupOperations = Assert.Single(otherGroup.Targets).Operations;
        Assert.Contains(groupOperations, o => o.Name == "UDT_A" && o.Same && o.SameBecause == "UDT_B");
        Assert.DoesNotContain(groupOperations, o => o.Name == "DB_INSTELLINGEN" && o.Same);
        // Protected: never touched.
        var protectedDb = Plan(Path.Combine(dir.Path, "protected"), Family("DB_INSTELLINGEN"), new[] { "UDT_B" });
        Assert.Equal(new[] { "UDT_A", "UDT_B" }, names(protectedDb));
    }

    [Fact]
    public void A_type_the_target_does_not_have_yet_is_created_and_nothing_is_copied_again_for_it()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Project(Path.Combine(dir.Path, "snap"), targetHasType: false));
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), new[] { "UDT_B" }, snapshot.ProjectPath, PlanId);

        var created = Assert.Single(Assert.Single(plan.Targets).Operations);
        Assert.Equal("UDT_B", created.Name);
        Assert.True(created.Create);
        Assert.False(created.Same);
    }

    [Fact]
    public void They_belong_to_the_type_whatever_was_asked_for_and_come_only_with_the_type()
    {
        using var dir = new TempDir();

        // Only the type was asked for: what uses it is copied again too.
        var onlyType = Plan(Path.Combine(dir.Path, "a"), Family(), new[] { "UDT_B" });
        Assert.Equal(new[] { "UDT_A", "UDT_B", "DB_INSTELLINGEN" }, Assert.Single(onlyType.Targets).Operations.Select(o => o.Name));
        // Without the type in the plan nothing is copied again: the DB and UDT_A are the same on both PLCs.
        var onlyDb = Plan(Path.Combine(dir.Path, "b"), Family(), new[] { "DB_INSTELLINGEN", "UDT_A" });
        Assert.Empty(Assert.Single(onlyDb.Targets).Operations);
    }

    [Fact]
    public void A_name_that_must_not_be_copied_again_is_left_out()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Project(Path.Combine(dir.Path, "snap")));

        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), new[] { "UDT_B" }, snapshot.ProjectPath, PlanId,
            notAgain: new[] { "DB_INSTELLINGEN" });

        Assert.Equal(new[] { "UDT_A", "UDT_B" }, Assert.Single(plan.Targets).Operations.Select(o => o.Name));
    }

    [Fact]
    public void In_the_window_the_object_that_uses_the_type_is_listed_ticked_and_leaves_the_plan_when_he_unticks_it()
    {
        using var dir = new TempDir();
        using var rig = new WindowFlowTests.Rig(root => Project(Path.Combine(root, "snap")));
        var flow = WindowFlowTests.ToReview(rig);
        IEnumerable<PlanOperation> operations() => flow.Overview!.Plan.Targets.SelectMany(t => t.Operations);

        // It differs in nothing, but it is in the list, ticked, and says why it is copied.
        var db = flow.Object("DB_INSTELLINGEN");
        Assert.NotNull(db);
        Assert.True(db.Same);
        Assert.Equal("UDT_B", db.SameBecause);
        Assert.True(flow.IsTicked("DB_INSTELLINGEN"));
        Assert.Contains(operations(), o => o.Name == "DB_INSTELLINGEN" && o.Same);

        flow.ToggleObject("DB_INSTELLINGEN", false);
        Assert.DoesNotContain(operations(), o => o.Name == "DB_INSTELLINGEN");
        // The data type itself is still copied, and the object stays in the list so that he can tick it again.
        Assert.Contains(operations(), o => o.Name == "UDT_B" && !o.Same);
        Assert.NotNull(flow.Object("DB_INSTELLINGEN"));

        flow.ToggleObject("DB_INSTELLINGEN", true);
        Assert.Contains(operations(), o => o.Name == "DB_INSTELLINGEN" && o.Same);
    }

    [Fact]
    public void The_report_and_the_window_say_why_they_are_copied_again()
    {
        using var dir = new TempDir();
        var plan = Plan(Path.Combine(dir.Path, "snap"), Family(), new[] { "UDT_B" });

        // The plan file keeps the reason, and the journal of the copy says that the object was only copied again
        // (the undo leaves such an object as it is).
        var file = Path.Combine(dir.Path, "plan.json");
        PlanFile.Write(plan, file);
        Assert.Equal("UDT_B", PlanFile.Read(file).Targets[0].Operations.Single(o => o.Name == "DB_INSTELLINGEN").SameBecause);
        var folder = Path.Combine(dir.Path, "backups", PlanId, "PLF-02A-PLC");
        var journal = new BackupJournal { PlanId = PlanId, Plc = "PLF-02A-PLC", SyncedUtc = "2026-11-27T01:00:00Z" };
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "DB_INSTELLINGEN", Same = true, CopiedLikeTiaPortal = true, HashAfter = "a" });
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportType, Name = "UDT_B", HashAfter = "b" });
        journal.Save(folder);
        var read = BackupJournal.Load(folder);
        Assert.True(read.Entries[0].Same);
        Assert.False(read.Entries[1].Same);

        var all = string.Join(" | ", PlanReport.ToConsoleLines(plan));
        Assert.Contains("copy again DB_INSTELLINGEN", all);
        Assert.Contains("(already the same; it uses the PLC data type UDT_B that is replaced: copied again so that TIA Portal's compare shows it as identical)", all);
        Assert.Contains("2 operations of them copy an object again that is already the same", all);

        var db = CopyObjects.Of(plan).Single(o => o.Name == "DB_INSTELLINGEN");
        Assert.True(db.Same);
        Assert.Equal("UDT_B", db.SameBecause);
        Assert.Equal("", CopyObjects.Of(plan).Single(o => o.Name == "UDT_B").SameBecause);
    }

    [Fact]
    public void A_ruled_out_object_is_not_copied_again_because_of_a_data_type()
    {
        // The window is started with a rule for the DB, in its settings file.
        using var rig = new WindowFlowTests.RuledRig(root => Project(Path.Combine(root, "snap")), ("PLF-01A-PLC", new[] { "DB_INSTELLINGEN" }));
        var flow = WindowFlowTests.ToReview(rig.Rig);
        IEnumerable<PlanOperation> operations() => flow.Overview!.Plan.Targets.SelectMany(t => t.Operations);

        // The DB stays in the list, ticked off: he can tick it for one copy.
        Assert.NotNull(flow.Object("DB_INSTELLINGEN"));
        Assert.False(flow.IsTicked("DB_INSTELLINGEN"));
        // The data type itself is copied; the DB is not copied again for it.
        Assert.Contains(operations(), o => o.Name == "UDT_B" && !o.Same);
        Assert.DoesNotContain(operations(), o => o.Name == "DB_INSTELLINGEN");

        flow.ToggleObject("DB_INSTELLINGEN", true);
        Assert.Contains(operations(), o => o.Name == "DB_INSTELLINGEN" && o.Same);

        // Ticked off again, as the rule has it: the plan the engine gets for the copy leaves it out, and copies the type.
        flow.ToggleObject("DB_INSTELLINGEN", false);
        flow.SetValueChecked(true);
        Assert.True(flow.ConfirmCopy(), flow.CopyRefusal + " / " + flow.Error);
        var copied = rig.Engine.Copied.Single().Targets.SelectMany(t => t.Operations).ToList();
        Assert.Contains(copied, o => o.Name == "UDT_B" && !o.Same);
        Assert.DoesNotContain(copied, o => o.Name == "DB_INSTELLINGEN");
    }
}
