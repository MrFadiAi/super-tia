using SuperTia.Contracts;
using SuperTia.Merge.Service;
using Xunit;

namespace SuperTia.Merge.Tests;

/// <summary>
/// One writer per machine for the roll-out too: a job that writes (a copy, an undo, a sync, a rollback) takes the
/// lock every Super Tia session shares, and a reading job does not. The rig gets a lock of its own name, so that the
/// tests never meet a Super Tia that works on this computer.
/// </summary>
public class MergeWriteLockTests
{
    private static MachineWriteLock Fresh() => new("SuperTia.Merge.Tests." + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_Copy_Waits_For_The_Session_That_Writes_Now_And_Fails_Clearly_When_It_Keeps_The_Lock()
    {
        var gate = Fresh();
        using var held = gate.Enter("download_plc of another session", TimeSpan.Zero, out _);
        var waitBefore = MergeRouter.WriteWait;
        MergeRouter.WriteWait = TimeSpan.FromMilliseconds(150);
        try
        {
            using var rig = new MergeWindowActionsTests.Rig(WindowFlowTests.WithChange, writeLock: gate);
            rig.Review();

            var final = rig.Job("win.copy", @"{""yes"": true}");

            Assert.Equal("failed", final.GetProperty("state").GetString());
            Assert.Contains("Another Super Tia session is writing to TIA Portal", final.GetProperty("error").GetString());
            Assert.Contains("win.copy waited", final.GetProperty("error").GetString());
            Assert.Empty(rig.Engine.Copied);
        }
        finally
        {
            MergeRouter.WriteWait = waitBefore;
        }
    }

    [Fact]
    public void When_The_Lock_Is_Free_The_Copy_Runs()
    {
        // The rig takes the private lock, and nobody holds it.
        using var rig = new MergeWindowActionsTests.Rig(WindowFlowTests.WithChange, writeLock: Fresh());
        rig.Review();

        var final = rig.Job("win.copy", @"{""yes"": true}");

        Assert.Equal("done", final.GetProperty("state").GetString());
        Assert.Single(rig.Engine.Copied);
    }

    [Fact]
    public void A_Reading_Job_Runs_While_Another_Session_Writes()
    {
        var gate = Fresh();
        using var held = gate.Enter("download_plc of another session", TimeSpan.Zero, out _);
        using var rig = new MergeWindowActionsTests.Rig(WindowFlowTests.WithChange, writeLock: gate);
        rig.Call("win.search");

        var final = rig.Job("win.read");

        Assert.Equal("done", final.GetProperty("state").GetString());
        Assert.Equal("Pick", final.GetProperty("result").GetProperty("state").GetString());
    }

    [Fact]
    public void Every_Writing_Action_Is_A_Job()
    {
        // A write only ever runs on the engine thread, where the lock is taken.
        var writes = MergeActions.All.Where(a => a.Writes).ToList();
        Assert.Equal(new[] { "cli.sync", "cli.rollback", "win.copy", "win.undo_last", "win.undo", "hmi.copy", "hmi.undo_last", "hmi.undo" }, writes.Select(a => a.Name));
        Assert.All(writes, a => Assert.True(a.IsJob, a.Name));
        Assert.Equal(writes.Select(a => a.Name), MergeActions.WriteActions);
    }
}
