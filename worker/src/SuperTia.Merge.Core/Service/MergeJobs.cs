namespace SuperTia.Merge.Service;

/// <summary>How a job ended, or that it did not yet. "running" is also a job that waits for the one before it.</summary>
public enum MergeJobState
{
    Queued,
    Running,
    Done,
    Failed,
    Stopped
}

/// <summary>Why the engine refused a job before it wrote anything (WindowRefusedException): the reason and the lines.</summary>
public sealed class MergeRefusal
{
    public MergeRefusal(string reason, IReadOnlyList<string> lines)
    {
        Reason = reason;
        Lines = lines;
    }

    /// <summary>"unsavedProject", "stale" or "other".</summary>
    public string Reason { get; }

    public IReadOnlyList<string> Lines { get; }
}

/// <summary>
/// One long action while it runs and after it ended. Written by the engine thread, read by the worker's main
/// thread (job.status) while it runs: everything that changes is guarded by the job's own lock, and what the
/// job's progress reads from the flow is what the window thread of TiaMerge read during a job.
/// </summary>
public sealed class MergeJob
{
    private readonly object _gate = new();
    private readonly List<string> _lines = new();

    internal MergeJob(string id, string action, string? projectPath, int number)
    {
        Id = id;
        Action = action;
        ProjectPath = projectPath;
        Number = number;
    }

    public string Id { get; }

    public string Action { get; }

    /// <summary>The project the job is for; empty when none was chosen.</summary>
    public string? ProjectPath { get; }

    /// <summary>The nth job of this worker process; the id is this number.</summary>
    public int Number { get; }

    public DateTime StartedUtc { get; } = DateTime.UtcNow;

    public DateTime? FinishedUtc { get; private set; }

    public MergeJobState State { get; private set; } = MergeJobState.Queued;

    /// <summary>Every text line the engine reported, in order; job.status gives them after a cursor.</summary>
    public IReadOnlyList<string> Lines { get { lock (_gate) return _lines.ToList(); } }

    /// <summary>The screen or report the action ended with; set when the job ended well.</summary>
    public object? Result { get; private set; }

    /// <summary>True when job.stop ended the copy between two PLCs or panels: the rest was not touched.</summary>
    public bool StoppedOnRequest { get; private set; }

    /// <summary>Why the engine refused before it wrote anything.</summary>
    public MergeRefusal? Refusal { get; private set; }

    /// <summary>What went wrong unexpectedly (the message of the exception).</summary>
    public string? Error { get; private set; }

    /// <summary>True from job.stop until the job ends.</summary>
    public bool StopAsked { get; private set; }

    /// <summary>Sets the flow's stop flag; set by the action before it starts the copy.</summary>
    public Action? Stopper { get; set; }

    /// <summary>A small snapshot of what the flow shows while the job runs (busy, step, counts); reads only what is replaced and never changed in place.</summary>
    public Func<object?>? Progress { get; set; }

    internal void Started()
    {
        lock (_gate) State = MergeJobState.Running;
    }

    internal void Finished(MergeJobState state)
    {
        lock (_gate)
        {
            State = state;
            FinishedUtc = DateTime.UtcNow;
        }
    }

    internal void Cancelled()
    {
        lock (_gate)
        {
            State = MergeJobState.Stopped;
            Result = new Dictionary<string, object?> { ["cancelled"] = true };
            FinishedUtc = DateTime.UtcNow;
        }
    }

    internal void AddLine(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        lock (_gate) _lines.Add(line);
    }

    internal void SetResult(object? result)
    {
        lock (_gate) Result = result;
    }

    internal void SetRefusal(MergeRefusal refusal)
    {
        lock (_gate) Refusal = refusal;
    }

    internal void SetError(string error)
    {
        lock (_gate) Error = error;
    }

    public void SetStoppedOnRequest()
    {
        lock (_gate) StoppedOnRequest = true;
    }

    /// <summary>Notes that stop was asked; true when the job did not start yet (then it is cancelled).</summary>
    internal bool AskStop()
    {
        lock (_gate)
        {
            if (State != MergeJobState.Queued && State != MergeJobState.Running) return false;
            StopAsked = true;
            return State == MergeJobState.Queued;
        }
    }

    internal bool TakeStopper(out Action? stopper)
    {
        lock (_gate)
        {
            stopper = Stopper;
            return State == MergeJobState.Running;
        }
    }

    /// <summary>The lines after the cursor, and the new cursor.</summary>
    internal (IReadOnlyList<string> Lines, int Cursor) LinesAfter(int after)
    {
        lock (_gate)
        {
            var start = Math.Max(0, Math.Min(after, _lines.Count));
            return (_lines.Skip(start).ToList(), _lines.Count);
        }
    }

    internal MergeJobState CurrentState { get { lock (_gate) return State; } }
}

/// <summary>
/// The jobs of one worker process. A job that ended stays in the list (the newest MergeJobRegistry.Keep), so that
/// job.status can still give its result; older ones go.
/// </summary>
public sealed class MergeJobRegistry
{
    public const int Keep = 30;

