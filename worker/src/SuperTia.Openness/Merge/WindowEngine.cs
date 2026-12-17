using System.Reflection;
using Siemens.Engineering;
using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;
using SuperTia.Openness.Openness;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The window's engine: the real one. Every job connects to the TIA Portal instance that has the project open,
/// does its work and disconnects, as the command line does. Between jobs nothing is connected.
/// What goes wrong becomes a <see cref="WindowException"/>, or a <see cref="WindowRefusedException"/> when the
/// engine refused before it wrote anything.
/// </summary>
public sealed class TiaEngine : IWindowEngine
{
    private readonly SyncSettings _sync;
    private readonly Action<string>? _log;

    public TiaEngine(SyncSettings sync, Action<string>? log = null)
    {
        _sync = sync;
        _log = log;
    }

    /// <summary>The projects TIA Portal has open. Nothing is connected, so TIA Portal asks for nothing.</summary>
    public IReadOnlyList<OpenProject> FindProjects()
    {
        try
        {
            return OpenProjectFinder.Find();
        }
        catch (Exception ex) when (IsMissingApi(ex))
        {
            throw NoPortal(ex);
        }
        catch (Exception ex)
        {
            throw new WindowException("TIA Portal could not be asked which project is open: " + Describe(ex));
        }
    }

    /// <summary>The PLCs the project has, also those of no group. Nothing is read from them and nothing is written.</summary>
    public IReadOnlyList<PlcInfo> ListPlcs(string projectPath)
    {
        try
        {
            using var session = Attach(projectPath, _log);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var found = Inventory.FindPlcSoftware(session)
                .Select(plc => new PlcInfo { Plc = plc.PlcName, Device = plc.DeviceName }).ToList();
            _log?.Invoke(found.Count + " PLCs of the project named in " + TiaSession.Long(clock.Elapsed) + ".");
            return found;
        }
        catch (TiaSessionException ex)
        {
            throw NotConnected(ex, "Click Set up this project again");
        }
    }

    public ProjectReading ReadAll(string projectPath, IReadOnlyList<FamilyConfig> families, string snapshotDir,
        Snapshot? baseline, string readingsFolder, Action<SnapshotProgress> progress, string? siblingsRoot = null)
    {
        try
        {
            // How long each step before the first object takes, for the log: a TIA Portal that is busy makes the first long.
            var clock = System.Diagnostics.Stopwatch.StartNew();
            using var session = Attach(projectPath, _log);
            var connected = clock.Elapsed;
            var all = Inventory.FindPlcSoftware(session);
            var found = clock.Elapsed;
            _log?.Invoke("Connected to TIA Portal in " + TiaSession.Long(connected) + "; " + all.Count + " PLCs found in "
                + TiaSession.Long(found - connected) + "." + (session.EndedApplications.Length > 0
                    ? " TIA Portal still lists as connected, although the process ended: " + session.EndedApplications + "."
                    : ""));
            foreach (var plc in all) plc.Family = families.FirstOrDefault(f => f.MatchesPlc(plc.PlcName))?.Name ?? "";
            var plcs = all.Where(p => p.Family.Length > 0).ToList();
            // A project without groups is read as one group.
            if (plcs.Count == 0 && all.Count > 0)
            {
                foreach (var plc in all) plc.Family = "";
                plcs = all;
            }
            var modified = session.IsModified;
            // The callback only stores what it is told: a failure in the window must not end the reading.
            void Tell(SnapshotProgress p) { try { progress(p); } catch (Exception ex) { Note("the window could not be told of the progress", ex); } }
            // The newest earlier reading may be one of a single PLC: the newest one with every PLC of this reading
            // gives the most (nothing is looked at when the window was asked to read everything).
            var baselineWithAll = BaselineReuse.Covering(baseline, readingsFolder, projectPath, snapshotDir, plcs.Select(p => p.PlcName).ToList(), siblingsRoot);
            var result = Snapshotter.Run(session.ProjectPath, snapshotDir, plcs, Tell, baselineWithAll,
                BaselineReuse.EarlierSnapshots(readingsFolder, projectPath, snapshotDir, siblingsRoot));
            _log?.Invoke(plcs.Count + " PLCs read in " + TiaSession.Long(clock.Elapsed - found) + "."
                + ReuseLine(result.Reused, result.ReusedBaselineAt, result.Snapshot.Entries.Count));
            return new ProjectReading { Snapshot = result.Snapshot, IsModified = modified, Reused = result.Reused, ReusedBaselineAt = result.ReusedBaselineAt };
        }
        catch (TiaSessionException ex)
        {
            throw NotConnected(ex, "Click Read the PLCs again");
        }
        catch (SnapshotException ex)
        {
            // Nothing was written: a reading only reads.
            throw new WindowException("Reading stopped: " + ex.Message + " Nothing was changed in the project. Click Read the PLCs again.");
        }
    }

