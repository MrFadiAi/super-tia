using SuperTia.Merge.Hmi;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Service;

/// <summary>
/// The screen models of the window for HMI tags: everything a screen of that window reads from the HMI flow, as
/// JSON for the Super Tia app. One model per state, plus what every screen shows (see <see cref="WindowScreens"/>).
/// </summary>
public static class HmiScreens
{
    public static Dictionary<string, object?> Of(HmiFlow flow, string? stateDir = null)
    {
        var model = Common(flow, stateDir);
        switch (flow.State)
        {
            case WindowState.Reading: Reading(flow, model); break;
            case WindowState.Pick: Pick(flow, model); break;
            case WindowState.Review: Review(flow, model); break;
            case WindowState.Copying:
            case WindowState.Undoing: Running(flow, model); break;
            case WindowState.Result: Result(flow, model); break;
            case WindowState.Undo: Undo(flow, model); break;
        }
        return model;
    }

    public static Dictionary<string, object?> Common(HmiFlow flow, string? stateDir)
    {
        var model = MergeJson.Model(
            ("window", "hmi"), ("state", flow.State), ("busy", flow.Busy), ("isBusy", flow.IsBusy), ("jobStarted", flow.JobStarted),
            ("notice", flow.Notice), ("error", flow.Error), ("waitHint", flow.WaitHint),
            ("project", flow.Project), ("projects", flow.Projects), ("projectChoices", flow.ProjectChoices),
            ("projectOpen", flow.ProjectOpen), ("projectModified", flow.ProjectModified),
            ("settingsNeeded", flow.SettingsNeeded), ("settingsProjectName", flow.SettingsProjectName),
            ("settingsFile", flow.Config.ConfigFilePath), ("stateDir", stateDir ?? (flow.Config.ConfigFilePath.Length > 0 ? flow.Config.ResolveStateDir() : "")),
            ("copyKind", flow.CopyKind), ("readRefusal", flow.ReadRefusal), ("canGoBack", flow.State != WindowState.Start),
            ("undoable", flow.HasUndoableCopies),
            ("readAt", flow.ReadAt), ("hasReading", flow.Reading != null), ("readingFolder", flow.Reading?.Dir),
            ("readingPanels", flow.Reading?.Hmis.Select(h => MergeJson.Model(("name", h.Name), ("softwareName", h.SoftwareName), ("tags", h.Tags.Count), ("connections", h.Connections))).ToList()),
            ("plansFolder", flow.Store.Root));
        // The running job's id rides every screen so a client that closed mid-job can follow it again.
        if (flow.JobId.Length > 0) model["jobId"] = flow.JobId;
        return model;
    }

    /// <summary>What a screen shows while a job runs (read by job.status from another thread).</summary>
    public static Dictionary<string, object?> Progress(HmiFlow flow)
    {
        var model = MergeJson.Model(
            ("window", "hmi"), ("state", flow.State), ("busy", flow.Busy), ("isBusy", flow.IsBusy), ("jobStarted", flow.JobStarted), ("waitHint", flow.WaitHint),
            ("notice", flow.Notice), ("error", flow.Error));
        if (flow.JobId.Length > 0) model["jobId"] = flow.JobId;
        switch (flow.State)
        {
            case WindowState.Reading:
                model["projectName"] = flow.Project?.ProjectName;
                model["progress"] = flow.Progress;
                model["readingDone"] = flow.ReadingDone;
                break;
            case WindowState.Copying:
            case WindowState.Undoing:
                Running(flow, model);
                break;
        }
        return model;
    }

    private static void Reading(HmiFlow flow, Dictionary<string, object?> model)
    {
        model["projectName"] = flow.Project?.ProjectName;
        model["progress"] = flow.Progress;
        model["readingDone"] = flow.ReadingDone;
    }

    private static void Pick(HmiFlow flow, Dictionary<string, object?> model)
    {
        model["candidates"] = flow.Candidates;
        model["source"] = flow.Source;
    }

    private static void Review(HmiFlow flow, Dictionary<string, object?> model)
    {
        model["source"] = flow.Source;
        model["readAt"] = flow.ReadAt;
        model["planId"] = flow.Plan?.PlanId;
        model["targets"] = flow.Targets;
        model["tags"] = flow.Tags;
        model["tickedTargets"] = flow.TickedTargets;
        model["copyRefusal"] = flow.CopyRefusal;
        model["canCopy"] = flow.CanCopy;
    }

    private static void Running(HmiFlow flow, Dictionary<string, object?> model)
    {
        model["step"] = flow.Step;
        model["stepLine"] = flow.StepLine;
        model["done"] = flow.Done;
        model["putBack"] = flow.PutBack;
        model["notDone"] = flow.NotDone;
        model["jobTotal"] = flow.JobTotal;
        model["timeLeftText"] = flow.TimeLeftText;
        model["stopAsked"] = flow.StopAsked;
        model["runLog"] = flow.RunLog;
    }

    private static void Result(HmiFlow flow, Dictionary<string, object?> model)
    {
        model["summary"] = flow.Summary;
        model["resultLines"] = flow.ResultLines();
        model["canUndoLast"] = flow.CanUndoLast;
        model["lastPlanId"] = flow.Plan?.PlanId;
        model["runLog"] = flow.RunLog;
    }

    private static void Undo(HmiFlow flow, Dictionary<string, object?> model)
    {
        model["history"] = flow.HistoryOfProject;
        model["selectedRecord"] = flow.SelectedRecord;
        model["tickedUndoHmis"] = flow.TickedUndoHmis;
        model["canUndo"] = flow.CanUndo;
    }
}
