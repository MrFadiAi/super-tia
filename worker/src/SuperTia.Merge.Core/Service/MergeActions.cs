namespace SuperTia.Merge.Service;

/// <summary>One roll-out action of the worker's <c>merge</c> method: what it is and what it needs.</summary>
public sealed class MergeActionInfo
{
    public MergeActionInfo(string name, bool isJob, bool writes, bool changesSettings, bool canStop, string summary, params string[] arguments)
    {
        Name = name;
        IsJob = isJob;
        Writes = writes;
        ChangesSettings = changesSettings;
        CanStop = canStop;
        Summary = summary;
        Arguments = arguments;
    }

    public string Name { get; }

    /// <summary>"cli", "win", "hmi" or "job".</summary>
    public string Prefix => Name.Substring(0, Name.IndexOf('.'));

    /// <summary>
    /// True for an action that connects to TIA Portal or takes long: it returns a job at once and runs on the
    /// engine thread; job.status gives its lines and, when it ended, its result.
    /// </summary>
    public bool IsJob { get; }

    /// <summary>True when the action writes to the open project (a copy, an undo, a sync, a rollback).</summary>
    public bool Writes { get; }

    /// <summary>True when the action changes the settings of the project or what the window remembers (files, never the project).</summary>
    public bool ChangesSettings { get; }

    /// <summary>True when job.stop stops the action between two PLCs or panels.</summary>
    public bool CanStop { get; }

    public string Summary { get; }

    /// <summary>The names of the arguments the action reads.</summary>
    public IReadOnlyList<string> Arguments { get; }
}

/// <summary>
/// Every roll-out action. One action is one call into the engine: a command of TiaMerge (cli.*), one step of the
/// window for PLCs (win.*), one step of the window for HMI tags (hmi.*), or a question about a job (job.*).
/// Listed in worker/docs/merge-actions.md.
/// </summary>
public static class MergeActions
{
    private static MergeActionInfo Job(string name, bool writes, bool canStop, string summary, params string[] arguments) =>
        new(name, isJob: true, writes, changesSettings: false, canStop, summary, arguments);

    private static MergeActionInfo Step(string name, string summary, params string[] arguments) =>
        new(name, isJob: false, writes: false, changesSettings: false, canStop: false, summary, arguments);

    private static MergeActionInfo Setting(string name, string summary, params string[] arguments) =>
        new(name, isJob: false, writes: false, changesSettings: true, canStop: false, summary, arguments);