    /// <summary>
    /// The reuse note for the reading log: how many objects were taken over and from which reading. Empty when
    /// nothing was reused or the baseline's time cannot be read, so the line looks as before.
    /// </summary>
    private static string ReuseLine(int reused, string reusedBaselineAt, int total)
    {
        if (reused == 0) return "";
        if (!DateTime.TryParse(reusedBaselineAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var taken)) return "";
        return " (" + reused + " of " + total + " objects taken from the reading of "
            + taken.ToLocalTime().ToString("HH:mm") + ")";
    }

    public bool HasUnsavedChanges(string projectPath)
    {
        try
        {
            using var session = Attach(projectPath);
            return session.IsModified;
        }
        catch (TiaSessionException ex)
        {
            throw NotConnected(ex, "Click 'I saved it, check again'");
        }
    }

    /// <summary>
    /// Compiles one PLC (every block of its software) the way the compile command does, through the ONE compile
    /// route of <see cref="CompileChecker"/>. A compile with errors is an outcome, not a fault: it comes back in
    /// the report. Nothing of the program is written; the compiled state of the project changes.
    /// </summary>
    public PlcCompileReport CompilePlc(string projectPath, string plcName)
    {
        try
        {
            using var session = Attach(projectPath, _log);
            var report = CompileChecker.Compile(session.Project, plcName, blockPath: null);
            return new PlcCompileReport
            {
                State = report.OverallState,
                // A PLC whose compile threw (EngineeringException) is reported with State "Error" but no counted
                // errors and the reason in its DiagnosticNotes: count it as an error and say the notes too.
                Errors = report.TotalErrorCount + report.Plcs.Count(p => p.State == "Error" && p.ErrorCount == 0),
                Warnings = report.TotalWarningCount,
                Messages = report.Plcs
                    .SelectMany(p => p.Messages.Select(m =>
                        (m.Severity.Length > 0 ? "[" + m.Severity + "] " : "") + m.Description + (m.Path.Length > 0 ? " (" + m.Path + ")" : ""))
                        .Concat(p.DiagnosticNotes))
                    .Take(10).ToList()
            };
        }
        catch (TiaSessionException ex)
        {
            throw NotConnected(ex, "Click Read the PLCs again");
        }
        catch (EngineeringException ex)
        {
            throw new WindowException("TIA Portal failed to compile " + plcName + ": " + ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            throw new WindowException(ex.Message);
        }
    }

    public SyncReport Copy(SyncPlan plan, IReadOnlyList<string> protectedObjects, string backupRoot, Action<string> log, Action<SyncStep> step, Func<bool> stop)
    {
        try
        {
            using var session = Attach(plan.ProjectPath, log);
            // The window has no control for the options that weaken safety: they stay off.
            var options = new SyncOptions
            {
                Compile = _sync.Compile,
                RollbackPlcOnCompileError = _sync.RollbackPlcOnCompileError,
                AllowUnsaved = false,
                // A PLC with a warning that needs acceptance is not in the plan unless he ticked it: that is the acceptance.
                AcceptOverwriteWarnings = true,
                AllowChangedSource = false,
                Protected = protectedObjects.ToList()
            };
            void Say(string line) { try { log(line); } catch (Exception ex) { Note("the window could not be told", ex); } }
            void Tell(SyncStep s) { try { step(s); } catch (Exception ex) { Note("the window could not be told of the step", ex); } }
            session.NoteSlowConnect(Say);
            bool Asked() { try { return stop(); } catch (Exception) { return false; } }
            return Syncer.Run(session, plan, options, backupRoot, Say, Tell, Asked);
        }
        catch (PlanRejectedException ex)
        {
            throw new WindowRefusedException(ex.Lines, ex.Reason == PlanRefusal.UnsavedProject ? RefusalReason.UnsavedProject
                : ex.Reason == PlanRefusal.Stale ? RefusalReason.Stale : RefusalReason.Other);
        }
        catch (TiaSessionException ex)
        {
            // The connection failed, so nothing was written.
            throw new WindowRefusedException(NotConnected(ex, "Click Copy again").Message);
        }
        catch (SnapshotException ex)
        {
            // The export that checks that nothing changed since the plan comes before the first write.
            throw new WindowRefusedException("The PLCs could not be read again to check that nothing changed since the plan: " + ex.Message
                + " Nothing was written. Click Read the PLCs again.");
        }
        catch (InvalidDataException ex)
        {
            // The snapshot the plan imports from is not readable any more; nothing was written.
            throw new WindowRefusedException("The snapshot the plan was made from cannot be read: " + ex.Message
                + " Nothing was written. Click Read the PLCs again.");
        }
    }

    public SyncReport Undo(SyncPlan plan, IReadOnlyList<string> plcs, string backupRoot, Action<string> log, Action<SyncStep> step)
    {
        try
        {
            using var session = Attach(plan.ProjectPath, log);
            void Say(string line) { try { log(line); } catch (Exception ex) { Note("the window could not be told", ex); } }
            void Tell(SyncStep s) { try { step(s); } catch (Exception ex) { Note("the window could not be told of the step", ex); } }
            session.NoteSlowConnect(Say);
            return Syncer.Rollback(session, plan, plcs, false, backupRoot, Say, Tell);
        }
        catch (PlanRejectedException ex)
        {
            throw new WindowRefusedException(ex.Lines);
        }
        catch (TiaSessionException ex)
        {
            throw new WindowRefusedException(NotConnected(ex, "Click Undo again").Message);
        }
        catch (InvalidDataException ex)
        {
            throw new WindowRefusedException("A backup of this copy cannot be read: " + ex.Message + " Nothing was written.");
        }
    }

    // ---- helpers -------------------------------------------------------------------------------------

    private static TiaSession Attach(string projectPath, Action<string>? log = null) =>
        TiaSession.Attach(projectPath, log == null ? null : line => { try { log(line); } catch (Exception ex) { Note("the window could not be told", ex); } });

    private static WindowException NotConnected(TiaSessionException ex, string again) =>
        ex.Message.StartsWith("No running TIA Portal instance", StringComparison.Ordinal)
            ? new WindowException("This project is not open in TIA Portal any more. Open it in TIA Portal, then click Search again.")
            : new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed. " + again
                + " and answer the question in the TIA Portal window (Yes to all). (" + Short(ex.Message) + ")");

