using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Service;

/// <summary>
/// A job that ended with the flow's error (red bar): the engine refused before it wrote anything, TIA Portal did
/// not answer, or the action could not be done. The job is reported as failed, with the screen as it is now.
/// </summary>
public sealed class MergeJobFailedException : Exception
{
    public MergeJobFailedException(string message, object? result, MergeRefusal? refusal = null) : base(message)
    {
        Result = result;
        Refusal = refusal;
    }

    /// <summary>The screen model as the flow is now (its error is in the model too).</summary>
    public object? Result { get; }

    /// <summary>Why the engine refused, when it did.</summary>
    public MergeRefusal? Refusal { get; }
}

/// <summary>
/// The win.* actions: one call into the <see cref="WindowFlow"/> each, and the screen model the flow is on
/// afterwards (or the question before a copy). What the flow decides stays the flow's: these handlers only
/// translate arguments into the call a click would make, and say how a job ended (refused, failed, stopped).
/// </summary>
public static class WindowActions
{
    /// <summary>
    /// Registers every win.* action. flow gives the flow of the PLC window; stateDir the state folder in use (it
    /// changes when another project's settings are taken); refusals the recorder around the engine.
    /// </summary>
    public static void Register(MergeRouter router, Func<WindowFlow> flow, Func<string> stateDir, MergeEngineRecorder refusals)
    {
        Dictionary<string, object?> Screen() => WindowScreens.Of(flow(), stateDir());
        void Project(MergeArgs a)
        {
            var f = flow();
            var wanted = a.String("projectPath");
            if (wanted == null || PathUtil.SamePath(f.Project?.ProjectPath ?? "", wanted)) return;
            if (Choice(f, wanted) == null) f.Search();
            var choice = Choice(f, wanted);
            if (choice == null)
                throw new InvalidOperationException("The project " + wanted + " is not open in TIA Portal. Open projects: "
                    + (f.ProjectChoices.Count == 0 ? "none" : string.Join(", ", f.ProjectChoices.Select(p => p.ProjectPath))) + ".");
            f.SelectProject(choice);
        }

        // ---- the start screen ---------------------------------------------------------------------------------------------
        router.Register("win.search", (a, j) => { flow().Search(); return Screen(); });
        router.Register("win.select_project", (a, j) =>
        {
            var f = flow();
            var id = a.Int("processId");
            var choice = f.ProjectChoices.FirstOrDefault(p => p.ProcessId == id) ?? f.Projects.FirstOrDefault(p => p.ProcessId == id);
            if (choice == null) throw new InvalidOperationException("No TIA Portal instance with process id " + id + " was found. Search again.");
            f.SelectProject(choice);
            return Screen();
        });
        router.Register("win.status", (a, j) => { Project(a); return Screen(); });
        // The live screen while a job of this window runs: the router answers win.status with it at once,
        // without queueing behind the job (see MergeRouter.Dispatch), so a panel that reopens mid-job can
        // find the running job and follow it.
        router.RegisterStatusScreen("win.status", () => WindowScreens.Progress(flow()));
        router.Register("win.set_copy_kind", (a, j) => { var f = flow(); f.SetCopyKind(a.String("kind") ?? ""); return Screen(); });
        router.Register("win.forget_project", (a, j) => { MergeFolders.ForgetLastProject(); return MergeJson.Model(("forgotten", true)); });
        router.Register("win.tick_family", (a, j) => { var f = flow(); f.TickFamily(a.String("family") ?? "", a.Bool("on")); return Screen(); });
        router.Register("win.read_everything", (a, j) => { var f = flow(); f.ReadEverything = a.Bool("on"); return Screen(); });

        // ---- reading ------------------------------------------------------------------------------------------------------
        router.Register("win.read", (a, j) =>
        {
            var f = flow();
            if (a.Has("everything")) f.ReadEverything = a.Bool("everything");
            return Run(f, j, refusals, stateDir, f.Read);
        });
        router.Register("win.read_again", (a, j) => Run(flow(), j, refusals, stateDir, flow().ReadAgain));
        router.Register("win.compile", (a, j) => Run(flow(), j, refusals, stateDir, () => flow().CompileAndRead(a.String("plc") ?? "")));
        router.Register("win.check_saved", (a, j) => Run(flow(), j, refusals, stateDir, flow().CheckSaved));

        // ---- which PLC has the change -------------------------------------------------------------------------------------
        router.Register("win.pick", (a, j) => { var f = flow(); f.Pick(a.String("plc") ?? "", a.Bool("acceptNotCompiled")); return Screen(); });
        router.Register("win.pick_confirmation", (a, j) => MergeJson.Model(
            ("confirmation", WindowScreens.Confirmation(flow().PickConfirmation(a.String("plc") ?? ""))), ("written", false)));
        router.Register("win.next", (a, j) => { var f = flow(); f.Next(); return Screen(); });
        router.Register("win.back", (a, j) => { var f = flow(); f.Back(); return Screen(); });

        // ---- what will change ---------------------------------------------------------------------------------------------
        router.Register("win.toggle_target", (a, j) => { var f = flow(); f.ToggleTarget(a.String("plc") ?? "", a.Bool("on")); return Screen(); });
        router.Register("win.toggle_object", (a, j) => { var f = flow(); f.ToggleObject(a.String("name") ?? "", a.Bool("on")); return Screen(); });
        router.Register("win.set_value_checked", (a, j) => { var f = flow(); f.SetValueChecked(a.Bool("on")); return Screen(); });
        router.Register("win.always_keep", (a, j) => { var f = flow(); f.AlwaysKeep(Object(a)); return Screen(); });
        router.Register("win.switch_source", (a, j) => { var f = flow(); f.SwitchSource(); return Screen(); });
        router.Register("win.always_leave_out", (a, j) => { var f = flow(); f.AlwaysLeaveOut(Object(a)); return Screen(); });
        router.Register("win.copy_again_from_now_on", (a, j) => { var f = flow(); f.CopyAgainFromNowOn(Object(a)); return Screen(); });
        router.Register("win.copy_confirmation", (a, j) =>
        {
            var f = flow();
            return MergeJson.Model(("confirmation", WindowScreens.Confirmation(f.CopyConfirmation())), ("canCopy", f.CanCopy), ("copyRefusal", f.CopyRefusal),
                ("targetCount", f.TargetCount), ("projectModified", f.ProjectModified), ("written", false));
        });
        router.Register("win.copy", (a, j) => Write(a, j, flow(), refusals, stateDir, "Copy to the ticked PLCs", false, flow().ConfirmCopy));
        router.Register("win.new_copy", (a, j) => { var f = flow(); f.NewCopy(); return Screen(); });

        // ---- undo ---------------------------------------------------------------------------------------------------------
        router.Register("win.undo_last_confirmation", (a, j) => MergeJson.Model(("confirmation", WindowScreens.Confirmation(flow().UndoLastConfirmation())), ("written", false)));
        router.Register("win.undo_last", (a, j) => Write(a, j, flow(), refusals, stateDir, "Undo this copy", true, flow().UndoLast));
        router.Register("win.show_undo", (a, j) => { var f = flow(); f.ShowUndo(); return Screen(); });
        router.Register("win.select_record", (a, j) =>
        {
            var f = flow();
            var id = a.String("planId") ?? "";
            f.SelectRecord(f.History.FirstOrDefault(r => string.Equals(r.PlanId, id, StringComparison.OrdinalIgnoreCase)) ?? new SyncRecord { PlanId = id });
            return Screen();
        });
        router.Register("win.toggle_undo_plc", (a, j) => { var f = flow(); f.ToggleUndoPlc(a.String("plc") ?? "", a.Bool("on")); return Screen(); });
        router.Register("win.undo_confirmation", (a, j) => MergeJson.Model(("confirmation", WindowScreens.Confirmation(flow().UndoConfirmation())), ("canUndo", flow().CanUndo), ("written", false)));
        router.Register("win.undo", (a, j) => Write(a, j, flow(), refusals, stateDir, "Undo the chosen earlier copy", true, flow().ConfirmUndo));
        router.Register("win.history", (a, j) =>
        {
            // The earlier copies of the open project, read from the state folder; the screen does not change.
            var f = flow();
            var project = f.Project?.ProjectPath ?? f.Config.ProjectPath;
            var records = new PlanStore(stateDir()).ListSyncs();
            if (project.Length > 0) records = records.Where(r => PathUtil.SamePath(r.ProjectPath, project)).ToList();
            return MergeJson.Model(("history", records), ("projectPath", project), ("stateDir", stateDir()));
        });

        // ---- the grid -----------------------------------------------------------------------------------------------------
        router.Register("win.show_grid", (a, j) =>
        {
            var f = flow();
            var family = a.String("family");
            if (f.State != WindowState.Grid) f.ShowGrid();
            if (f.State == WindowState.Grid && family != null) f.ShowGridGroup(family);
            return Screen();
        });
        router.Register("win.grid_also_same", (a, j) => { var f = flow(); f.TickGridAlsoSame(a.Bool("on")); return Screen(); });
        router.Register("win.grid_square", (a, j) => { var f = flow(); f.ClickGridSquare(a.Int("row") ?? -1, a.String("plc") ?? ""); return Screen(); });
        router.Register("win.grid_column", (a, j) => { var f = flow(); f.ClickGridColumn(a.String("plc") ?? ""); return Screen(); });

        // ---- the settings -------------------------------------------------------------------------------------------------
        router.Register("win.open_settings", (a, j) => Run(flow(), j, refusals, stateDir, flow().OpenSettings));
        router.Register("win.move_plc", (a, j) => { var f = flow(); f.MovePlc(a.String("plc") ?? "", a.Int("group")); return Screen(); });
        router.Register("win.rename_group", (a, j) => { var f = flow(); f.RenameGroup(a.Int("group") ?? -1, a.String("name") ?? ""); return Screen(); });
        router.Register("win.new_group", (a, j) => { var f = flow(); f.NewGroup(); return Screen(); });
        router.Register("win.remove_group", (a, j) => { var f = flow(); f.RemoveGroup(a.Int("group") ?? -1); return Screen(); });
        router.Register("win.toggle_protected", (a, j) =>
        {
            var f = flow();
            f.ToggleProtected(a.Int("group") ?? -1, Object(a), a.Bool("on"));
            return Screen();
        });
        router.Register("win.save_groups", (a, j) =>
        {
            var f = flow();
            // A project set up here gets its settings file in its own folder (MergeFolders).
            f.FoldersForProject ??= MergeFolders.FoldersFor;
            return Run(f, j, refusals, stateDir, () => f.SaveGroups(a.Bool("replaceExisting")));
        });
        router.Register("win.save_own_values", (a, j) => { var f = flow(); f.SaveOwnValues(); return Screen(); });
        router.Register("win.skip_own_values", (a, j) => { var f = flow(); f.SkipOwnValues(); return Screen(); });
        router.Register("win.save_settings", (a, j) => { var f = flow(); f.SaveSettings(); return Screen(); });
        router.Register("win.reload_settings", (a, j) => { var f = flow(); f.ReloadSettings(); return Screen(); });
    }

