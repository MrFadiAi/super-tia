using SuperTia.Merge.Hmi;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Service;

/// <summary>
/// The hmi.* actions: one call into the <see cref="HmiFlow"/> each (the window for HMI tags), and the screen model
/// afterwards. As <see cref="WindowActions"/>, for the panels.
/// </summary>
public static class HmiActions
{
    /// <summary>Registers every hmi.* action through the given registration (a router, or a table of the service).</summary>
    public static void Register(Action<string, MergeHandler> register, Func<HmiFlow> flow, Func<string> stateDir, MergeEngineRecorder refusals)
    {
        Dictionary<string, object?> Screen() => HmiScreens.Of(flow(), stateDir());

        register("hmi.search", (a, j) => { flow().Search(); return Screen(); });
        register("hmi.select_project", (a, j) =>
        {
            var f = flow();
            var id = a.Int("processId");
            var choice = f.ProjectChoices.FirstOrDefault(p => p.ProcessId == id) ?? f.Projects.FirstOrDefault(p => p.ProcessId == id);
            if (choice == null) throw new InvalidOperationException("No TIA Portal instance with process id " + id + " was found. Search again.");
            f.SelectProject(choice);
            return Screen();
        });
        register("hmi.status", (a, j) => Screen());
        register("hmi.set_copy_kind", (a, j) => { var f = flow(); f.SetCopyKind(a.String("kind") ?? ""); return Screen(); });

        register("hmi.read", (a, j) => Run(flow(), j, refusals, stateDir, flow().Read));
        register("hmi.read_again", (a, j) => Run(flow(), j, refusals, stateDir, flow().ReadAgain));
        register("hmi.check_saved", (a, j) => Run(flow(), j, refusals, stateDir, flow().CheckSaved));

        register("hmi.pick", (a, j) => { var f = flow(); f.Pick(a.String("hmi") ?? ""); return Screen(); });
        register("hmi.next", (a, j) => { var f = flow(); f.Next(); return Screen(); });
        register("hmi.back", (a, j) => { var f = flow(); f.Back(); return Screen(); });

        register("hmi.toggle_target", (a, j) => { var f = flow(); f.ToggleTarget(a.String("hmi") ?? "", a.Bool("on")); return Screen(); });
        register("hmi.toggle_tag", (a, j) => { var f = flow(); f.ToggleTag(a.String("name") ?? "", a.Bool("on")); return Screen(); });
        register("hmi.copy_confirmation", (a, j) =>
        {
            var f = flow();
            return MergeJson.Model(("confirmation", WindowScreens.Confirmation(f.CopyConfirmation())), ("canCopy", f.CanCopy), ("copyRefusal", f.CopyRefusal),
                ("projectModified", f.ProjectModified), ("written", false));
        });
        register("hmi.copy", (a, j) => Write(a, j, flow(), refusals, stateDir, "Copy the tags to the ticked panels", false, flow().ConfirmCopy));
        register("hmi.new_copy", (a, j) => { var f = flow(); f.NewCopy(); return Screen(); });

        register("hmi.undo_last_confirmation", (a, j) => MergeJson.Model(("confirmation", WindowScreens.Confirmation(flow().UndoLastConfirmation())), ("written", false)));
        register("hmi.undo_last", (a, j) => Write(a, j, flow(), refusals, stateDir, "Undo this copy", true, flow().UndoLast));
        register("hmi.show_undo", (a, j) => { var f = flow(); f.ShowUndo(); return Screen(); });
        register("hmi.select_record", (a, j) =>
        {
            var f = flow();
            var id = a.String("planId") ?? "";
            f.SelectRecord(f.HistoryOfProject.FirstOrDefault(r => r.PlanId == id) ?? new HmiRecord { PlanId = id });
            return Screen();
        });
        register("hmi.toggle_undo_hmi", (a, j) => { var f = flow(); f.ToggleUndoHmi(a.String("hmi") ?? "", a.Bool("on")); return Screen(); });
        register("hmi.undo_confirmation", (a, j) => MergeJson.Model(("confirmation", WindowScreens.Confirmation(flow().UndoConfirmation())), ("canUndo", flow().CanUndo), ("written", false)));
        register("hmi.undo", (a, j) => Write(a, j, flow(), refusals, stateDir, "Undo the chosen earlier copy", true, flow().ConfirmUndo));
        register("hmi.history", (a, j) =>
        {
            var f = flow();
            var project = f.Project != null && f.Project.HasProject ? f.Project.ProjectPath : f.Config.ProjectPath;
            return MergeJson.Model(("history", f.Store.List(project)), ("projectPath", project), ("stateDir", stateDir()));
        });
    }

    private static Dictionary<string, object?> Run(HmiFlow f, MergeJob? job, MergeEngineRecorder refusals, Func<string> stateDir, Action call)
    {
        refusals.Forget();
        job!.Progress = () => HmiScreens.Progress(f);
        f.JobId = job.Id;
        call();
        f.JobId = "";
        return Ended(f, job, refusals, HmiScreens.Of(f, stateDir()));
    }

    private static Dictionary<string, object?> Write(MergeArgs a, MergeJob? job, HmiFlow f, MergeEngineRecorder refusals, Func<string> stateDir,
        string what, bool undo, Func<bool> confirm)
    {
        if (!a.Bool("yes"))
            return MergeJson.Model(("written", false), ("state", f.State.ToString()),
                ("error", "Nothing was written. Pass yes = true after the user approved: " + what + "."),
                ("confirmation", WindowScreens.Confirmation(undo ? (f.State == WindowState.Undo ? f.UndoConfirmation() : f.UndoLastConfirmation()) : f.CopyConfirmation())));
        refusals.Forget();
        job!.Stopper = () => f.StopAfterThisHmi();
        job!.Progress = () => HmiScreens.Progress(f);
        f.JobId = job.Id;
        var ran = confirm();
        f.JobId = "";
        // "Stopped after <panel>, as it was asked" is the summary's own line when the copy stopped on request.
        if (f.Summary != null && f.Summary.Lines.Any(l => l.StartsWith("Stopped after", StringComparison.Ordinal))) job!.SetStoppedOnRequest();
        var model = HmiScreens.Of(f, stateDir());
        model["written"] = ran;
        return Ended(f, job, refusals, model);
    }

    private static Dictionary<string, object?> Ended(HmiFlow f, MergeJob? job, MergeEngineRecorder refusals, Dictionary<string, object?> model)
    {
        var refusal = refusals.LastRefusal == null ? null : new MergeRefusal(refusals.LastRefusal.Reason, refusals.LastRefusal.Lines);
        if (refusal != null) job!.SetRefusal(refusal);
        model["refusal"] = refusal;
        if (f.Error.Length > 0) throw new MergeJobFailedException(f.Error, model, refusal);
        return model;
    }
}
