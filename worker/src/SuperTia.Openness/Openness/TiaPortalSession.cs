using System;
using System.IO;
using System.Linq;
using Siemens.Engineering;

namespace SuperTia.Openness.Openness;

public class TiaPortalSession : IDisposable
{
    private readonly bool _allowTiaConfirmations;
    private readonly int? _tiaVersion;
    /// <summary>The version this session was asked for, named honestly: the requested version,
    /// else the auto worker's detected version, else "unknown" - never the meaningless "auto".</summary>
    private string ResolvedVersionName =>
        _tiaVersion?.ToString()
            ?? AssemblyResolver.DetectedVersion?.MajorVersion.ToString()
            ?? "unknown";


    private TiaPortal? _tiaPortal;
    private bool _disposed;
    /// <summary>The worker session cache owns detaching this session: Dispose() keeps TIA Portal attached.</summary>
    private bool _keepAttached;
    /// <summary>The project file the current request works on; Connect() prefers an instance that has it open.</summary>
    internal string? PreferredProjectPath { private get; set; }

    public TiaPortalSession(bool allowTiaConfirmations = false, int? tiaVersion = null)
    {
        _allowTiaConfirmations = allowTiaConfirmations;
        _tiaVersion = tiaVersion;
    }

    /// <summary>
    /// Marks the session as cache-owned: Dispose() then keeps TIA Portal attached, and only
    /// <see cref="Release"/> (the cache dropping it) really detaches. Only the session cache calls this.
    /// </summary>
    internal void KeepAttached() => _keepAttached = true;

    /// <summary>Really ends the attach (TIA Portal keeps running). Only the session cache calls this.</summary>
    internal void Release()
    {
        _keepAttached = false;
        Dispose();
    }

    /// <summary>
    /// True when the cached session still serves a request: TIA Portal answers, and what it has open is what
    /// the request names (or nothing is open at all, which the handler reports). Refreshes Project, so a
    /// cached session that outlived a project change answers from what TIA Portal has open now. The host
    /// process serves one TIA Portal version, so the version is not part of the check.
    /// </summary>
    internal bool Fits(int? tiaVersion, string? projectPath)
    {
        if (_disposed || _tiaPortal == null) return false;
        try
        {
            Project = _tiaPortal.Projects.FirstOrDefault();

            // Every read here is a COM round-trip that fails when TIA Portal closed the project mid-read,
            // so the whole probe sits inside the try: any failure means "does not fit", the cache drops
            // the session and the request attaches fresh.
            return projectPath == null || Project == null || SamePath(Project.Path.FullName, projectPath);
        }
        catch (Exception)
        {
            // TIA Portal closed, is mid-operation, or its object no longer answers: the cached session is over.
            return false;
        }
    }

    /// <summary>Path equality the way file paths compare on Windows: case-insensitive, both separators.</summary>
    private static bool SamePath(string? left, string? right)
    {
        if (left == null || right == null) return false;
        return string.Equals(
            left.Replace('/', '\\'),
            right.Replace('/', '\\'),
            StringComparison.OrdinalIgnoreCase);
    }

    public Project? Project { get; internal set; }

    public TiaPortal? TiaPortal => _tiaPortal;

    public bool IsConnected => _tiaPortal != null;

