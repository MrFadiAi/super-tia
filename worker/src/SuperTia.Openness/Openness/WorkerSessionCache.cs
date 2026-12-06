using System;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>
/// Keeps the worker host's attached TIA Portal read session between requests. Until now every request
/// attached and detached again (new TiaPortalSession, EnsureConnected, work, Dispose), which costs a full
/// Openness attach per request: measured 34-37 s per picker scan on a machine with several TIA Portal
/// instances open, paid again on every scan and on every list/read tool call. The cache rents the attached
/// session to read requests; writes and project lifecycle keep their own attach-detach sessions
/// (WriteGate.Exclusive decides; those sites construct their own session).
///
/// A rent probes the cached session: TIA Portal closed, or the open project not the one the request names,
/// drops the cached session and hands out a fresh one. TIA Portal alive but nothing open keeps the session
/// cached, so a "no project is open" answer costs milliseconds instead of a new attach. A read that fails
/// while REUSING the cached session drops it, and Program.HandleLine retries the request once with a fresh
/// session - but only when the first attempt failed fast, so the retry fits the caller's timeout (the MCP
/// layer kills the whole worker host on a timed-out call, which would lose the cache). Every
/// default-constructor site rents - including WriteGate-exclusive methods that used the default constructor
/// (update_block_logic, save_project, the tag writes): their COM behavior is identical (TIA confirmations
/// still answered No, MachineWriteLock still serializes machine-wide). Only the sites that pass
/// allowTiaConfirmations: true keep their own attach-detach session.
/// </summary>
public static class WorkerSessionCache
{
    private static readonly object Gate = new();

    private static TiaPortalSession? Live;

    /// <summary>True when the request being served reused the cached session (vs attached fresh).</summary>
    private static bool Reused;

    /// <summary>
    /// Hands out the session for one read request: the cached one when it still fits, else a fresh one that
    /// becomes the cached one. The handler then calls EnsureConnected as before: a fresh session attaches
    /// there, a cached one answers at once. All state here is touched by the host's single request loop,
    /// the lock only guards the warm-up retries in Program.
    /// </summary>
    /// <summary>Starts a request: the reuse flag belongs to this request only, so a request that fails
    /// before it rented anything (an argument check, a write) cannot inherit the last reader's flag.</summary>
    public static void BeginRequest()
    {
        lock (Gate)
        {
            Reused = false;
        }
    }

    public static TiaPortalSession Rent(int? tiaVersion, string? projectPath)
    {
        lock (Gate)
        {
            Reused = false;
            if (Live != null && Live.Fits(tiaVersion, projectPath))
            {
                Reused = true;
                return Live;
            }

            if (Live != null)
            {
                Console.Error.WriteLine("[SESSION] the cached TIA Portal session no longer fits: attaching fresh");
                Live.Release();
                Live = null;
            }

            var fresh = new TiaPortalSession(tiaVersion: tiaVersion);
            fresh.KeepAttached();
            fresh.PreferredProjectPath = projectPath;
            Live = fresh;
            return fresh;
        }
    }

    /// <summary>
    /// After a read failed: true when the request should run again on a fresh session - that is, when it
    /// reused the cached session and the first attempt was fast (a stale-session failure fails in seconds,
    /// while a slow failure means TIA Portal is busy or the work itself is long; a retry then risks the
    /// caller's timeout, and a timed-out call makes the MCP layer kill the whole worker host).
    /// </summary>
    public static bool RetryFailed(string? method, bool firstAttemptWasFast)
    {
        if (Live == null || !Reused || !firstAttemptWasFast) return false;
        if (WriteGate.Exclusive(method) || method == SuperTia.Contracts.WriteGate.MergeMethod) return false;
        lock (Gate)
        {
            if (Live == null || !Reused) return false;
            Console.Error.WriteLine("[SESSION] a read failed on the reused session: attaching fresh and retrying once");
            Live.Release();
            Live = null;
            Reused = false;
            return true;
        }
    }

    /// <summary>Ends the cached session (TIA Portal keeps running; only the Openness attach goes away).</summary>
    public static void DropForShutdown()
    {
        lock (Gate)
        {
            Live?.Release();
            Live = null;
            Reused = false;
        }
    }
}
