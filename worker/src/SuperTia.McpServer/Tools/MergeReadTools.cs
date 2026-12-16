using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;
using SuperTia.Merge.Service;

namespace SuperTia.McpServer.Tools;

/// <summary>The roll-out tools that read: the window's screens, the grid, the commands that only read.</summary>
[McpServerToolType]
public static class MergeReadTools
{
    [McpServerTool(Name = "merge_status")]
    [Description("The current screen of the roll-out window (PLCs) for the open project, as JSON: state (Start, Reading, Pick, Review, Copying, Result, Undo, Grid, Settings), the project, the settings, the messages, and what the screen shows (candidates, objects to copy with ticks, target PLCs, the result). Start here. " + MergeToolSupport.SafetyNote)]
    public static async Task<string> Status(
        OpennessWorkerClient workerClient,
        [Description("Full path of the TIA Portal project file when several are open; else the current one.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        var status = await workerClient.MergeAsync("win.status", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["projectPath"] = projectPath }), tiaVersion).ConfigureAwait(false);

        // TiaMerge's window searched for the project when it opened. Until the first search the engine knows no
        // project, so this first call plays that part.
        return MergeToolSupport.KnowsNoProject(status)
            ? await workerClient.MergeAsync("win.search", "{}", tiaVersion).ConfigureAwait(false)
            : status;
    }

    [McpServerTool(Name = "merge_action")]
    [Description("One step of the roll-out window, with arguments as a JSON object (for example {\"plc\": \"PLF-01A-PLC\"}). action is one of the steps that change no project: "
        + "the PLC window: win.search, win.select_project, win.status, win.set_copy_kind, win.tick_family, win.read_everything, win.pick, win.pick_confirmation, win.next, win.back, win.toggle_target, win.toggle_object, win.set_value_checked, win.always_keep, win.switch_source, win.always_leave_out, win.copy_again_from_now_on, win.copy_confirmation, win.new_copy, win.undo_last_confirmation, win.show_undo, win.select_record, win.toggle_undo_plc, win.undo_confirmation, win.history, win.show_grid, win.grid_also_same, win.grid_square, win.grid_column, win.open_settings, win.move_plc, win.rename_group, win.new_group, win.remove_group, win.toggle_protected, win.save_groups, win.save_own_values, win.skip_own_values, win.save_settings, win.reload_settings; "
        + "the HMI window: hmi.search, hmi.select_project, hmi.status, hmi.set_copy_kind, hmi.pick, hmi.next, hmi.back, hmi.toggle_target, hmi.toggle_tag, hmi.copy_confirmation, hmi.new_copy, hmi.undo_last_confirmation, hmi.show_undo, hmi.select_record, hmi.toggle_undo_hmi, hmi.undo_confirmation, hmi.history; "
        + "the readings that take long: win.read, win.read_again, win.compile, win.check_saved, hmi.read, hmi.read_again, hmi.check_saved (they return a job: poll merge_job_status). "
        + "The copies and undos (win.copy, win.undo, win.undo_last, hmi.copy, hmi.undo, hmi.undo_last) are refused here: use merge_copy, merge_undo, merge_hmi_copy, merge_hmi_undo, merge_job_stop. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Action(
        OpennessWorkerClient workerClient,
        [Description("The action, for example win.next.")] string action,
        [Description("Its arguments as a JSON object, for example {\"plc\": \"PLF-01A-PLC\"}.")] Dictionary<string, JsonElement>? arguments = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
    {
        if (MergeToolSupport.IsWrite(action))
            return Task.FromResult("Error: '" + action + "' writes to the project or stops a copy. Use one of " + MergeToolSupport.WriteActions + " (they ask the user first).");
        if (MergeActions.Find(action) == null)
            return Task.FromResult("Error: Unknown roll-out action '" + action + "'. Known: " + string.Join(", ", MergeActions.Names) + ".");
        return workerClient.MergeAsync(action, MergeToolSupport.ArgsJson(arguments), tiaVersion);
    }

    [McpServerTool(Name = "merge_list")]
    [Description("The open TIA Portal project and every PLC with its group, object counts and whether the project has unsaved changes (the roll-out's list command; reads only). Returns a job; merge_job_status gives the lines and code. " + MergeToolSupport.SafetyNote)]
    public static Task<string> List(
        OpennessWorkerClient workerClient,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Seconds to wait for the job inside this call before returning its state (0 to 300; default 90).")] int waitSeconds = 90)
        => MergeToolSupport.RunAsync(workerClient, "cli.list", new Dictionary<string, object?> { ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_init")]
    [Description("Sets the open project up for the roll-out (its init command): writes its settings from the PLC groups (--family name=pattern on the PLC software name) and the objects that are never written (--protect family:object). The settings go to the project's own folder under %LOCALAPPDATA%\\SuperTia\\rollout; the project itself is not changed. Nothing is proposed for --protect: look at the grid (merge_grid) for the objects with each PLC's own values. Returns a job; merge_job_status gives the lines (which PLC came in which group). " + MergeToolSupport.SafetyNote)]
    public static Task<string> Init(
        OpennessWorkerClient workerClient,
        [Description("PLC groups, for example [\"platform=PLF-*PLC\", \"cells=CEL_*\"] or \"platform=PLF-*PLC,cells=CEL_*\": a regular expression on the PLC software name. At least one.")] string? families = null,
        [Description("Objects no PLC of a group ever gets, as family:glob, for example [\"platform:FC_MYC\"] or comma-separated.")] string? protect = null,
        [Description("Replace the settings the project has already.")] bool force = false,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Seconds to wait for the job inside this call (0 to 300; default 90).")] int waitSeconds = 90)
        => MergeToolSupport.RunAsync(workerClient, "cli.init", new Dictionary<string, object?> { ["family"] = MergeToolSupport.Split(families), ["protect"] = MergeToolSupport.Split(protect), ["force"] = force, ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_snapshot")]
    [Description("Reads every object of every PLC of the groups into the project's state folder (the roll-out's snapshot), so that merge_diff and merge_plan can compare without reading again (about 3 minutes per PLC group; a re-read takes over what an earlier reading has). Nothing is changed in the project. Returns a job; merge_job_status gives its lines, the first of which names the folder of the reading (Snapshot: ...). " + MergeToolSupport.SafetyNote)]
    public static Task<string> Snapshot(
        OpennessWorkerClient workerClient,
        [Description("Only this PLC group.")] string? family = null,
        [Description("Only this PLC (name or cell code).")] string? plc = null,
        [Description("Export every object, also those an earlier reading already has unchanged.")] bool full = false,
        [Description("Folder to write the reading to; default a new folder under the state folder's snapshots.")] string? @out = null,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Seconds to wait for the job inside this call (0 to 300; default 180).")] int waitSeconds = 180)
        => MergeToolSupport.RunAsync(workerClient, "cli.snapshot", new Dictionary<string, object?> { ["family"] = family, ["plc"] = plc, ["full"] = full, ["out"] = @out, ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_diff")]
    [Description("The roll-out's diff: without source every PLC against the majority of its group; with source that PLC against targets. STL by network and statement id, SCL by line, DB and UDT start values, tags and constants by name; protected objects are shown, never counted. Writes reports (Markdown and JSON) under the project's state folder; code 1 means differences were found. Reads only. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Diff(
        OpennessWorkerClient workerClient,
        [Description("The PLC with the change: PLC software name, device name or cell code (2A). Omit for every PLC against the majority.")] string? source = null,
        [Description("Targets: PLC names or cell codes, comma-separated, or 'all' (default).")] string? targets = null,
        [Description("Only this PLC group.")] string? family = null,
        [Description("An existing snapshot folder to compare; omit to take a new reading first (about 3 minutes per group).")] string? snapshot = null,
        [Description("Report file to write (Markdown and JSON); default under the state folder's reports.")] string? @out = null,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Seconds to wait for the job inside this call (0 to 300; default 90).")] int waitSeconds = 90)
        => MergeToolSupport.RunAsync(workerClient, "cli.diff", new Dictionary<string, object?> { ["source"] = source, ["targets"] = targets, ["family"] = family, ["snapshot"] = snapshot, ["out"] = @out, ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_plan")]
    [Description("The roll-out's plan: writes the plan file for the other PLCs of the source's group with every operation, warning and problem (reads only). code 2 means the plan has problems; warnings marked 'needs your acceptance' need acceptOverwriteWarnings on sync. The plan's id is in the result (planFile). " + MergeToolSupport.SafetyNote)]
    public static Task<string> Plan(
        OpennessWorkerClient workerClient,
        [Description("The PLC with the change: PLC software name, device name or cell code (2A).")] string source,
        [Description("Targets: PLC names or cell codes, comma-separated, or 'all' (default).")] string? targets = null,
        [Description("Only these objects (globs, comma-separated), for example 'FC_*,OB1'.")] string? only = null,
        [Description("Only this PLC group.")] string? family = null,
        [Description("An existing snapshot folder to plan from; omit to take a new reading first.")] string? snapshot = null,
        [Description("Extra copy of the plan file.")] string? @out = null,
        [Description("Leave out what an earlier import already wrote in the same form (copy again).")] bool skipSame = false,
        [Description("Full path of the project when several are open.")] string? projectPath = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null,
        [Description("Seconds to wait for the job inside this call (0 to 300; default 90).")] int waitSeconds = 90)
        => MergeToolSupport.RunAsync(workerClient, "cli.plan", new Dictionary<string, object?> { ["source"] = source, ["targets"] = targets, ["only"] = only, ["family"] = family, ["snapshot"] = snapshot, ["out"] = @out, ["skipSame"] = skipSame, ["projectPath"] = projectPath }, tiaVersion, waitSeconds);

    [McpServerTool(Name = "merge_grid")]
    [Description("'All PLCs next to each other': every object of one PLC group against every PLC of the group, from the last reading (a column per PLC, a row per object, a square per PLC with its kind Common, Other, Newest, Missing, Unreadable). Needs a reading (win.read through merge_action); nothing is written. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Grid(
        OpennessWorkerClient workerClient,
        [Description("The PLC group to show; default the group of the window.")] string? family = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        => workerClient.MergeAsync("win.show_grid", MergeToolSupport.ArgsJson(new Dictionary<string, object?> { ["family"] = family }), tiaVersion);

    [McpServerTool(Name = "merge_earlier")]
    [Description("The earlier copies in the open project (plans, backups, which PLCs can still be undone, interrupted ones), as JSON. Reads the state folder only. " + MergeToolSupport.SafetyNote)]
    public static Task<string> Earlier(
        OpennessWorkerClient workerClient,
        [Description("\"plcs\" (default) or \"hmi\" for the copies of HMI tags.")] string? kind = null,
        [Description("TIA Portal major version (16, 18, 21). Omit for auto-detect.")] int? tiaVersion = null)
        => workerClient.MergeAsync(kind == "hmi" ? "hmi.history" : "win.history", "{}", tiaVersion);
}
