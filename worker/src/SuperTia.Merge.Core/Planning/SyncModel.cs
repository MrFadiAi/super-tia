using System.Text.Json.Serialization;

namespace SuperTia.Merge.Planning;

/// <summary>How sync carries out a plan.</summary>
public sealed class SyncOptions
{
    /// <summary>Compile the target after the import and verify the objects by exporting them again.</summary>
    public bool Compile { get; set; } = true;

    /// <summary>Restore the PLC from its backup when the change adds compile errors or verification fails.</summary>
    public bool RollbackPlcOnCompileError { get; set; } = true;

    /// <summary>Carry out a plan although the project has unsaved changes.</summary>
    public bool AllowUnsaved { get; set; } = false;

    /// <summary>Carry out a plan with warnings of the kinds that need it (unique target variant, target newer).</summary>
    public bool AcceptOverwriteWarnings { get; set; } = false;

    /// <summary>
    /// Carry out a plan although the source PLC is not as when the plan was made. Without this the sync refuses
    /// such a plan, because what was reviewed is not what would be imported. Meant for trying the tool on a copy
    /// of a project with a plan that was made from a snapshot that was changed by hand.
    /// </summary>
    public bool AllowChangedSource { get; set; } = false;

    /// <summary>
    /// Object names (globs) that the configuration protects. Sync refuses a plan that writes one of them,
    /// also when the plan file was edited by hand after the plan command made it.
    /// </summary>
    public List<string> Protected { get; set; } = new();
}

/// <summary>What happened to one target PLC.</summary>
public enum PlcSyncState
{
    /// <summary>Every operation was done; the PLC compiles and the objects are as their source.</summary>
    Succeeded,
    /// <summary>An operation failed and automatic rollback is off, or there was nothing to roll back to. The PLC needs a person.</summary>
    Failed,
    /// <summary>The change was undone: the PLC is as before the sync.</summary>
    RolledBack,
    /// <summary>The change was made and could not be undone completely. Close the project without saving.</summary>
    RollbackFailed,
    /// <summary>Nothing was done: the connection to TIA Portal was lost, an earlier PLC stopped the run, or the rollback command was refused for this PLC.</summary>
    Stopped,
    /// <summary>There was nothing to do for this PLC, for example because no sync ever wrote to it.</summary>
    Skipped
}

public sealed class SyncPlcResult
{
    public string Plc { get; set; } = "";
    public PlcSyncState State { get; set; }

    /// <summary>Why the PLC was not synced, was rolled back or was left as it is; empty when all went well.</summary>
    public string Message { get; set; } = "";

    /// <summary>The operations that were carried out, in order.</summary>
    public List<string> Done { get; set; } = new();

    /// <summary>Compile errors of the target before the change. They only exist when the target had objects that were not compiled.</summary>
    public int ErrorsBefore { get; set; }

    /// <summary>Compile errors after the change, and the ones among them that the change added.</summary>
    public int ErrorsAfter { get; set; }
    public List<string> NewErrors { get; set; } = new();
    public int Warnings { get; set; }

    /// <summary>False when the objects were not compared with their source (--no-compile).</summary>
    public bool Verified { get; set; }

    /// <summary>Objects that are not as their source after the sync.</summary>
    public List<string> Differences { get; set; } = new();

    /// <summary>Instance DBs of changed FBs that the compile updated.</summary>
    public List<string> InstanceDbsUpdated { get; set; } = new();

    public string BackupDir { get; set; } = "";

    /// <summary>What was done to this PLC, step by step.</summary>
    public List<string> Log { get; set; } = new();
}

/// <summary>What sync or rollback did with a plan.</summary>
public sealed class SyncReport
{
    public string PlanId { get; set; } = "";
    public string ProjectPath { get; set; } = "";

    /// <summary>Folder that holds the backups: state\backups by default.</summary>
    public string BackupRoot { get; set; } = "";

    /// <summary>The export of the targets that sync took before the first write; empty for a rollback.</summary>
    public string PresyncSnapshotDir { get; set; } = "";

    public List<SyncPlcResult> Plcs { get; set; } = new();

    /// <summary>Why the run stopped before every target was processed; empty when it did not.</summary>
    public string StoppedReason { get; set; } = "";

    /// <summary>True when every PLC was synced. Only a complete sync of every target counts.</summary>
    [JsonIgnore]
    public bool AllSucceeded => StoppedReason.Length == 0 && Plcs.Count > 0 && Plcs.All(p => p.State == PlcSyncState.Succeeded);

    /// <summary>True when every PLC is as it should be after the command: synced, or (for a rollback) restored or left alone because there was nothing to do.</summary>
    [JsonIgnore]
    public bool NothingLeftToFix => StoppedReason.Length == 0 && Plcs.Count > 0
        && Plcs.All(p => p.State == PlcSyncState.Succeeded || p.State == PlcSyncState.RolledBack || p.State == PlcSyncState.Skipped);

    public SyncPlcResult Of(string plc) =>
        Plcs.FirstOrDefault(p => string.Equals(p.Plc, plc, StringComparison.OrdinalIgnoreCase))
        ?? new SyncPlcResult { Plc = plc, State = PlcSyncState.Stopped };
}

/// <summary>
/// Which compile errors a change added. TIA Portal counts errors that have no text of their own; when every
/// error has a text, the texts tell exactly which errors came and which went, otherwise only the numbers can
/// be compared and an error that replaced another one is not seen.
/// </summary>
public static class ErrorComparison
{
    /// <summary>Lines for the errors "after" has besides the ones of "before".</summary>
    public static List<string> NewErrors(int afterCount, IReadOnlyList<string> afterLines, int beforeCount, IReadOnlyList<string> beforeLines)
    {
        var newLines = afterLines.Except(beforeLines).ToList();
        if (afterLines.Count == afterCount && beforeLines.Count == beforeCount) return newLines;
        var byNumber = Math.Max(0, afterCount - beforeCount);
        if (newLines.Count >= byNumber) return newLines;
        // Errors without a text: one line each, so that the count is right.
        return newLines.Concat(Enumerable.Repeat("(an error without a text)", byNumber - newLines.Count)).ToList();
    }
}

/// <summary>Why a plan was refused before the first write.</summary>
public enum PlanRefusal
{
    Other,
    /// <summary>The project has changes that are not saved in TIA Portal.</summary>
    UnsavedProject,
    /// <summary>A PLC, or the PLC with the change, is not as when the plan was made.</summary>
    Stale,
    /// <summary>Objects that are only copied again cannot be, because the PLC with the change may have changed since the plan.</summary>
    ChangedSource
}

/// <summary>The plan is refused before the first write. The lines say why; the exit code is 2.</summary>
public sealed class PlanRejectedException : Exception
{
    public PlanRejectedException(IEnumerable<string> lines, PlanRefusal reason = PlanRefusal.Other)
        : base(string.Join(Environment.NewLine, lines))
    {
        Lines = lines.ToList();
        Reason = reason;
    }

    public PlanRejectedException(string message, PlanRefusal reason = PlanRefusal.Other) : base(message)
    {
        Lines = new List<string> { message };
        Reason = reason;
    }

    public IReadOnlyList<string> Lines { get; }

    /// <summary>Which kind of refusal it is, so that a window knows without reading the lines.</summary>
    public PlanRefusal Reason { get; }
}