    private static string Object(MergeArgs a) => a.String("object") ?? a.String("name") ?? "";

    /// <summary>The open project with that path, as the start screen lists it.</summary>
    private static OpenProject? Choice(WindowFlow f, string projectPath) =>
        f.ProjectChoices.FirstOrDefault(p => PathUtil.SamePath(p.ProjectPath, projectPath));

    /// <summary>
    /// A job that connects to TIA Portal (a reading, the lookup of the PLCs, the check whether the project is
    /// saved): the screen afterwards, and how the job ended.
    /// </summary>
    private static Dictionary<string, object?> Run(WindowFlow f, MergeJob? job, MergeEngineRecorder refusals, Func<string> stateDir, Action call)
    {
        refusals.Forget();
        job!.Progress = () => WindowScreens.Progress(f);
        f.JobId = job.Id;
        call();
        f.JobId = "";
        return Ended(f, job, refusals, WindowScreens.Of(f, stateDir()));
    }

    /// <summary>
    /// The copy or the undo: only after "yes" (the question before it is its own action). The job can be asked
    /// to stop after the PLC it is working on. Afterwards the result screen, or the review with the reason when
    /// nothing was written.
    /// </summary>
    private static Dictionary<string, object?> Write(MergeArgs a, MergeJob? job, WindowFlow f, MergeEngineRecorder refusals, Func<string> stateDir,
        string what, bool undo, Func<bool> confirm)
    {
        if (!a.Bool("yes"))
            return MergeJson.Model(("written", false), ("state", f.State.ToString()),
                ("error", "Nothing was written. Pass yes = true after the user approved: " + what + "."),
                ("confirmation", WindowScreens.Confirmation(undo ? (f.State == WindowState.Undo ? f.UndoConfirmation() : f.UndoLastConfirmation()) : f.CopyConfirmation())));
        refusals.Forget();
        job!.Stopper = () => f.StopAfterThisPlc();
        job!.Progress = () => WindowScreens.Progress(f);
        f.JobId = job.Id;
        var written = confirm();
        f.JobId = "";
        // A copy that stopped on request ends in the result screen; its summary names the PLCs that were not touched.
        if (f.Summary?.NotTouched.Count > 0) job!.SetStoppedOnRequest();
        var model = WindowScreens.Of(f, stateDir());
        model["written"] = written;
        return Ended(f, job, refusals, model);
    }

    /// <summary>How the job ended, by what the flow says: an error is a failure, with the refusal's reason when it was one.</summary>
    private static Dictionary<string, object?> Ended(WindowFlow f, MergeJob? job, MergeEngineRecorder refusals, Dictionary<string, object?> model)
    {
        var refusal = refusals.LastRefusal == null ? null : new MergeRefusal(refusals.LastRefusal.Reason, refusals.LastRefusal.Lines);
        if (refusal != null) job!.SetRefusal(refusal);
        model["refusal"] = refusal;
        if (f.Error.Length > 0) throw new MergeJobFailedException(f.Error, model, refusal);
        return model;
    }
}