    public void Connect()
    {
        ThrowIfDisposed();

        if (IsConnected)
        {
            return;
        }

        var processes = TiaPortal.GetProcesses();
        if (!processes.Any())
        {
            throw new InvalidOperationException($"{AssemblyResolver.DetectedVersion?.DisplayName ?? "TIA Portal"} is not running. Start TIA Portal and open the project.");
        }

        var skipped = 0;
        foreach (var proc in processes)
        {
            // When the request names a project file, attach only an instance that has it open (or one whose
            // project is not readable): attaching raises the "Openness Siemens question" in every instance,
            // and a session on the wrong instance would read the wrong project.
            if (PreferredProjectPath != null)
            {
                string? holding = null;
                try { holding = proc.ProjectPath?.FullName; }
                catch (Exception) { /* not readable: still try to attach */ }
                if (holding != null && !SamePath(holding, PreferredProjectPath))
                {
                    skipped++;
                    continue;
                }
            }

            try
            {
                _tiaPortal = proc.Attach();
                _tiaPortal.Confirmation += OnConfirmation;
                _tiaPortal.Notification += OnNotification;
                _tiaPortal.Disposed += OnDisposed;
                Console.Error.WriteLine($"Successfully attached to TIA Portal (requested V{ResolvedVersionName}).");
                break;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Attach attempt failed (requested V{ResolvedVersionName}): {ex.Message}");
                _tiaPortal = null;
            }
        }

        if (_tiaPortal is null)
        {
            throw new InvalidOperationException(
                $"Could not attach to TIA Portal V{ResolvedVersionName}. " +
                $"Tried {processes.Count() - skipped} of {processes.Count()} running instance(s) (the rest hold another project); " +
                "the usual cause when the project IS open is that TIA Portal is busy (saving, compiling or a dialog is up) - " +
                "wait a moment and read again. Also check that a project is open and Openness is enabled." +
                (skipped > 0
                    ? $" ({skipped} skipped: the request names a project that another instance holds)"
                    : string.Empty));
        }

        var projects = _tiaPortal.Projects;
        Project = PreferredProjectPath == null
            ? projects.FirstOrDefault()
            : projects.FirstOrDefault(p => SamePath(p.Path.FullName, PreferredProjectPath)) ?? projects.FirstOrDefault();
        Console.Error.WriteLine($"Connected to running TIA Portal instance (requested V{ResolvedVersionName}).");
    }

    public void OpenProject(string projectPath)
    {
        ThrowIfDisposed();

        if (!IsConnected)
        {
            Connect();
        }

        // TIA Portal Openness allows only ONE project open per instance. Calling
        // Open() when a project is already open throws "Another project is already
        // open." Connect() already populated Project from Projects.FirstOrDefault(),
        // so when a project is open reuse it instead of reopening. This is what
        // keeps repeat tool calls (list_plcs, get_block_content, ...) working
        // against an already-open project instead of wedging on re-Open().
        if (ProjectReopenPolicy.Decide(Project is not null) == ProjectReopenPolicy.Decision.Reuse)
        {
            return;
        }

        if (!File.Exists(projectPath))
        {
            throw new FileNotFoundException("TIA Portal project file was not found.", projectPath);
        }

        Project = _tiaPortal!.Projects.Open(new FileInfo(projectPath));
    }

    public void EnsureConnected()
    {
        ThrowIfDisposed();

        if (!IsConnected)
        {
            Connect();
        }
    }

    private static void OnNotification(object? sender, NotificationEventArgs e)
    {
        Console.Error.WriteLine($"TIA Notification: {e.Text}");
    }

    private void OnConfirmation(object? sender, ConfirmationEventArgs e)
    {
        e.Result = _allowTiaConfirmations
            ? ConfirmationResult.Yes
            : ConfirmationResult.No;
    }

    private void OnDisposed(object? sender, EventArgs e)
    {
        Console.Error.WriteLine("Attached TIA Portal instance was disposed.");
        _tiaPortal = null;
        Project = null;
    }

    private void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (_keepAttached)
        {
            // The worker session cache owns detaching: Dispose at the end of a request
            // keeps TIA Portal attached so the next request reuses the session.
            return;
        }

        _disposed = true;

        if (disposing && _tiaPortal != null)
        {
            _tiaPortal.Notification -= OnNotification;
            _tiaPortal.Confirmation -= OnConfirmation;
            _tiaPortal.Disposed -= OnDisposed;
        }

        Project = null;
        _tiaPortal?.Dispose();
        _tiaPortal = null;
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(TiaPortalSession));
        }
    }
}
