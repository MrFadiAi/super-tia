namespace SuperTia.Merge.Planning;

/// <summary>What a sync or a rollback is doing now. The window shows it as one line; the command line only logs.</summary>
public enum CopyPhase
{
    /// <summary>The targets are read again to check that nothing changed since the plan.</summary>
    Checking,
    /// <summary>Everything the change replaces is backed up; nothing is written yet.</summary>
    Backup,
    /// <summary>The objects are written to the PLC.</summary>
    Import,
    /// <summary>The PLC is compiled.</summary>
    Compile,
    /// <summary>The written objects are compared with their source.</summary>
    Verify,
    /// <summary>The PLC is put back as it was before.</summary>
    RollingBack,
    /// <summary>The PLC is finished; Outcome says how.</summary>
    Done
}

/// <summary>One step of a sync or a rollback, told while it happens.</summary>
public sealed class SyncStep
{
    public CopyPhase Phase { get; set; }

    /// <summary>The PLC of the step; empty when it is not about one PLC.</summary>
    public string Plc { get; set; } = "";

    /// <summary>The place of the PLC among the PLCs of the job, from 1; 0 when unknown.</summary>
    public int Index { get; set; }

    /// <summary>How many PLCs the job has.</summary>
    public int Total { get; set; }

    /// <summary>Objects done in the phase and objects in the phase in total; 0 when the phase does not count objects.</summary>
    public int Done { get; set; }
    public int Objects { get; set; }

    /// <summary>How the PLC ended; only for <see cref="CopyPhase.Done"/>.</summary>
    public PlcSyncState? Outcome { get; set; }
}

/// <summary>A step as one line a person reads.</summary>
public static class StepText
{
    public static string Of(SyncStep step)
    {
        var place = step.Plc.Length == 0 ? "" : step.Plc + (step.Index > 0 ? " (" + step.Index + " of " + step.Total + ")" : "");
        switch (step.Phase)
        {
            case CopyPhase.Checking:
                return "Checking that nothing changed since the plan" + (place.Length > 0 ? ": " + place : "")
                    + (step.Objects > 0 ? ", object " + step.Done + " of " + step.Objects : "");
            case CopyPhase.Backup: return Place(place, "backing up what the change replaces");
            case CopyPhase.Import: return Place(place, "copying the objects");
            case CopyPhase.Compile: return Place(place, "compiling");
            case CopyPhase.Verify: return Place(place, "checking the result");
            case CopyPhase.RollingBack: return Place(place, "putting it back as it was");
            case CopyPhase.Done: return Place(place, Outcome(step.Outcome));
            default: return place;
        }
    }

    /// <summary>How a PLC ended, in the words of the result screen.</summary>
    public static string Outcome(PlcSyncState? outcome)
    {
        switch (outcome)
        {
            case PlcSyncState.Succeeded: return "updated and checked";
            case PlcSyncState.RolledBack: return "put back as it was";
            case PlcSyncState.Stopped: return "stopped";
            case PlcSyncState.RollbackFailed: return "could not be put back completely";
            case PlcSyncState.Failed: return "not changed";
            case PlcSyncState.Skipped: return "nothing to do";
            default: return "done";
        }
    }

    private static string Place(string place, string what) => place.Length > 0 ? place + ": " + what : what.Substring(0, 1).ToUpperInvariant() + what.Substring(1);
}

/// <summary>How long a job still takes, going by how fast it went so far.</summary>
public static class TimeLeft
{
    /// <summary>
    /// "about 2 min left" from what is done of a job; empty when nothing is done yet or nothing is left.
    /// Under half a minute it says "almost done".
    /// </summary>
    public static string Text(DateTime started, DateTime now, int done, int total)
    {
        if (done <= 0 || total <= 0 || done >= total) return "";
        var seconds = Math.Max(0, (now - started).TotalSeconds) / done * (total - done);
        if (seconds < 30) return "almost done";
        if (seconds < 90) return "about 1 min left";
        return "about " + Math.Round(seconds / 60) + " min left";
    }

    /// <summary>Busy time as "0:06" or "12:05"; for over an hour "1:02:03".</summary>
    public static string Elapsed(DateTime started, DateTime now)
    {
        var span = now - started;
        return span.TotalHours >= 1
            ? (int)span.TotalHours + ":" + span.Minutes.ToString("00") + ":" + span.Seconds.ToString("00")
            : (int)span.TotalMinutes + ":" + span.Seconds.ToString("00");
    }
}

/// <summary>
/// Makes sure that one program at a time writes to the project with this state folder: the window, the command
/// line, a second window. The lock is a file the operating system holds open; when the program ends, also when
/// it crashes, the lock is gone.
/// </summary>
public sealed class EngineLock : IDisposable
{
    private readonly FileStream? _file;

    private EngineLock(FileStream file) => _file = file;

    /// <summary>The folder that holds the file: the state folder.</summary>
    public static string LockFile(string stateDir) => Path.Combine(Path.GetFullPath(stateDir), "write.lock");

    /// <summary>
    /// Takes the lock for the state folder above backupRoot (state\backups). Throws <see cref="PlanRejectedException"/>
    /// with one sentence when another program has it.
    /// </summary>
    public static EngineLock Take(string backupRoot)
    {
        var stateDir = Path.GetDirectoryName(Path.GetFullPath(backupRoot)) ?? Path.GetFullPath(backupRoot);
        var file = LockFile(stateDir);
        try
        {
            Directory.CreateDirectory(stateDir);
            return new EngineLock(new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
        }
        catch (IOException ex)
        {
            throw new PlanRejectedException("Another Super Tia program is writing to this project at the moment (the window or the command line)."
                + " Wait until it is finished, then try again. (" + ex.Message + ")");
        }
    }

    public void Dispose() => _file?.Dispose();
}