    private static WindowException NoPortal(Exception ex) =>
        new("TIA Portal " + TiaBuild.Name + " was not found on this PC. Super Tia needs TIA Portal " + TiaBuild.Name + " with the Openness option. (" + ex.Message + ")");

    private static bool IsMissingApi(Exception ex) =>
        ex is FileNotFoundException || ex is FileLoadException || ex is ReflectionTypeLoadException;

    /// <summary>The reason without the stack and paths TIA Portal puts in it, for between brackets.</summary>
    private static string Short(string message)
    {
        var length = Math.Min(message.Length, 160);
        return message.Substring(0, length) + (length < message.Length ? " ..." : "");
    }

    private static string Describe(Exception ex)
    {
        var text = ex.Message;
        for (var inner = ex.InnerException; inner != null; inner = inner.InnerException)
            if (inner.Message.Length > text.Length) text = inner.Message;
        return text;
    }

    private static void Note(string what, Exception ex)
    {
        try { Console.Error.WriteLine(what + ": " + ex.Message); } catch (Exception) { }
    }
}

/// <summary>
/// Whether TIA Portal already trusts a program: the user answered its "Openness access" question with
/// "Yes to all" for exactly this file. Only read from the registry; the trust is the user's alone to give.
/// </summary>
public static class OpennessApproval
{
    /// <summary>
    /// The allow list the TIA Portal of this worker reads: from V21 on the one list every version shares, before that
    /// the list of its own version (TIA Portal keeps one per version).
    /// </summary>
    private static readonly string Key = TiaBuild.Major >= 21
        ? @"SOFTWARE\Siemens\Automation\Openness\AllowList\"
        : @"SOFTWARE\Siemens\Automation\Openness\" + TiaBuild.Major + ".0\\Whitelist\\";

    /// <summary>
    /// The file TIA Portal trusts: the program that runs this code is the stable starter SuperTia.Worker.exe
    /// (the version assembly is loaded into its process), by its full path.
    /// </summary>
    public static string ProgramFile()
    {
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            return process.MainModule?.FileName ?? Environment.GetCommandLineArgs()[0];
        }
        catch (Exception)
        {
            return Environment.GetCommandLineArgs()[0];
        }
    }

    /// <summary>
    /// True or false when it can be told; null when the list cannot be read. An entry counts only when path, content
    /// and modification date are all the file's: TIA Portal asks again when only the date changed (see PortalTrust).
    /// </summary>
    public static bool? IsApproved(string exePath)
    {
        try
        {
            if (!File.Exists(exePath)) return false;
            var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.Create().ComputeHash(File.ReadAllBytes(exePath)));
            var written = File.GetLastWriteTimeUtc(exePath);
            // The 64-bit view is where the lists lie, whatever process this runs in.
            using var machine = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
            using var root = machine.OpenSubKey(Key + Path.GetFileName(exePath));
            if (root == null) return false;
            foreach (var name in root.GetSubKeyNames())
            {
                using var entry = root.OpenSubKey(name);
                if (entry?.GetValue("FileHash") is string fileHash && string.Equals(fileHash, hash, StringComparison.Ordinal)
                    && entry.GetValue("Path") is string path && PathUtil.SamePath(path, exePath)
                    && entry.GetValue("DateModified") is string dateModified && PortalTrust.SameWriteTime(dateModified, written)) return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
        {
            return null;
        }
    }
}
