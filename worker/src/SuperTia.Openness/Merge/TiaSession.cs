using Siemens.Engineering;
using SuperTia.Merge;

namespace SuperTia.Openness.Merge;

/// <summary>No running TIA Portal instance has the wanted project open, or the Openness API is not available. The message is shown to the user.</summary>
public sealed class TiaSessionException : Exception
{
    public TiaSessionException(string message) : base(message) { }
}

/// <summary>
/// An attachment to the TIA Portal instance that has the project open in its user interface.
/// Attaching does not change the project; disposing detaches and leaves TIA Portal running.
/// Every confirmation TIA Portal raises is answered with "No" and logged.
/// </summary>
public sealed class TiaSession : IDisposable
{
    private readonly TiaPortal _tia;
    private readonly Action<string>? _log;
    private bool _disposed;


    private TiaSession(TiaPortal tia, Project project, Action<string>? log)
    {
        _tia = tia;
        _log = log;
        Project = project;
        ProjectPath = project.Path.FullName;
        // The handler is registered right after the attach, before anything else can raise a confirmation.
        tia.Confirmation += OnConfirmation;
        tia.Notification += OnNotification;
    }

    public Project Project { get; }

    /// <summary>Full path of the project file as TIA Portal reports it.</summary>
    public string ProjectPath { get; }

    public bool IsModified => Project.IsModified;

    /// <summary>
    /// How long TIA Portal took to let TiaMerge connect. Its question whether TiaMerge may connect, or a TIA Portal
    /// that is busy (it saves or compiles), makes this long.
    /// </summary>
    public TimeSpan ConnectTime { get; private set; }

    /// <summary>
    /// Applications TIA Portal still listed as connected when TiaMerge connected although their process ended: for
    /// example a TiaMerge window that was closed while TIA Portal did not answer. Empty when there are none or when the
    /// list could not be read.
    /// </summary>
    public string EndedApplications { get; internal set; } = "";

    /// <summary>Writes a message to the log of the command (console and log file).</summary>
    public void Log(string message) => _log?.Invoke(message);

