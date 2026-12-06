using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Tests;

/// <summary>What the window shows while the engine works: steps, the time left, and who may write.</summary>
public class CopyStepTests
{
    private static SyncStep Step(CopyPhase phase, string plc = "PLF-05A-PLC", int index = 5, int total = 21) =>
        new() { Phase = phase, Plc = plc, Index = index, Total = total };

    [Fact]
    public void A_step_is_one_line_a_person_reads()
    {
        Assert.Equal("Checking that nothing changed since the plan: PLF-05A-PLC (5 of 21), object 120 of 4825",
            StepText.Of(new SyncStep { Phase = CopyPhase.Checking, Plc = "PLF-05A-PLC", Index = 5, Total = 21, Done = 120, Objects = 4825 }));
        Assert.Equal("PLF-05A-PLC (5 of 21): backing up what the change replaces", StepText.Of(Step(CopyPhase.Backup)));
        Assert.Equal("PLF-05A-PLC (5 of 21): copying the objects", StepText.Of(Step(CopyPhase.Import)));
        Assert.Equal("PLF-05A-PLC (5 of 21): compiling", StepText.Of(Step(CopyPhase.Compile)));
        Assert.Equal("PLF-05A-PLC (5 of 21): checking the result", StepText.Of(Step(CopyPhase.Verify)));
        Assert.Equal("PLF-05A-PLC (5 of 21): putting it back as it was", StepText.Of(Step(CopyPhase.RollingBack)));
        Assert.Equal("PLF-05A-PLC (5 of 21): updated and checked", StepText.Of(new SyncStep { Phase = CopyPhase.Done, Plc = "PLF-05A-PLC", Index = 5, Total = 21, Outcome = PlcSyncState.Succeeded }));
        // Without a PLC, in capital.
        Assert.Equal("Compiling", StepText.Of(new SyncStep { Phase = CopyPhase.Compile }));
        Assert.Equal("Checking that nothing changed since the plan", StepText.Of(new SyncStep { Phase = CopyPhase.Checking }));
    }

    [Fact]
    public void How_a_plc_ended_is_said_in_the_words_of_the_result_screen()
    {
        Assert.Equal("updated and checked", StepText.Outcome(PlcSyncState.Succeeded));
        Assert.Equal("put back as it was", StepText.Outcome(PlcSyncState.RolledBack));
        Assert.Equal("stopped", StepText.Outcome(PlcSyncState.Stopped));
        Assert.Equal("could not be put back completely", StepText.Outcome(PlcSyncState.RollbackFailed));
        Assert.Equal("not changed", StepText.Outcome(PlcSyncState.Failed));
        Assert.Equal("nothing to do", StepText.Outcome(PlcSyncState.Skipped));
        Assert.Equal("done", StepText.Outcome(null));
    }

    [Fact]
    public void The_time_left_comes_from_the_plcs_that_are_finished()
    {
        var started = new DateTime(2026, 11, 26, 14, 40, 0);
        Assert.Equal("", TimeLeft.Text(started, started.AddSeconds(10), 0, 21));
        Assert.Equal("", TimeLeft.Text(started, started.AddMinutes(12), 21, 21));
        // 5 PLCs in 3 minutes, 5 to go of 10: 3 minutes.
        Assert.Equal("about 3 min left", TimeLeft.Text(started, started.AddMinutes(3), 5, 10));
        // 10 of 20 in one minute: one minute.
        Assert.Equal("about 1 min left", TimeLeft.Text(started, started.AddMinutes(1), 10, 20));
        Assert.Equal("almost done", TimeLeft.Text(started, started.AddSeconds(10), 10, 20));

        Assert.Equal("0:06", TimeLeft.Elapsed(started, started.AddSeconds(6)));
        Assert.Equal("12:05", TimeLeft.Elapsed(started, started.AddMinutes(12).AddSeconds(5)));
        Assert.Equal("1:02:03", TimeLeft.Elapsed(started, started.AddHours(1).AddMinutes(2).AddSeconds(3)));
    }

    [Fact]
    public void Only_one_program_at_a_time_writes_with_a_state_folder()
    {
        using var dir = new TempDir();
        var backupRoot = Path.Combine(dir.Path, "state", "backups");
        using (var first = EngineLock.Take(backupRoot))
        {
            var second = Assert.Throws<PlanRejectedException>(() => EngineLock.Take(backupRoot));
            Assert.Contains("Another Super Tia program is writing to this project", Assert.Single(second.Lines));
            // Another state folder is not blocked.
            using var other = EngineLock.Take(Path.Combine(dir.Path, "other", "backups"));
        }
        // Released: the next one gets it.
        using var again = EngineLock.Take(backupRoot);
        Assert.True(File.Exists(EngineLock.LockFile(Path.Combine(dir.Path, "state"))));
    }

    [Fact]
    public void A_copy_that_was_stopped_between_two_plcs_is_no_alarm()
    {
        var report = new SyncReport { PlanId = "20261126-100000" };
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02A-PLC", State = PlcSyncState.Succeeded, Verified = true });
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-02B-PLC", State = PlcSyncState.Stopped, Message = "stopped on request: nothing was written to this PLC." });
        report.Plcs.Add(new SyncPlcResult { Plc = "PLF-03A-PLC", State = PlcSyncState.Stopped, Message = "stopped on request: nothing was written to this PLC." });
        report.StoppedReason = "Stopped after PLF-02A-PLC, as it was asked.";

        var summary = CopySummary.Of(report);

        Assert.Equal("1 PLC updated and checked", summary.Title);
        Assert.Equal(new[] { "PLF-02B-PLC", "PLF-03A-PLC" }, summary.NotTouched);
        Assert.False(summary.HasAlarm);
        Assert.Equal(0, summary.NotDone);
        Assert.Empty(summary.Reasons);
    }

    [Fact]
    public void A_refusal_says_what_kind_it_is()
    {
        var unsaved = new PlanRejectedException("The project has unsaved changes.", PlanRefusal.UnsavedProject);
        Assert.Equal(PlanRefusal.UnsavedProject, unsaved.Reason);
        Assert.Equal(PlanRefusal.Other, new PlanRejectedException("The plan has nothing to do.").Reason);
        Assert.Equal(PlanRefusal.Stale, new PlanRejectedException(new[] { "a", "b" }, PlanRefusal.Stale).Reason);
        Assert.Equal("a" + Environment.NewLine + "b", new PlanRejectedException(new[] { "a", "b" }).Message);
    }
}
