using SuperTia.Merge.Model;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>
/// Compiling one PLC from the roll-out (win.compile), and the question before a PLC whose objects cannot all be
/// read is used as the one with the change (win.pick_confirmation, win.pick with acceptNotCompiled).
/// </summary>
public partial class WindowFlowTests
{
    private const string SourcePlc = "PLF-01A-PLC";

    [Fact]
    public void Compiling_a_blocked_PLC_reads_again_and_it_becomes_the_source()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rig.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();

        // The PLC with the unreadable object is a candidate that cannot be the one with the change.
        var blocked = flow.Candidates.Single(c => c.Plc == SourcePlc);
        Assert.True(blocked.CannotBeSource);
        Assert.Equal(1, blocked.NotCompiled);
        Assert.Null(flow.Source);

        // Compile it from Super Tia: the engine compiles, the reading takes over what matches and exports the missing object.
        using var dir2 = new TempDir();
        var compiled = WindowRulesTests.Project(dir2.Path);
        rig.Engine.CompileOutcomeOf = _ =>
        {
            rig.Engine.SnapshotOf = () => Snapshot.Load(compiled);
            return new PlcCompileReport { State = "Success" };
        };
        flow.CompileAndRead(SourcePlc);

        Assert.Equal(new[] { SourcePlc }, rig.Engine.Compiled);
        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Equal("", flow.Error);
        Assert.Equal(0, flow.Candidates.Single(c => c.Plc == SourcePlc).NotCompiled);
        // The window proposes the PLC as the one with the change again.
        Assert.Equal(SourcePlc, flow.Source?.Plc);
    }

    [Fact]
    public void A_compile_with_errors_keeps_the_pick_screen_and_names_the_errors()
    {
        using var dir = new TempDir();
        using var rigo = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rigo.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rigo.Flow;
        flow.Search();
        flow.Read();
        rigo.Engine.CompileOutcomeOf = _ => new PlcCompileReport
        {
            State = "Error", Errors = 2, Warnings = 1, Messages = new[] { "FC_X: undeclared identifier" }
        };
        flow.CompileAndRead(SourcePlc);

        Assert.Equal(new[] { SourcePlc }, rigo.Engine.Compiled);
        // The compile with errors is an outcome, not a fault: the Pick screen keeps the diagnostics in its notice.
        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Equal("", flow.Error);
        Assert.Contains(SourcePlc, flow.Notice);
        Assert.Contains("2 errors and 1 warning", flow.Notice);
        Assert.Contains("FC_X: undeclared identifier", flow.Notice);
        // Nothing was read again: the compile did not make the PLC readable.
        Assert.Equal(5, rigo.Engine.ProgressCalls);
    }

    [Fact]
    public void Using_a_not_compiled_PLC_takes_a_confirmation_and_leaves_the_unreadable_objects_out()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rig.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();

        // Without the acceptance, a click refuses with the reason.
        flow.Pick(SourcePlc);
        Assert.Contains("not compiled", flow.Error);
        Assert.Null(flow.Source);

        // The question names the count and what is left out.
        var question = flow.PickConfirmation(SourcePlc);
        Assert.Contains(SourcePlc, question.Title);
        Assert.Contains("1 object", question.Text);
        Assert.Contains("left out of this copy", question.Text);
        Assert.Equal("Use this PLC anyway", question.YesButton);

        // With the acceptance: the PLC is the one with the change, the plan leaves the unreadable object out.
        flow.Pick(SourcePlc, acceptNotCompiled: true);
        Assert.Equal(SourcePlc, flow.Source?.Plc);
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        flow.SetValueChecked(true);
        Assert.Null(flow.CopyRefusal);
        Assert.True(flow.CanCopy);
        Assert.Contains("left out of this copy", flow.AcceptedNotCompiledText);
        Assert.DoesNotContain(flow.Overview!.Problems, p => p.Contains("HOOFDPROGRAMMA"));
    }

    [Fact]
    public void The_acceptance_does_not_cover_a_target_that_cannot_be_read()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rig.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        SnapshotBuilder.SetStatus(rig.SnapshotDir, "PLF-02A-PLC", "FC_MYC", ExportStatus.Failed, "the export failed");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.Pick(SourcePlc, acceptNotCompiled: true);
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        flow.SetValueChecked(true);
        // The unreadable object of the SOURCE is left out (he accepted that); the unreadable object of the
        // TARGET still blocks: there would be no backup of the version that is there now.
        var row = flow.TargetRows.Single(t => t.Plc == "PLF-02A-PLC");
        Assert.Contains("FC_MYC", row.ProblemObjects);
        Assert.DoesNotContain(flow.TargetRows.SelectMany(t => t.ProblemObjects), n => n == "HOOFDPROGRAMMA");
        // The problem takes only that PLC out of the copy (it cannot be ticked); the rest can still get it.
        Assert.False(row.Ticked);
        Assert.False(row.CanTick);
        Assert.Null(flow.CopyRefusal);
        Assert.True(flow.CanCopy);
    }

    [Fact]
    public void Read_again_keeps_the_acceptance_of_the_same_PLC_with_the_change()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rig.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.Pick(SourcePlc, acceptNotCompiled: true);
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        flow.ReadAgain();
        // The same PLC is the one with the change, with the acceptance, on the review.
        Assert.Equal(WindowState.Review, flow.State);
        Assert.Equal(SourcePlc, flow.Source?.Plc);
        flow.SetValueChecked(true);
        Assert.Null(flow.CopyRefusal);
        Assert.Contains("left out of this copy", flow.AcceptedNotCompiledText);
    }

    [Fact]
    public void A_compile_that_fails_without_counting_errors_is_still_a_failure()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rig.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        // A compile that throws per PLC is reported with State "Error" but no counted errors (the shape of
        // CompileChecker's per-PLC catch): the flow must not read again, and the reason must be shown.
        rig.Engine.CompileOutcomeOf = _ => new PlcCompileReport
        {
            State = "Error", Errors = 0, Warnings = 0, Messages = new[] { "Compile failed for PLC 'PLF-01A-PLC': the software is in use." }
        };
        flow.CompileAndRead(SourcePlc);

        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Equal("", flow.Error);
        Assert.Contains("Compile failed for PLC 'PLF-01A-PLC'", flow.Notice);
        // Nothing was read again: the compile did not succeed.
        Assert.Equal(5, rig.Engine.ProgressCalls);
    }

    [Fact]
    public void A_compile_that_cannot_run_stays_on_the_pick_screen()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        SnapshotBuilder.SetStatus(rig.SnapshotDir, SourcePlc, "HOOFDPROGRAMMA", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        rig.Engine.FailOnCompile = new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed.");
        flow.CompileAndRead(SourcePlc);

        // The reading on the screen is still good: the Pick screen keeps the reason instead of losing it to the start.
        Assert.Equal(WindowState.Pick, flow.State);
        Assert.Contains("TIA Portal did not let Super Tia connect", flow.Error);
        Assert.Equal(5, rig.Engine.ProgressCalls);
    }

    [Fact]
    public void Switching_to_a_blocked_PLC_is_refused()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        // 08A has the newer FC_MYC and a block that cannot be read: the switch would offer it.
        SnapshotBuilder.SetModified(rig.SnapshotDir, "PLF-01A-PLC", "FC_MYC", "2026-11-25 14:30:15");
        SnapshotBuilder.SetModified(rig.SnapshotDir, "PLF-08A-PLC", "FC_MYC", "2026-11-26 09:00:00");
        SnapshotBuilder.SetStatus(rig.SnapshotDir, "PLF-08A-PLC", "DB_SETTINGS", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.Pick("PLF-01A-PLC");
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        Assert.Equal("PLF-08A-PLC", flow.SwitchPlc);
        flow.SwitchSource();

        // The switch has no question for a blocked PLC: refused with the reason; the source stays.
        Assert.Contains("not compiled", flow.Error);
        Assert.Equal("PLF-01A-PLC", flow.Source?.Plc);
        Assert.Equal(WindowState.Review, flow.State);
    }

    [Fact]
    public void A_target_that_is_only_not_compiled_still_gets_the_copy()
    {
        using var dir = new TempDir();
        using var rig = new Rig(WithChange);
        // FC_MYC is not compiled on 02A (like everything of a project nobody compiled); the source is fine.
        SnapshotBuilder.SetStatus(rig.SnapshotDir, "PLF-02A-PLC", "FC_MYC", ExportStatus.Inconsistent, "the block is not compiled");
        var flow = rig.Flow;
        flow.Search();
        flow.Read();
        flow.Pick("PLF-01A-PLC");
        flow.Next();
        Assert.Equal(WindowState.Review, flow.State);
        flow.SetValueChecked(true);

        // The copy goes on: the sync compiles the target before it writes, and puts the PLC back when the
        // change adds compile errors. Only the version the target has now cannot be shown in the plan.
        Assert.Null(flow.CopyRefusal);
        Assert.True(flow.CanCopy);
        Assert.DoesNotContain(flow.TargetRows.Single(t => t.Plc == "PLF-02A-PLC").Problems, p => p.Contains("FC_MYC"));
        Assert.Equal(1, flow.TargetRows.Single(t => t.Plc == "PLF-02A-PLC").NotCompiled);
        // The object is in the plan for that PLC.
        var plan = flow.Overview!.Plan.Targets.Single(t => t.Plc == "PLF-02A-PLC");
        Assert.Contains(plan.Operations, o => o.Name == "FC_MYC");
    }
}
