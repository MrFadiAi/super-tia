namespace SuperTia.Merge.Planning;

/// <summary>How an object that a sync wrote to looks when a rollback is asked for.</summary>
public enum SyncedObjectState
{
    /// <summary>As the sync left it.</summary>
    AsTheSyncLeftIt,

    /// <summary>
    /// As it was before the sync: the sync is no longer in the project, because the project was closed without
    /// saving or the object was put back.
    /// </summary>
    AsBeforeTheSync,

    /// <summary>Neither of the two: someone changed it after the sync.</summary>
    ChangedSince,

    /// <summary>The sync did not finish this object, so there is no "as the sync left it" to compare with.</summary>
    Unknown
}

public sealed class RollbackGuardResult
{
    /// <summary>The objects that were changed after the sync; a rollback would overwrite these changes.</summary>
    public IReadOnlyList<string> Changed { get; set; } = Array.Empty<string>();

    /// <summary>The sync wrote nothing to this PLC that can be compared.</summary>
    public bool NothingApplied { get; set; }

    /// <summary>
    /// Every object the sync wrote to is as it was before the sync: the sync is not in the project any more.
    /// </summary>
    public bool SyncNotInProject { get; set; }
}

/// <summary>
/// Decides whether a PLC may be rolled back: only objects that are still as the sync left them are restored
/// without asking; objects that are as before the sync need nothing; objects changed since block the rollback.
/// </summary>
public static class RollbackGuard
{
    /// <summary>
    /// The state of a block, type or tag by its logical hash (or value) now, the one the sync recorded after it,
    /// and the one it had before.
    /// </summary>
    public static SyncedObjectState StateOf(string current, string after, string before)
    {
        if (after.Length > 0 && string.Equals(current, after, StringComparison.Ordinal)) return SyncedObjectState.AsTheSyncLeftIt;
        if (before.Length > 0 && string.Equals(current, before, StringComparison.Ordinal)) return SyncedObjectState.AsBeforeTheSync;
        return after.Length == 0 ? SyncedObjectState.Unknown : SyncedObjectState.ChangedSince;
    }

    public static RollbackGuardResult Evaluate(IReadOnlyList<KeyValuePair<string, SyncedObjectState>> applied)
    {
        var known = applied.Where(p => p.Value != SyncedObjectState.Unknown).ToList();
        return new RollbackGuardResult
        {
            Changed = applied.Where(p => p.Value == SyncedObjectState.ChangedSince).Select(p => p.Key).ToList(),
            NothingApplied = applied.Count == 0,
            SyncNotInProject = known.Count > 0 && known.All(p => p.Value == SyncedObjectState.AsBeforeTheSync)
        };
    }
}
