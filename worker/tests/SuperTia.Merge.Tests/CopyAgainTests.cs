using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Objects that a target already has in the same form, but got from TiaMerge by an import: TIA Portal's compare
/// shows them as "different". The plan copies them again, so that the compare shows them as identical.
/// </summary>
public class CopyAgainTests
{
    private const string PlanId = "20261126-100000";

    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    /// <summary>
    /// 01A and 02A have the same objects. On 02A, FC_TEST and UDT_TEST were written by an import, FC_NATIVE the way
    /// TIA Portal copies, FC_HAND never by TiaMerge; FC_DIFF is different.
    /// </summary>
    private static string Same(string root) => SnapshotBuilder.Build(root,
        PlcSpec.Create("PLF-01A-PLC", "platform",
            (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
            (ObjectKind.Block, "", "FC_HAND", "stl_b.xml"),
            (ObjectKind.Block, "", "FC_NATIVE", "stl_b.xml"),
            (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
            (ObjectKind.Type, "", "UDT_TEST", "udt_b.xml"),
            (ObjectKind.Block, "", "FC_DIFF", "stl_a.xml")),
        PlcSpec.Create("PLF-02A-PLC", "platform",
            (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
            (ObjectKind.Block, "", "FC_HAND", "stl_b.xml"),
            (ObjectKind.Block, "", "FC_NATIVE", "stl_b.xml"),
            (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
            (ObjectKind.Type, "", "UDT_TEST", "udt_b.xml"),
            (ObjectKind.Block, "", "FC_DIFF", "stl_b.xml")));

    /// <summary>What earlier syncs wrote to 02A, as their journals under the backup folder tell.</summary>
    private static JournalImportHistory History(string backups, Snapshot snapshot)
    {
        var journal = new BackupJournal { PlanId = "20261125-220000", Plc = "PLF-02A-PLC", SyncedUtc = "2026-11-25T22:01:00Z" };
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_TEST", HashAfter = Hash(snapshot, "FC_TEST") });
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportType, Name = "UDT_TEST", HashAfter = Hash(snapshot, "UDT_TEST") });
        journal.Entries.Add(new BackupEntry { Kind = PlanOperationKind.ImportBlock, Name = "FC_NATIVE", HashAfter = Hash(snapshot, "FC_NATIVE"), CopiedLikeTiaPortal = true });
        journal.Save(BackupJournal.Folder(backups, journal.PlanId, journal.Plc));
        return new JournalImportHistory(backups);
    }

    private static string Hash(Snapshot snapshot, string name) =>
        snapshot.EntriesOf("PLF-02A-PLC").First(e => e.Name == name).EqualityHash;

    [Fact]
    public void What_an_import_wrote_in_the_same_form_is_copied_again_and_nothing_else_is()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "snap");
        var backups = Path.Combine(dir.Path, "backups");
        var snapshot = Snapshot.Load(Same(root));

        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), snapshot.ProjectPath, PlanId, History(backups, snapshot));

        var target = Assert.Single(plan.Targets);
        Assert.Equal(new[] { "UDT_TEST", "FC_DIFF", "FC_TEST" }, target.Operations.Select(o => o.Name));
        var again = target.Operations.Single(o => o.Name == "FC_TEST");
        Assert.True(again.Same);
        Assert.False(again.Create);
        Assert.Empty(again.Changes);
        Assert.Equal(again.SourceHash, again.TargetHash);
        Assert.True(target.Operations.Single(o => o.Name == "UDT_TEST").Same);
        // A different object is a normal operation; protected objects and objects TiaMerge never wrote are not in the plan.
        Assert.False(target.Operations.Single(o => o.Name == "FC_DIFF").Same);
        Assert.NotEmpty(target.Operations.Single(o => o.Name == "FC_DIFF").Changes);
        Assert.DoesNotContain(target.Operations, o => o.Name == "FC_HAND" || o.Name == "DB_LIJN");
        // An object that changes nothing needs no warning and makes no problem.
        Assert.DoesNotContain(target.Warnings, w => w.ObjectName == "FC_TEST" || w.ObjectName == "UDT_TEST");
        Assert.Empty(target.Problems);
    }

    [Fact]
    public void An_object_written_the_way_tia_portal_copies_is_not_copied_again()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "snap");
        var backups = Path.Combine(dir.Path, "backups");
        var snapshot = Snapshot.Load(Same(root));
        var history = History(backups, snapshot);

        // The history tells the two apart: both versions are TiaMerge's, only one came from an import.
        Assert.True(history.WasImported("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_NATIVE", Hash(snapshot, "FC_NATIVE")));
        Assert.False(history.WasWrittenByImport("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_NATIVE", Hash(snapshot, "FC_NATIVE")));
        Assert.True(history.WasWrittenByImport("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", Hash(snapshot, "FC_TEST")));
        Assert.False(history.WasWrittenByImport("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_HAND", Hash(snapshot, "FC_HAND")));
        Assert.False(new NoImportHistory().WasWrittenByImport("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_TEST", Hash(snapshot, "FC_TEST")));
    }

    [Fact]
    public void Without_a_history_of_imports_and_when_asked_for_nothing_is_copied_again()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "snap");
        var backups = Path.Combine(dir.Path, "backups");
        var snapshot = Snapshot.Load(Same(root));
        var history = History(backups, snapshot);

        var withoutHistory = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), snapshot.ProjectPath, PlanId);
        Assert.Equal(new[] { "FC_DIFF" }, Assert.Single(withoutHistory.Targets).Operations.Select(o => o.Name));

        var asked = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), snapshot.ProjectPath, PlanId, history, copyAgain: false);
        Assert.Equal(new[] { "FC_DIFF" }, Assert.Single(asked.Targets).Operations.Select(o => o.Name));

        // The object filter counts for them too.
        var filtered = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), new[] { "FC_DIFF" }, snapshot.ProjectPath, PlanId, history);
        Assert.Equal(new[] { "FC_DIFF" }, Assert.Single(filtered.Targets).Operations.Select(o => o.Name));
    }

    [Fact]
    public void After_an_undo_the_restored_object_is_one_an_import_wrote_again()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "snap");
        var backups = Path.Combine(dir.Path, "backups");
        var snapshot = Snapshot.Load(Same(root));
        var hash = Hash(snapshot, "FC_NATIVE");

        // The sync copied FC_NATIVE the way TIA Portal copies: nothing to copy again.
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), snapshot.ProjectPath, PlanId, History(backups, snapshot));
        Assert.DoesNotContain(Assert.Single(plan.Targets).Operations, o => o.Name == "FC_NATIVE");

        // The undo restores it from its backup, which is an import. The journal of the sync then says so
        // (the rollback of the engine clears the flag when it restores the file), and the next plan copies it again.
        var folder = BackupJournal.Folder(backups, "20261125-220000", "PLF-02A-PLC");
        var journal = BackupJournal.Load(folder);
        journal.RolledBackUtc = "2026-11-25T23:00:00Z";
        var restored = journal.Entries.Single(e => e.Name == "FC_NATIVE");
        restored.HashRestored = hash;
        restored.RollbackDone = true;
        restored.CopiedLikeTiaPortal = false;
        journal.Save(folder);
        var history = new JournalImportHistory(backups);
        Assert.True(history.WasWrittenByImport("PLF-02A-PLC", PlanOperationKind.ImportBlock, "FC_NATIVE", hash));

        var next = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), snapshot.ProjectPath, PlanId, history);
        Assert.True(Assert.Single(Assert.Single(next.Targets).Operations.Where(o => o.Name == "FC_NATIVE")).Same);
    }

    [Fact]
    public void The_plan_file_and_the_report_say_what_is_copied_again()
    {
        using var dir = new TempDir();
        var root = Path.Combine(dir.Path, "snap");
        var backups = Path.Combine(dir.Path, "backups");
        var snapshot = Snapshot.Load(Same(root));
        var plan = PlanBuilder.Build(snapshot, "PLF-01A-PLC", new[] { snapshot.Plcs[1] }, Family(), Array.Empty<string>(), snapshot.ProjectPath, PlanId, History(backups, snapshot));

        var file = Path.Combine(dir.Path, "plan.json");
        PlanFile.Write(plan, file);
        var read = PlanFile.Read(file);
        Assert.Equal(new[] { true, false, true }, read.Targets[0].Operations.Select(o => o.Same));

        var lines = PlanReport.ToConsoleLines(plan);
        var all = string.Join(" | ", lines);
        Assert.True(lines.Any(line => line.Contains("2 operations of them copy an object again that is already the same, so that TIA Portal's compare shows it as identical")), all);
        Assert.True(lines.Any(line => line.StartsWith("  copy again FC_TEST") && line.EndsWith("(already the same; TIA Portal's compare will show it as identical)")), all);
        Assert.True(lines.Any(line => line.StartsWith("  replace    FC_DIFF")), all);
    }
}