    /// <summary>
    /// Attaches to the running TIA Portal instance that has projectPath open. With a null projectPath the first
    /// instance that has any project open is used. Attachments to instances that hold another project are
    /// released again; their project paths are named in the error message when nothing matches.
    /// </summary>
    public static TiaSession Attach(string? projectPath, Action<string>? log)
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var session = AttachCore(projectPath, log);
            session.ConnectTime = clock.Elapsed;
            return session;
        }
        catch (Exception ex) when (ex is FileNotFoundException || ex is FileLoadException || ex is System.Reflection.ReflectionTypeLoadException)
        {
            // The Siemens Openness assembly could not be loaded (TIA Portal V18 not installed here, or the
            // folder moved). Commands that work on an existing snapshot do not need it.
            throw new TiaSessionException("The TIA Portal " + TiaBuild.Name + " Openness API was not found in '" + TiaAssemblies.ApiDir
                + "'. Connecting to TIA Portal needs TIA Portal " + TiaBuild.Name + " with the Openness option; a diff on an existing snapshot works without it."
                + " (" + ex.Message + ")");
        }
    }

    private static TiaSession AttachCore(string? projectPath, Action<string>? log)
    {
        var openProjects = new List<string>();
        var otherProjects = new List<string>();
        var errors = new List<string>();
        foreach (var process in TiaPortal.GetProcesses())
        {
            // Attach only to an instance that can hold the wanted project: attaching raises the "Openness access"
            // prompt in that instance, also when it holds another project.
            string? runningProject = null;
            try { runningProject = process.ProjectPath?.FullName; }
            catch (Exception) { /* not readable: try to attach */ }
            if (projectPath != null && runningProject != null && !PathUtil.SamePath(runningProject, projectPath))
            {
                otherProjects.Add(runningProject);
                continue;
            }

            // Asked before TiaMerge connects, so that the list does not name TiaMerge itself.
            var ended = Ended(process);
            TiaPortal? tia = null;
            try
            {
                tia = process.Attach();
                foreach (var project in tia.Projects)
                {
                    openProjects.Add(project.Path.FullName);
                    if (projectPath == null || PathUtil.SamePath(project.Path.FullName, projectPath))
                        return new TiaSession(tia, project, log) { EndedApplications = ended };
                }
                tia.Dispose();
            }
            catch (Exception ex)
            {
                errors.Add(ex.Message);
                log?.Invoke("Could not attach to TIA Portal process " + process.Id + ": " + ex.Message);
                tia?.Dispose();
            }
        }
        if (openProjects.Count == 0 && errors.Count > 0)
            throw new TiaSessionException("Could not attach to TIA Portal: " + string.Join("; ", errors.Take(3))
                + ". If TIA Portal asked whether Super Tia may connect, answer Yes.");
        var open = openProjects.Concat(otherProjects).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var wanted = projectPath == null ? "a project" : "this project: " + projectPath;
        throw new TiaSessionException("No running TIA Portal instance has " + wanted + " open. Open project(s): "
            + (open.Count == 0 ? "none" : string.Join(", ", open))
            + ". Open the project in TIA Portal and answer Yes when it asks whether Super Tia may connect.");
    }

    /// <summary>
    /// What TIA Portal lists as connected from processes that no longer run. It is a note for the log: a TIA Portal
    /// that is busy may not give the list, and that must never keep TiaMerge from connecting.
    /// </summary>
    private static string Ended(TiaPortalProcess process)
    {
        try
        {
            var lines = new List<string>();
            foreach (var other in process.AttachedSessions)
            {
                // One session that cannot be read must not hide the others.
                try
                {
                    if (Running(other.ProcessId)) continue;
                    lines.Add(Path.GetFileName(other.ProcessPath?.FullName ?? "?") + " (process " + other.ProcessId + ", connected since "
                        + other.AttachTime.ToLocalTime().ToString("HH:mm:ss") + ")");
                }
                catch (Exception) { }
            }
            return string.Join(", ", lines);
        }
        catch (Exception) { return ""; }
    }

    /// <summary>False only when Windows says for certain that no process has this number.</summary>
    private static bool Running(int processId)
    {
        try { using var process = System.Diagnostics.Process.GetProcessById(processId); return true; }
        catch (ArgumentException) { return false; }
        catch (Exception) { return true; }
    }

    /// <summary>A duration for the log: "2.1 s", and from a minute on "2 min 38 s".</summary>
    public static string Long(TimeSpan time) =>
        time.TotalMinutes < 1 ? time.TotalSeconds.ToString("0.0") + " s" : (int)time.TotalMinutes + " min " + time.Seconds + " s";

    /// <summary>
    /// Says in the log how long TIA Portal took to let TiaMerge connect, when that was long (5 seconds or more):
    /// a TIA Portal that is busy, or its question whether TiaMerge may connect, is the reason. A problem in the
    /// logging is never a reason to stop.
    /// </summary>
    public void NoteSlowConnect(Action<string>? log)
    {
        if (log == null || ConnectTime.TotalSeconds < 5) return;
        try
        {
            log("TIA Portal took " + Long(ConnectTime) + " to let Super Tia connect." + (EndedApplications.Length > 0
                ? " It still lists as connected, although the process ended: " + EndedApplications + "."
                : ""));
        }
        catch (Exception) { }
    }

    private void OnConfirmation(object? sender, ConfirmationEventArgs e)
    {
        // The answer comes first: a problem in the logging must never leave a confirmation unanswered.
        e.Result = ConfirmationResult.No;
        TryLog("TIA Portal asked for a confirmation and got the answer No: " + Join(e.Caption, e.Text, e.DetailText));
    }

    private void OnNotification(object? sender, NotificationEventArgs e) =>
        TryLog("TIA Portal: " + Join(e.Caption, e.Text, e.DetailText));

    private void TryLog(string message)
    {
        try { _log?.Invoke(message); }
        catch (Exception) { /* The command's log is not part of what TIA Portal is waiting for. */ }
    }

    private static string Join(params string[] parts) =>
        string.Join(" - ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _tia.Confirmation -= OnConfirmation;
            _tia.Notification -= OnNotification;
        }
        catch (Exception) { }
        try { _tia.Dispose(); } catch (Exception) { }
    }
}
