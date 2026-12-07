
using SuperTia.Contracts;

namespace SuperTia.Merge.Service;

/// <summary>What the dispatcher answers: the engine's JSON, or an error text (the host shows it as "Error: ...").</summary>
public sealed class MergeReply
{
    private MergeReply(bool success, string? payload, string? error)
    {
        Success = success;
        Payload = payload;
        Error = error;
    }

    public bool Success { get; }

    public string? Payload { get; }

    public string? Error { get; }

    public static MergeReply Ok(object? model) => new(true, MergeJson.Serialize(model), null);

    public static MergeReply Fail(string error) => new(false, null, error);
}

/// <summary>The work of one action: the arguments, and the job when the action is a job.</summary>
public delegate object? MergeHandler(MergeArgs args, MergeJob? job);

/// <summary>
/// The dispatcher's routing, without TIA Portal: takes the name of an action and its JSON arguments, and calls
/// the handler that was registered for it. A short action runs on the engine thread and the caller waits for
/// its result; a job gets an id at once, runs later on the engine thread, and job.status / job.stop / job.list
/// are answered at once, also while a job runs. Unknown actions are refused with the list of the known ones;
/// a known action without a handler (a feature this build cannot do) is refused with a clear text.
/// </summary>
public sealed class MergeRouter
{
    private readonly MergeJobRegistry _jobs;
    private readonly MergeEngineThread _engine;
    private readonly Func<string?> _projectPath;
    private readonly MachineWriteLock _writeLock;
    private readonly Dictionary<string, MergeHandler> _handlers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<object?>> _statusScreens = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The job whose handler runs on the engine thread now (the engine thread writes it, request threads read it while the job runs).</summary>
    private volatile MergeJob? _runningJob;

    /// <param name="projectPath">The project the window has open; a job notes it.</param>
    /// <param name="writeLock">The lock that makes one writer per machine: a writing job takes it. The shared one unless a test brings its own.</param>
    public MergeRouter(MergeJobRegistry jobs, MergeEngineThread engine, Func<string?>? projectPath = null, MachineWriteLock? writeLock = null)
    {
        _jobs = jobs;
        _engine = engine;
        _projectPath = projectPath ?? (() => null);
        _writeLock = writeLock ?? MachineWriteLock.Shared;
    }

    public MergeJobRegistry Jobs => _jobs;

    /// <summary>How long a writing job waits for the Super Tia session that writes to TIA Portal now. A test shortens it.</summary>
    public static TimeSpan WriteWait { get; set; } = MachineWriteLock.DefaultWait;

    /// <summary>True while a job runs on the engine thread.</summary>
    public bool IsJobRunning => _engine.IsBusy;

    public IReadOnlyList<string> Registered => _handlers.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();

    public void Register(string action, MergeHandler handler) => _handlers[action] = handler;

    /// <summary>Names the live screen a status action answers while a job of its window runs (see the status branch in Dispatch).</summary>
    public void RegisterStatusScreen(string action, Func<object?> screen) => _statusScreens[action] = screen;

    public void RegisterAll(IEnumerable<string> actions, MergeHandler handler)
    {
        foreach (var action in actions) Register(action, handler);
    }

    /// <summary>The handler registered for an action; false when there is none.</summary>
    public bool TryGetHandler(string action, out MergeHandler handler) => _handlers.TryGetValue(action, out handler!);

