using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Window;

/// <summary>What a connection to a project tells: whether it has unsaved changes, and its PLCs.</summary>
public sealed class ProjectState
{
    public string ProjectPath { get; set; } = "";
    public bool IsModified { get; set; }
    public IReadOnlyList<PlcInfo> Plcs { get; set; } = Array.Empty<PlcInfo>();
}

/// <summary>Progress of an export: which PLC (the nth of all), how many objects are done of all the PLCs together.</summary>
public sealed class SnapshotProgress
{
    public string Plc { get; set; } = "";
    public int Done { get; set; }
    public int Total { get; set; }

    /// <summary>The place of the PLC among the PLCs that are read, from 1; 0 when unknown.</summary>
    public int PlcIndex { get; set; }

    /// <summary>How many PLCs are read in total; 0 when unknown.</summary>
    public int Plcs { get; set; }
}

/// <summary>What one reading of a project gives: its PLCs as a snapshot, and whether the project is saved.</summary>
public sealed class ProjectReading
{
    public Snapshot Snapshot { get; set; } = null!;
    public bool IsModified { get; set; }

    /// <summary>How many objects the reading took from the earlier reading instead of exporting.</summary>
    public int Reused { get; set; }

    /// <summary>When the earlier reading was taken ("yyyy-MM-ddTHH:mm:ssZ"), empty when the reading exported everything.</summary>
    public string ReusedBaselineAt { get; set; } = "";
}

/// <summary>What compiling one PLC gave: how it went, and what TIA Portal said about it.</summary>
public sealed class PlcCompileReport
{
    /// <summary>"Success", "Warning" or "Error" — the worst state of the compile.</summary>
    public string State { get; set; } = "";

    public int Errors { get; set; }
    public int Warnings { get; set; }

    /// <summary>The compile messages, as short lines for a person.</summary>
    public IReadOnlyList<string> Messages { get; set; } = Array.Empty<string>();
}

/// <summary>
/// What the window needs from TIA Portal. The window program supplies the real one; a test supplies a fake.
/// Every method blocks until it is done and is called on the window's worker thread. A refusal before anything
/// was written is a <see cref="WindowRefusedException"/>; anything else that goes wrong is a <see cref="WindowException"/>
/// with a message for the user.
/// </summary>
public interface IWindowEngine
{
    /// <summary>
    /// Compiles one PLC of the project in TIA Portal (all of its blocks, the way the compile command does) and
    /// reports how it went: the report names errors and warnings, never throws for them — a compile with errors
    /// is an outcome the window shows, not a fault of the engine. The compile changes compiled state only;
    /// nothing of the program is written.
    /// </summary>
    PlcCompileReport CompilePlc(string projectPath, string plcName);
    /// <summary>The projects TIA Portal has open; nothing is connected.</summary>
    IReadOnlyList<OpenProject> FindProjects();

    /// <summary>
    /// Connects once and tells which PLCs the project has (by PLC software name and device name), also those of no
    /// group; disconnects. Nothing is read from the PLCs and nothing is written. For the settings screen.
    /// </summary>
    IReadOnlyList<PlcInfo> ListPlcs(string projectPath);

    /// <summary>
    /// Connects once: tells whether the project has unsaved changes, and exports the PLCs of the configured
    /// groups (every PLC as one group when no group matches) to the snapshot folder. Never writes the project.
    /// </summary>
    ProjectReading ReadAll(string projectPath, IReadOnlyList<FamilyConfig> families, string snapshotDir,
        Snapshot? baseline, string readingsFolder, Action<SnapshotProgress> progress, string? siblingsRoot = null);

    /// <summary>Connects, reads whether the project has unsaved changes, disconnects.</summary>
    bool HasUnsavedChanges(string projectPath);

    /// <summary>
    /// Carries out the plan. protectedObjects are the object names the settings protect; the copy refuses a
    /// plan that writes one. stop is asked between two PLCs; when it says yes the PLCs after the current one
    /// are left alone and the report names them.
    /// </summary>
    SyncReport Copy(SyncPlan plan, IReadOnlyList<string> protectedObjects, string backupRoot, Action<string> log, Action<SyncStep> step, Func<bool> stop);

    SyncReport Undo(SyncPlan plan, IReadOnlyList<string> plcs, string backupRoot, Action<string> log, Action<SyncStep> step);
}

/// <summary>Something went wrong; the message is for the user.</summary>
public sealed class WindowException : Exception
{
    public WindowException(string message) : base(message) { }
}

/// <summary>Why the engine refused before it wrote anything.</summary>
public enum RefusalReason
{
    Other,
    /// <summary>The project has changes that are not saved in TIA Portal.</summary>
    UnsavedProject,
    /// <summary>A PLC is not as when the plan was made.</summary>
    Stale
}

/// <summary>
/// The engine refused the job before it wrote anything: the project is not saved, something changed since
/// the plan, another program is writing. The window stays on its screen and shows the lines.
/// </summary>
public sealed class WindowRefusedException : Exception
{
    public WindowRefusedException(IEnumerable<string> lines, RefusalReason reason = RefusalReason.Other) : base(string.Join("\n", lines))
    {
        Lines = lines.ToList();
        Reason = reason;
    }

    public WindowRefusedException(string message, RefusalReason reason = RefusalReason.Other) : base(message)
    {
        Lines = new List<string> { message };
        Reason = reason;
    }

    public IReadOnlyList<string> Lines { get; }
    public RefusalReason Reason { get; }
}