    private readonly object _gate = new();
    private readonly List<MergeJob> _jobs = new();
    private int _number;

    /// <summary>The job the engine thread is running now; null on any other thread and between jobs.</summary>
    [ThreadStatic] public static MergeJob? Current;

    public MergeJob Start(string action, string? projectPath)
    {
        MergeJob job;
        lock (_gate)
        {
            job = new MergeJob((++_number).ToString(), action, projectPath, _number);
            _jobs.Add(job);
            var ended = _jobs.Where(j => j.CurrentState != MergeJobState.Queued && j.CurrentState != MergeJobState.Running).ToList();
            while (ended.Count > Keep)
            {
                _jobs.Remove(ended[0]);
                ended.RemoveAt(0);
            }
        }
        return job;
    }

    public MergeJob? Find(string? id) =>
        id == null ? null : (int.TryParse(id, out var number) ? All().FirstOrDefault(j => j.Number == number) : null);

    public IReadOnlyList<MergeJob> All()
    {
        lock (_gate) return _jobs.ToList();
    }

    /// <summary>Writes a line to the job the engine thread runs now; nothing on another thread.</summary>
    public void Line(string line) => Say(line);

    /// <summary>Writes a line to the job the engine thread runs now (MergeJobRegistry.Current); nothing on another thread.</summary>
    public static void Say(string line)
    {
        var job = Current;
        if (job != null) job.AddLine(line);
    }

    /// <summary>job.status: the lines after the cursor, the state, and the result, refusal or error when it ended.</summary>
    public object Status(string? id, int after)
    {
        var job = Find(id);
        if (job == null) return MergeJson.Model(("id", id), ("state", "unknown"), ("error", "No job with this id in this worker process. Jobs end with the worker process; job.list shows the ones that are known."));
        var (lines, cursor) = job.LinesAfter(after);
        var state = job.CurrentState;
        var model = MergeJson.Model(
            ("id", job.Id), ("action", job.Action), ("projectPath", job.ProjectPath),
            ("state", StateName(state)),
            ("startedUtc", job.StartedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")), ("finishedUtc", job.FinishedUtc?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),
            ("lines", lines), ("cursor", cursor), ("stopAsked", job.StopAsked), ("stoppedOnRequest", job.StoppedOnRequest));
        if (state == MergeJobState.Queued || state == MergeJobState.Running)
        {
            model["progress"] = ProgressOf(job);
            return model;
        }
        model["result"] = job.Result;
        model["refusal"] = job.Refusal;
        model["error"] = job.Error;
        return model;
    }

    /// <summary>
    /// job.stop. A job that did not start yet is cancelled; a running copy is asked to stop after this PLC or
    /// panel (the flow's own flag); a job that cannot be stopped, or ended, says so.
    /// </summary>
    public object Stop(string? id)
    {
        var job = Find(id);
        if (job == null) return MergeJson.Model(("id", id), ("stopped", false), ("reason", "No job with this id in this worker process."));
        var state = job.CurrentState;
        if (state != MergeJobState.Queued && state != MergeJobState.Running)
            return MergeJson.Model(("id", job.Id), ("stopped", false), ("reason", "The job ended already (" + StateName(state) + ")."));
        if (job.AskStop())
        {
            job.Cancelled();
            return MergeJson.Model(("id", job.Id), ("stopped", true), ("reason", "The job did not start yet: it is cancelled."));
        }
        var taken = job.TakeStopper(out var stopper);
        if (!taken) return MergeJson.Model(("id", job.Id), ("stopped", false), ("reason", "The job did not start yet: it is cancelled."));
        if (stopper == null) return MergeJson.Model(("id", job.Id), ("stopped", false), ("reason", "This action cannot be stopped in the middle; it ends by itself."));
        try { stopper(); }
        catch (Exception ex) { return MergeJson.Model(("id", job.Id), ("stopped", false), ("reason", ex.Message)); }
        return MergeJson.Model(("id", job.Id), ("stopped", true), ("reason", "It stops after the PLC or panel it is working on; the rest is not touched."));
    }

    public object List()
    {
        lock (_gate)
        {
            return MergeJson.Model(("jobs", _jobs.Select(j => MergeJson.Model(
                ("id", j.Id), ("action", j.Action), ("projectPath", j.ProjectPath),
                ("state", StateName(j.CurrentState)),
                ("startedUtc", j.StartedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")), ("finishedUtc", j.FinishedUtc?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),
                ("stoppedOnRequest", j.StoppedOnRequest), ("error", j.Error))).ToList()));
        }
    }

    private static object? ProgressOf(MergeJob job)
    {
        if (job.Progress == null) return null;
        try { return job.Progress(); }
        catch (Exception ex) { return MergeJson.Model(("error", ex.Message)); }
    }

    /// <summary>The state as the actions name it: a job that waits for the one before it counts as running.</summary>
    internal static string StateName(MergeJobState state) => state switch
    {
        MergeJobState.Done => "done",
        MergeJobState.Failed => "failed",
        MergeJobState.Stopped => "stopped",
        _ => "running"
    };
}