    public static readonly IReadOnlyList<MergeActionInfo> All = new[]
    {
        // ---- the command-line commands of TiaMerge, as the agent uses them -------------------------------------------------
        Job("cli.list", writes: false, canStop: false, "Shows the open project and every PLC with its group, as the list command does.", "project"),
        new MergeActionInfo("cli.init", isJob: true, writes: false, changesSettings: true, canStop: false, "Writes the settings of the open project from name patterns (families, protected objects), as the init command does.", "family", "protect", "project", "out", "force"),
        Job("cli.snapshot", writes: false, canStop: false, "Reads every object of every PLC of the configured groups; a re-read takes over what an earlier reading has.", "family", "plc", "full", "out"),
        Job("cli.diff", writes: false, canStop: false, "Every PLC against the majority of its group, or a source against targets; writes the Markdown and JSON report.", "source", "targets", "family", "snapshot", "out"),
        Job("cli.plan", writes: false, canStop: false, "Writes the plan file for the other PLCs of the source's group, with every warning and problem.", "source", "targets", "family", "only", "snapshot", "out", "skipSame"),
        Job("cli.sync", writes: true, canStop: true, "Carries out a plan file: backup, copy the way TIA Portal copies, compile, verify, automatic rollback of a PLC that gets errors. Needs yes.", "planFile", "yes", "acceptOverwriteWarnings", "allowUnsaved", "noCompile", "allowChangedSource"),
        Job("cli.rollback", writes: true, canStop: false, "Restores PLCs from the backups of a sync. Needs yes.", "planFile", "plc", "all", "yes", "force"),

        // ---- the window for PLCs: the start -------------------------------------------------------------------------------
        Step("win.search", "Finds the project TIA Portal has open (nothing is connected) and shows the start screen."),
        Step("win.select_project", "Chooses another open TIA Portal instance or project from the list of the start screen.", "processId", "projectPath"),
        Step("win.status", "The screen the window is on now, as JSON: everything the screen reads from the flow."),
        Setting("win.set_copy_kind", "Keeps what the window copies for this project: Plcs or HmiTags.", "kind"),
        Setting("win.tick_family", "Ticks or unticks a PLC group for the next reading; what was read is dropped.", "family", "on"),
        Setting("win.read_everything", "The tick box 'Read everything (slower)': the next reading exports every object.", "on"),
        // ---- the window for PLCs: reading ---------------------------------------------------------------------------------
        Job("win.read", writes: false, canStop: false, "Reads the PLCs of the ticked groups (nothing is changed in the project); goes on to the next screen.", "everything"),
        Job("win.read_again", writes: false, canStop: false, "Reads the PLCs again and comes back to the review with the same PLC with the change."),
        Job("win.compile", writes: false, canStop: false, "Compiles one PLC in TIA Portal and reads the PLCs again: the objects the earlier reading could not read are exported now. The panel comes back to 'Which PLC has the change?'.", "plc"),
        Job("win.check_saved", writes: false, canStop: false, "Asks TIA Portal whether the project is saved now ('I saved it, check again')."),
        // ---- the window for PLCs: which PLC has the change ---------------------------------------------------------------
        Step("win.pick", "Chooses the PLC that has the change; it is never copied from a PLC that was not picked. With acceptNotCompiled (after the question), a PLC whose objects cannot all be read can be the one with the change: what Super Tia cannot read is left out of the copy.", "plc", "acceptNotCompiled"),
        Step("win.pick_confirmation", "The question before a PLC whose objects cannot all be read becomes the one with the change: title, text and buttons. Nothing is picked.", "plc"),
        Step("win.next", "From 'Which PLC has the change?' to 'What will change': makes the plan."),
        Step("win.back", "One step back."),
        // ---- the window for PLCs: what will change ------------------------------------------------------------------------
        Step("win.toggle_target", "Ticks or unticks a PLC that gets the copy.", "plc", "on"),
        Step("win.toggle_object", "Ticks or unticks an object to copy.", "name", "on"),
        Step("win.set_value_checked", "Ticks that the start values and tag addresses that change were checked; Copy stays off until then.", "on"),
        Setting("win.always_keep", "Puts an object on the protected list of its group for good (in the settings file) and makes a new plan.", "object"),
        Step("win.switch_source", "Makes the PLC with the later version the one to copy from, when there is one."),
        Setting("win.always_leave_out", "Always leaves an object out when copying from this PLC; it stays in the list, ticked off.", "object"),
        Setting("win.copy_again_from_now_on", "Removes the rule that always leaves an object out; the object is ticked again.", "object"),
        Step("win.copy_confirmation", "The question before the copy: title, text and buttons. Nothing is written."),
        Job("win.copy", writes: true, canStop: true, "Carries out the copy to the ticked PLCs after a yes: backup, copy, compile, check every PLC; job.stop stops after this PLC.", "yes"),
        Step("win.new_copy", "Back to the start for a new copy; a new reading is needed before the next copy."),
        // ---- the window for PLCs: undo -----------------------------------------------------------------------------------
        Step("win.undo_last_confirmation", "The question before 'Undo this copy'."),
        Job("win.undo_last", writes: true, canStop: false, "Undoes the copy that was just made on every PLC it updated.", "yes"),
        Step("win.show_undo", "Shows the earlier copies of this project and the PLCs that can still be undone."),
        Step("win.select_record", "Chooses an earlier copy from the list.", "planId"),
        Step("win.toggle_undo_plc", "Ticks or unticks a PLC of the chosen earlier copy for the undo.", "plc", "on"),
        Step("win.undo_confirmation", "The question before the undo of an earlier copy."),
        Job("win.undo", writes: true, canStop: false, "Undoes the chosen earlier copy on the ticked PLCs after a yes.", "yes"),
        Step("win.history", "The earlier copies of the open project, as JSON; the screen does not change."),
        // ---- the window for PLCs: all PLCs next to each other ------------------------------------------------------------
        Step("win.show_grid", "Shows every object of one PLC group against every PLC of the group (the grid); only the last reading is read.", "family"),
        Step("win.grid_also_same", "The tick box that also shows the objects that are the same on every PLC.", "on"),
        Step("win.grid_square", "Clicks a square: the line under the grid says what that PLC has for the object.", "row", "plc"),
        Step("win.grid_column", "Clicks a column: that PLC becomes the PLC with the change when it can be.", "plc"),
        // ---- the window for PLCs: the settings ----------------------------------------------------------------------------
        Job("win.open_settings", writes: false, canStop: false, "Opens the settings screen: 'Set up this project' when the project has no settings, else 'Change'; looks up the PLCs of the project."),
        Step("win.move_plc", "Puts a PLC in the group with that number on the screen, or in no group.", "plc", "group"),
        Step("win.rename_group", "Changes the name of the group with that number on the screen.", "group", "name"),
        Step("win.new_group", "Makes a new, empty group."),
        Step("win.remove_group", "Removes the group with that number; its PLCs come under 'not in a group'.", "group"),
        Step("win.toggle_protected", "Ticks or unticks an object of a group: never written on any PLC, or not that any more.", "group", "object", "on"),
        Job("win.save_groups", writes: false, canStop: false, "Writes the settings of a project without settings and starts the first reading; step 2 follows after it.", "replaceExisting"),
        Setting("win.save_own_values", "Step 2: what is ticked is never written; the file is written again and the window goes on to 'Which PLC has the change?'."),
        Step("win.skip_own_values", "Step 2 is left out: nothing of it is saved, and the window goes on."),
        Setting("win.save_settings", "Writes the changed settings into the file in use; back on the start screen."),
        Step("win.reload_settings", "Reads the ticks and the switch again from the settings file."),

        // ---- the window for HMI tags -------------------------------------------------------------------------------------
        Step("hmi.search", "Finds the project TIA Portal has open (nothing is connected) and shows the start screen of the HMI window."),
        Step("hmi.select_project", "Chooses another open TIA Portal instance or project.", "processId", "projectPath"),
        Step("hmi.status", "The screen the HMI window is on now, as JSON."),
        Setting("hmi.set_copy_kind", "Keeps what the window copies for this project: HmiTags or Plcs.", "kind"),
        Job("hmi.read", writes: false, canStop: false, "Reads the connections and the tags of every Unified panel (nothing is changed in the project)."),
        Job("hmi.read_again", writes: false, canStop: false, "Reads the HMIs again."),
        Job("hmi.check_saved", writes: false, canStop: false, "Asks TIA Portal whether the project is saved now."),
        Step("hmi.pick", "Chooses the panel that has the change.", "hmi"),
        Step("hmi.next", "From 'Which HMI has the change?' to 'What will change': makes the plan."),
        Step("hmi.back", "One step back."),
        Step("hmi.toggle_target", "Ticks or unticks a panel.", "hmi", "on"),
        Step("hmi.toggle_tag", "Ticks or unticks a tag for every panel.", "name", "on"),
        Step("hmi.copy_confirmation", "The question before the copy of the tags."),
        Job("hmi.copy", writes: true, canStop: true, "Copies the tags to the ticked panels after a yes: re-check, journal, write, read back, put back; job.stop stops after this panel.", "yes"),
        Step("hmi.new_copy", "Back to the start, for a new copy."),
        Step("hmi.undo_last_confirmation", "The question before 'Undo this copy'."),
        Job("hmi.undo_last", writes: true, canStop: false, "Undoes the copy of tags that was just made on every panel it updated.", "yes"),
        Step("hmi.show_undo", "Shows the earlier copies of HMI tags in this project."),
        Step("hmi.select_record", "Chooses an earlier copy from the list.", "planId"),
        Step("hmi.toggle_undo_hmi", "Ticks or unticks a panel of the chosen earlier copy for the undo.", "hmi", "on"),
        Step("hmi.undo_confirmation", "The question before the undo of an earlier copy."),
        Job("hmi.undo", writes: true, canStop: false, "Undoes the chosen earlier copy on the ticked panels after a yes.", "yes"),
        Step("hmi.history", "The earlier copies of HMI tags in the open project, as JSON; the screen does not change."),

        // ---- jobs --------------------------------------------------------------------------------------------------------
        Step("job.status", "The lines of a job after the cursor, its state and, when it ended, its result.", "id", "after"),
        Step("job.stop", "Stops a running copy after this PLC or panel; a job that did not start yet is cancelled.", "id"),
        Step("job.list", "The jobs of this worker process."),
    };

    public static MergeActionInfo? Find(string? action) =>
        action == null ? null : All.FirstOrDefault(a => string.Equals(a.Name, action, StringComparison.OrdinalIgnoreCase));

    /// <summary>The actions that write to the project; the generic tool refuses them.
    public static IReadOnlyList<string> WriteActions => All.Where(a => a.Writes).Select(a => a.Name).ToList();

    public static IReadOnlyList<string> Names => All.Select(a => a.Name).ToList();
}