    public MergeReply Dispatch(string? action, string? argsJson)
    {
        if (string.IsNullOrWhiteSpace(action))
            return MergeReply.Fail("No roll-out action given. Actions: " + string.Join(", ", MergeActions.Names) + ".");
        var name = MergeActions.Find(action)?.Name;
        if (name == null)
            return MergeReply.Fail("Unknown roll-out action '" + action + "'. Actions: " + string.Join(", ", MergeActions.Names) + ".");
        var args = MergeArgs.Parse(argsJson);

        // Questions about jobs never touch TIA Portal and never wait for a job.
        if (name == "job.status") return MergeReply.Ok(_jobs.Status(args.String("id"), args.Int("after") ?? 0));
        if (name == "job.stop") return MergeReply.Ok(_jobs.Stop(args.String("id")));
        if (name == "job.list") return MergeReply.Ok(_jobs.List());

        if (!_handlers.TryGetValue(name, out var handler))
            return MergeReply.Fail("The roll-out action '" + name + "' is not available in this build of the worker.");

        var info = MergeActions.Find(name)!;
        // A copy or an undo of the window only runs after "yes" (the question before it is its own action): without it
        // nothing is written and no job starts. The commands of the command line show the plan without yes, as TiaMerge did.
        if (info.Writes && info.Prefix != "cli" && !args.Bool("yes"))
            return MergeReply.Fail("Nothing was written: " + name + " needs yes = true, after the user approved the question of "
                + name + "_confirmation (its title, text and buttons).");
        // A status read while a job of its window runs: the full screen would queue behind the job (the
        // dispatcher blocks until the job ends), so a client that reopens mid-job would wait out the whole
        // job and never see isBusy or the running job's id — the roll-out panel's re-follow would never
        // attach. The members the snapshot reads are replaced, never changed in place, so the same
        // cross-thread read that job.status already makes is safe here. A short action (milliseconds) and a
        // cli.* job (the window flow rests during it) still answer from the engine queue as before.
        if (!info.IsJob && _statusScreens.TryGetValue(name, out var statusScreen) && _runningJob is { } running
            && (running.Action.StartsWith("win.", StringComparison.Ordinal) || running.Action.StartsWith("hmi.", StringComparison.Ordinal)))
            return MergeReply.Ok(statusScreen());

        if (!info.IsJob)
        {
            try
            {
                return MergeReply.Ok(_engine.Run(() => handler(args, null)));
            }
            catch (Exception ex)
            {
                return MergeReply.Fail(Describe(ex));
            }
        }

        var job = _jobs.Start(name, ProjectOf(args));
        _engine.Post(() => RunJob(job, info, handler, args));
        return MergeReply.Ok(MergeJson.Model(
            ("job", MergeJson.Model(
                ("id", job.Id), ("action", job.Action), ("state", MergeJobRegistry.StateName(job.CurrentState)), ("startedUtc", job.StartedUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),
                ("projectPath", job.ProjectPath), ("canStop", info.CanStop))),
            ("poll", "job.status with id " + job.Id + " and after = cursor of the last answer"),
            ("stop", info.CanStop ? "job.stop with id " + job.Id + " stops after the PLC or panel it is working on" : "this action cannot be stopped in the middle")));
    }

    private string? ProjectOf(MergeArgs args) => args.String("projectPath") ?? _projectPath();

    private void RunJob(MergeJob job, MergeActionInfo info, MergeHandler handler, MergeArgs args)
    {
        // One writer per machine: the job waits for the session that writes now; job.status says "running" meanwhile.
        MachineWriteLock.Held? gate = null;
        if (info.Writes)
        {
            gate = _writeLock.Enter(info.Name, WriteWait, out var busy);
            if (gate == null)
            {
                job.Started();
                job.SetError(busy!);
                job.Finished(MergeJobState.Failed);
                return;
            }
        }

        using (gate)
        {
            if (job.CurrentState == MergeJobState.Stopped) return; // cancelled by job.stop while it waited
            job.Started();
            MergeJobRegistry.Current = job;
            _runningJob = job;
            try
            {
                job.SetResult(handler(args, job));
                // The action says it stopped on request (its result names the PLCs or panels that were not touched).
                job.Finished(job.StoppedOnRequest ? MergeJobState.Stopped : MergeJobState.Done);
            }
            catch (MergeJobFailedException failed)
            {
                // The flow ended with its red bar: the screen is the result, the job failed (a refusal says why).
                job.SetResult(failed.Result);
                if (failed.Refusal != null) job.SetRefusal(failed.Refusal);
                job.SetError(failed.Message);
                job.Finished(MergeJobState.Failed);
            }
            catch (Exception ex)
            {
                job.SetError(Describe(ex));
                job.Finished(MergeJobState.Failed);
            }
            finally
            {
                MergeJobRegistry.Current = null;
                _runningJob = null;
            }
        }
    }

    /// <summary>The messages of the exception chain, from the outer to the inner one, each once.</summary>
    public static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var e = exception; e != null && !parts.Contains(e.Message); e = e.InnerException!) parts.Add(e.Message);
        return string.Join(" <- ", parts);
    }
}
