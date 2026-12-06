using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Tests;

/// <summary>
/// A rollback is asked for later than the sync: the project may have been saved since, closed without saving,
/// or the engineer may have gone on working. The guard tells these apart by what the objects look like now.
/// </summary>
public class RollbackGuardTests
{
    private static readonly string Before = new string('1', 64);
    private static readonly string After = new string('2', 64);
    private static readonly string Later = new string('3', 64);

    [Fact]
    public void An_object_is_told_apart_by_what_it_looks_like_now()
    {
        Assert.Equal(SyncedObjectState.AsTheSyncLeftIt, RollbackGuard.StateOf(After, After, Before));
        // The project was closed without saving, or the object was put back.
        Assert.Equal(SyncedObjectState.AsBeforeTheSync, State(Before));
        Assert.Equal(SyncedObjectState.ChangedSince, RollbackGuard.StateOf(Later, After, Before));
        // The sync did not finish the object: only "as before" can be recognised.
        Assert.Equal(SyncedObjectState.AsBeforeTheSync, RollbackGuard.StateOf(Before, "", Before));
        Assert.Equal(SyncedObjectState.Unknown, RollbackGuard.StateOf(Later, "", Before));
    }

    private static SyncedObjectState State(string current) => RollbackGuard.StateOf(current, After, Before);

    [Fact]
    public void A_sync_that_is_no_longer_in_the_project_needs_no_rollback_and_blocks_nothing()
    {
        var allAsBefore = new List<KeyValuePair<string, SyncedObjectState>>
        {
            new("HOOFDPROGRAMMA", SyncedObjectState.AsBeforeTheSync),
            new("T_HEARTBEAT", SyncedObjectState.AsBeforeTheSync)
        };

        var result = RollbackGuard.Evaluate(allAsBefore);

        Assert.True(result.SyncNotInProject);
        Assert.Empty(result.Changed);
        Assert.False(result.NothingApplied);
    }

    [Fact]
    public void Objects_changed_after_the_sync_are_named_and_block_the_rollback()
    {
        var mixed = new List<KeyValuePair<string, SyncedObjectState>>
        {
            new("FC_NEW", SyncedObjectState.AsTheSyncLeftIt),
            new("OB1", SyncedObjectState.ChangedSince),
            new("DB_OLD", SyncedObjectState.AsBeforeTheSync),
            new("START", SyncedObjectState.ChangedSince)
        };

        var result = RollbackGuard.Evaluate(mixed);

        Assert.Equal(new[] { "OB1", "START" }, result.Changed);
        Assert.False(result.SyncNotInProject);
    }

    [Fact]
    public void What_the_sync_did_not_finish_is_undone_without_asking()
    {
        var interrupted = new List<KeyValuePair<string, SyncedObjectState>>
        {
            new("OB1", SyncedObjectState.Unknown),
            new("FC_NEW", SyncedObjectState.AsTheSyncLeftIt)
        };

        var result = RollbackGuard.Evaluate(interrupted);

        Assert.Empty(result.Changed);
        Assert.False(result.SyncNotInProject);
        Assert.False(result.NothingApplied);

        Assert.True(RollbackGuard.Evaluate(new List<KeyValuePair<string, SyncedObjectState>>()).NothingApplied);
    }
}
