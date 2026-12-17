using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// The roll-out tools that write to the open project. Each one carries out one approved step: the engine keeps
/// its own gates (yes, saved project, stale plan refused, backup before the first write, automatic restore of a
/// PLC that gets compile errors). Ask the user before every call; Super Tia asks again through its permission prompt.
/// </summary>
[McpServerToolType]
public static class MergeWriteTools
{
    private const string Wait = "Seconds to wait for the job inside this call (0 to 300; default 120); when it is still running the answer is its state and lines so far, and merge_job_status finishes it.";

    [McpServerTool(Name = "merge_sync")]
    [Description("Carries out a plan file (the roll-out's sync): checks nothing changed since the plan, backs up every object it replaces, copies the way TIA Portal copies, compiles and checks every PLC; a PLC that gets compile errors is restored at once. Needs yes = true after the user approved the plan. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Sync(
        OpennessWorkerClient workerClient,
        [Description("The plan file merge_plan wrote (its planFile), or the plan id.")] string planFile,
        [Description("Carry it out. Without yes nothing is written: the plan is shown. The user must approve first.")] bool yes = false,
        [Description("Accept the warnings that a target loses a version of its own or a newer change (the user must have looked at them).")] bool acceptOverwriteWarnings = false,
        [Description("Allow a project with unsaved changes (weakens safety; default false).")] bool allowUnsaved = false,
        [Description("Do not compile (weakens safety; default false).")] bool noCompile = false,
        [Description("Acknowledge the identity risk the guard named: one source version is written over per-machine values that differ across the ticked PLCs (line numbers, machine identity). Default false.")] bool acceptIdentityRisk = false,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description(Wait)] int waitSeconds = 120)
        => MergeToolSupport.RunAsync(workerClient, "cli.sync", new Dictionary<string, object?> { ["planFile"] = planFile, ["yes"] = yes, ["acceptOverwriteWarnings"] = acceptOverwriteWarnings, ["allowUnsaved"] = allowUnsaved, ["noCompile"] = noCompile, ["acceptIdentityRisk"] = acceptIdentityRisk, ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_rollback")]
    [Description("Restores PLCs from the backups of a sync (the roll-out's rollback): PLCs changed after the sync are left alone and named unless force is set. Needs yes = true after the user approved. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Rollback(
        OpennessWorkerClient workerClient,
        [Description("The plan id or plan file of the sync.")] string planFile,
        [Description("PLCs to restore (names or cell codes, comma-separated), or all.")] string? plc = null,
        [Description("Every target of the plan.")] bool all = false,
        [Description("Carry it out; without yes only what would be restored is shown. The user must approve first.")] bool yes = false,
        [Description("Roll back also PLCs that changed after the sync (weakens safety; default false).")] bool force = false,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description(Wait)] int waitSeconds = 120)
        => MergeToolSupport.RunAsync(workerClient, "cli.rollback", new Dictionary<string, object?> { ["planFile"] = planFile, ["plc"] = plc, ["all"] = all, ["yes"] = yes, ["force"] = force, ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_copy")]
    [Description("The window's 'Copy to N PLCs': carries out what the review shows (win.next, the ticks through merge_action) after the user approved. Backs up, copies, compiles and checks every PLC; job.stop (merge_job_stop) stops after the current PLC. Needs yes = true. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Copy(
        OpennessWorkerClient workerClient,
        [Description("Carry out the copy; the user must have approved the question of win.copy_confirmation first.")] bool yes = false,
        [Description("Acknowledge the identity risk the guard named: one source version is written over per-machine values that differ across the ticked PLCs (line numbers, machine identity). Default false.")] bool acceptIdentityRisk = false,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description(Wait)] int waitSeconds = 120)
        => MergeToolSupport.RunAsync(workerClient, "win.copy", new Dictionary<string, object?> { ["yes"] = yes, ["acceptIdentityRisk"] = acceptIdentityRisk }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_undo")]
    [Description("Undoes a copy of PLCs: without planId the copy that was just made (every PLC it updated); with planId an earlier copy on the given PLCs (or all that can still be undone). Needs yes = true after the user approved. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Undo(
        OpennessWorkerClient workerClient,
        [Description("Carry out the undo; the user must have approved first.")] bool yes = false,
        [Description("The id of an earlier copy to undo (from merge_earlier); omit for the copy just made.")] string? planId = null,
        [Description("PLCs of the earlier copy to put back (names, comma-separated); default every PLC that can still be undone.")] string? plc = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description(Wait)] int waitSeconds = 120)
        => planId == null
            ? MergeToolSupport.RunAsync(workerClient, "win.undo_last", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds)
            : UndoEarlier(workerClient, planId, plc, yes, tiaVersion, waitSeconds);

    /// <summary>
    /// True when the flow is already on the undo screen with that record chosen: the user's ticks there are
    /// the selection. A status that cannot be read answers false, so the choosing dance runs as before.
    /// </summary>
    private static async Task<bool> UndoScreenHolds(OpennessWorkerClient workerClient, string statusAction, string planId, int? tiaVersion)
    {
        try
        {
            var status = await workerClient.MergeAsync(statusAction, "{}", tiaVersion).ConfigureAwait(false);
            if (status.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return false;
            using var doc = System.Text.Json.JsonDocument.Parse(status);
            var root = doc.RootElement;
            if (!root.TryGetProperty("state", out var state) || state.GetString() != "Undo") return false;
            if (!root.TryGetProperty("selectedRecord", out var record) || record.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            return record.TryGetProperty("planId", out var id) && id.GetString() == planId;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException || ex is InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<string> UndoEarlier(OpennessWorkerClient workerClient, string planId, string? plc, bool yes, int? tiaVersion, int waitSeconds)
    {
        // When the flow is already on the undo screen with that record chosen, its ticks ARE the selection:
        // running show_undo and select_record again would throw the user's per-PLC ticks away and undo every
        // PLC, although the question counted only the ticked ones. Only a flow elsewhere does the dance.
        if (await UndoScreenHolds(workerClient, "win.status", planId, tiaVersion).ConfigureAwait(false))
            return await MergeToolSupport.RunAsync(workerClient, "win.undo", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds).ConfigureAwait(false);
        var chosen = await workerClient.MergeAsync("win.show_undo", "{}", tiaVersion).ConfigureAwait(false);
        if (chosen.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return chosen;
        chosen = await workerClient.MergeAsync("win.select_record", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["planId"] = planId }), tiaVersion).ConfigureAwait(false);
        if (chosen.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return chosen;
        if (plc != null)
        {
            var toggled = await workerClient.MergeAsync("win.toggle_undo_plc", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["plc"] = plc, ["on"] = true }), tiaVersion).ConfigureAwait(false);
            if (toggled.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return toggled;
        }
        return await MergeToolSupport.RunAsync(workerClient, "win.undo", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds).ConfigureAwait(false);
    }

    [McpServerTool(Name = "merge_hmi_copy")]
    [Description("The HMI window's copy: copies the tags of the panel with the change to the ticked panels (hmi.next, the ticks through merge_action) after the user approved. Re-checks every panel, journals, writes, reads back; a panel that fails is put back; merge_job_stop stops after the current panel. Connections are never changed and no tag is deleted. Needs yes = true. " + MergeToolSupport.SafetyNote)]
    public static Task<string> HmiCopy(
        OpennessWorkerClient workerClient,
        [Description("Carry out the copy; the user must have approved the question of hmi.copy_confirmation first.")] bool yes = false,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description(Wait)] int waitSeconds = 120)
        => MergeToolSupport.RunAsync(workerClient, "hmi.copy", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_hmi_undo")]
    [Description("Undoes a copy of HMI tags: without planId the copy just made; with planId an earlier copy on the given panels (or all that can still be undone). Needs yes = true after the user approved. " + MergeToolSupport.SafetyNote)]
    public static Task<string> HmiUndo(
        OpennessWorkerClient workerClient,
        [Description("Carry out the undo; the user must have approved first.")] bool yes = false,
        [Description("The id of an earlier copy of HMI tags; omit for the copy just made.")] string? planId = null,
        [Description("Panels of the earlier copy to put back (names, comma-separated); default every panel that can still be undone.")] string? hmi = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description(Wait)] int waitSeconds = 120)
        => planId == null
            ? MergeToolSupport.RunAsync(workerClient, "hmi.undo_last", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds)
            : HmiUndoEarlier(workerClient, planId, hmi, yes, tiaVersion, waitSeconds);

    private static async Task<string> HmiUndoEarlier(OpennessWorkerClient workerClient, string planId, string? hmi, bool yes, int? tiaVersion, int waitSeconds)
    {
        // As the PLC undo: the live undo screen's ticks are the selection; only a flow elsewhere does the dance.
        if (await UndoScreenHolds(workerClient, "hmi.status", planId, tiaVersion).ConfigureAwait(false))
            return await MergeToolSupport.RunAsync(workerClient, "hmi.undo", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds).ConfigureAwait(false);
        var chosen = await workerClient.MergeAsync("hmi.show_undo", "{}", tiaVersion).ConfigureAwait(false);
        if (chosen.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return chosen;
        chosen = await workerClient.MergeAsync("hmi.select_record", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["planId"] = planId }), tiaVersion).ConfigureAwait(false);
        if (chosen.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return chosen;
        if (hmi != null)
        {
            var toggled = await workerClient.MergeAsync("hmi.toggle_undo_hmi", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["hmi"] = hmi, ["on"] = true }), tiaVersion).ConfigureAwait(false);
            if (toggled.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return toggled;
        }
        return await MergeToolSupport.RunAsync(workerClient, "hmi.undo", new Dictionary<string, object?> { ["yes"] = yes }, tiaVersion, waitSeconds).ConfigureAwait(false);
    }

    [McpServerTool(Name = "merge_job_stop")]
    [Description("Stops a running copy after the PLC or panel it is working on (the 'Stop after this PLC' of the roll-out); the rest is not touched and the result names it. A job that did not start yet is cancelled. Never stops in the middle of a PLC.")]
    public static Task<string> JobStop(
        OpennessWorkerClient workerClient,
        [Description("The job id.")] string id,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        => workerClient.MergeAsync("job.stop", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["id"] = id }), tiaVersion);
}
