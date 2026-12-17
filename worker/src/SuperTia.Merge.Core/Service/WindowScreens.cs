using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Service;

/// <summary>
/// The screen models of the window for PLCs: everything a screen of the TiaMerge window reads from the flow, as
/// JSON for the Super Tia app to render. One model per state (WindowState), plus what every screen shows. The
/// texts are the flow's own; the app only shows them. Names are camelCase in the JSON (MergeJson).
/// </summary>
public static class WindowScreens
{
    /// <summary>The model of the screen the window is on now.</summary>
    public static Dictionary<string, object?> Of(WindowFlow flow, string? stateDir = null)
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
            case WindowState.Grid: Grid(flow, model); break;
            case WindowState.Settings: Settings(flow, model); break;
        }
        return model;
    }

    /// <summary>What every screen shows: the state, the project, the settings, the messages, the last reading.</summary>
    public static Dictionary<string, object?> Common(WindowFlow flow, string? stateDir)
    {
        var model = MergeJson.Model(
            ("state", flow.State), ("busy", flow.Busy), ("isBusy", flow.IsBusy), ("jobStarted", flow.JobStarted),
            ("notice", flow.Notice), ("error", flow.Error), ("waitHint", flow.WaitHint),
            ("project", flow.Project), ("projects", flow.Projects), ("projectChoices", flow.ProjectChoices),
            ("projectOpen", flow.ProjectOpen), ("projectModified", flow.ProjectModified),
            ("settingsNeeded", flow.SettingsNeeded), ("settingsProjectName", flow.SettingsProjectName),
            ("settingsInUseFrom", flow.SettingsInUseFrom), ("undoable", flow.HasUndoableCopies),
            ("settingsText", flow.SettingsText), ("settingsFile", flow.Config.ConfigFilePath),
            ("stateDir", stateDir ?? (flow.Config.ConfigFilePath.Length > 0 ? flow.Config.ResolveStateDir() : "")),
            ("families", flow.Config.Families.Select(f => MergeJson.Model(("name", f.Name), ("plcNamePattern", f.PlcNamePattern),
                ("protected", f.Protected), ("exclude", f.Exclude))).ToList()),
            ("copyKind", flow.CopyKind), ("readEverything", flow.ReadEverything), ("readChoices", flow.ReadChoices),
            ("readRefusal", flow.ReadRefusal), ("canShowGrid", flow.CanShowGrid), ("canGoBack", flow.State != WindowState.Start),
            ("snapshotDir", flow.SnapshotDir), ("readAt", flow.ReadAt), ("readingSummary", flow.ReadingSummary),
            ("hasReading", flow.Snapshot != null), ("plcsRead", flow.Snapshot?.Plcs),
            ("interruptedCopy", flow.InterruptedCopy));
        if (flow.JobId.Length > 0) model["jobId"] = flow.JobId;
        return model;
    }

    /// <summary>What a screen shows while a job runs (also read by job.status from another thread): only members that are replaced and never changed in place.</summary>
    public static Dictionary<string, object?> Progress(WindowFlow flow)
    {
        var model = MergeJson.Model(
            ("state", flow.State), ("busy", flow.Busy), ("isBusy", flow.IsBusy), ("jobStarted", flow.JobStarted), ("waitHint", flow.WaitHint),
            ("notice", flow.Notice), ("error", flow.Error));
        if (flow.JobId.Length > 0) model["jobId"] = flow.JobId;
        switch (flow.State)
        {
            case WindowState.Reading:
                model["reading"] = flow.Reading;
                model["readingDone"] = flow.ReadingDone;
                model["projectName"] = flow.Project?.ProjectName;
                break;
            case WindowState.Copying:
            case WindowState.Undoing:
                Running(flow, model);
                break;
        }
        return model;
    }

    public static Dictionary<string, object?> Confirmation(WindowConfirmation confirmation) =>
        MergeJson.Model(("title", confirmation.Title), ("text", confirmation.Text), ("yesButton", confirmation.YesButton), ("noButton", confirmation.NoButton));

    private static void Reading(WindowFlow flow, Dictionary<string, object?> model)
    {
        model["projectName"] = flow.Project?.ProjectName;
        model["reading"] = flow.Reading;
        model["readingDone"] = flow.ReadingDone;
    }

    private static void Pick(WindowFlow flow, Dictionary<string, object?> model)
    {
        model["groupName"] = flow.GroupName;
        model["candidates"] = flow.Candidates;
        model["source"] = flow.Source;
        model["groupPlcs"] = flow.GroupPlcs;
        model["otherGroups"] = flow.OtherGroups.Select(f => MergeJson.Model(("family", f), ("candidates", flow.CandidatesOf(f)))).ToList();
        // Why a PLC cannot be the one with the change, for every PLC of the group (the screen says it on a click).
        model["pickRefusals"] = flow.GroupPlcs.Select(p => MergeJson.Model(("plc", p.Plc), ("reason", flow.PickRefusal(p.Plc)))).Where(m => m["reason"] != null).ToList();
    }

    private static void Review(WindowFlow flow, Dictionary<string, object?> model)
    {
        var overview = flow.Overview;
        model["source"] = flow.Source;
        model["readAt"] = flow.ReadAt;
        model["objects"] = flow.Objects.Select(o => MergeJson.Model(
            ("name", o.Name), ("what", o.What), ("newOn", o.NewOn), ("replacedOn", o.ReplacedOn),
            ("sourceVersionPlcs", o.SourceVersionPlcs), ("targetVersionPlcs", o.TargetVersionPlcs),
            ("changes", o.Changes), ("valueChanges", o.ValueChanges), ("same", o.Same), ("sameBecause", o.SameBecause),
            ("ticked", flow.IsTicked(o.Name)), ("alwaysLeftOut", flow.IsAlwaysLeftOut(o.Name)))).ToList();
        model["targetRows"] = flow.TargetRows;
        model["tickedTargets"] = flow.TickedTargets.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        model["tickedObjects"] = flow.TickedObjects;
        model["targetCount"] = flow.TargetCount;
        model["commonProblems"] = flow.CommonProblems;
        model["overview"] = overview == null ? null : MergeJson.Model(
            ("problems", overview.Problems), ("missingDependencies", overview.MissingDependencies), ("notes", overview.Notes),
            ("valueChanges", overview.ValueChanges), ("behind", overview.Behind), ("notCompiled", overview.NotCompiled),
            ("protectedNames", overview.ProtectedNames), ("leftOut", overview.LeftOut), ("alreadyTheSame", overview.AlreadyTheSame),
            ("blocked", overview.Blocked), ("planId", overview.Plan.PlanId));
        model["needsValueCheck"] = flow.NeedsValueCheck;
        model["valueChecked"] = flow.ValueChecked;
        model["valueChanges"] = flow.ValueChanges;
        model["minorityObjects"] = flow.MinorityObjects;
        model["minorityText"] = flow.MinorityText;
        model["behind"] = flow.Behind;
        model["behindText"] = flow.BehindText;
        model["switchPlc"] = flow.SwitchPlc;
        model["protectedNames"] = flow.ProtectedNames;
        model["notCompiledTargets"] = flow.NotCompiledTargets;
        model["leftOutByRule"] = flow.LeftOutByRule;
        model["copyRefusal"] = flow.CopyRefusal;
        model["canCopy"] = flow.CanCopy;
        model["acceptedNotCompiled"] = flow.AcceptedNotCompiledText;
    }

    private static void Running(WindowFlow flow, Dictionary<string, object?> model)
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
        model["lastStarted"] = flow.LastStarted;
        model["lastPlanId"] = flow.LastPlan?.PlanId;
        model["targetCount"] = flow.TargetCount;
    }

    /// <summary>The last line of the result screen's lines: the TiaMerge window draws it bold under the result lines.</summary>
    public const string NotSavedLine = CopySummary.NotSavedLine;

    /// <summary>What the result screen says under the alarms: what to do when it went well, and when it did not.</summary>
    public const string GoodLine = "Good?     Check the PLCs in TIA Portal and save there (Ctrl+S).";

    public const string NotGoodLine = "Not good?  Undo this copy, or close the project in TIA Portal without saving: that undoes everything.";

    private static void Result(WindowFlow flow, Dictionary<string, object?> model)
    {
        model["summary"] = flow.Summary;
        // The lines of the result screen in its order: the flow's lines, then the reminder that the project is not saved.
        model["resultLines"] = flow.ResultLines().Append(NotSavedLine).ToList();
        model["goodLine"] = GoodLine;
        model["notGoodLine"] = NotGoodLine;
        model["lastWasUndo"] = flow.LastWasUndo;
        model["lastReport"] = flow.LastReport;
        model["lastReportFile"] = flow.LastReportFile;
        model["lastBackupFolder"] = flow.LastBackupFolder;
        model["lastPlanId"] = flow.LastPlan?.PlanId;
        model["canUndoLast"] = flow.CanUndoLast;
        model["lastStarted"] = flow.LastStarted;
        model["lastFinished"] = flow.LastFinished;
        model["runLog"] = flow.RunLog;
        model["targetRows"] = flow.TargetRows;
    }

    private static void Undo(WindowFlow flow, Dictionary<string, object?> model)
    {
        model["history"] = flow.HistoryOfProject;
        model["selectedRecord"] = flow.SelectedRecord;
        model["tickedUndoPlcs"] = flow.TickedUndoPlcs.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        model["canUndo"] = flow.CanUndo;
    }

    private static void Grid(WindowFlow flow, Dictionary<string, object?> model)
    {
        model["gridGroup"] = flow.GridGroup;
        model["gridColumns"] = flow.GridColumns;
        model["gridRows"] = flow.GridRows.Select((row, index) => MergeJson.Model(("row", index), ("name", row.Name), ("what", row.What),
            ("protected", row.Protected), ("differs", row.Differs), ("ownVersionOnEveryPlc", row.OwnVersionOnEveryPlc), ("cells", row.Cells), ("versions", row.Versions))).ToList();
        model["gridHidden"] = flow.GridHidden;
        model["gridObjectCount"] = flow.GridObjectCount;
        model["gridDetail"] = flow.GridDetail;
        model["gridChosenPlc"] = flow.GridChosenPlc;
        model["gridAlsoSame"] = flow.GridAlsoSame;
        model["otherGridGroups"] = flow.OtherGridGroups.Select(g => MergeJson.Model(("family", g.Family), ("differingPlcs", g.DifferingPlcs))).ToList();
    }

    private static void Settings(WindowFlow flow, Dictionary<string, object?> model)
    {
        model["settingsOpenedAs"] = flow.SettingsOpenedAs;
        model["settingsInUseFrom"] = flow.SettingsInUseFrom;
        model["groups"] = flow.Groups.Select((g, index) => MergeJson.Model(("group", index), ("name", g.Name), ("plcs", g.Plcs),
            ("protected", g.Protected), ("originalName", g.OriginalName))).ToList();
        model["ungrouped"] = flow.Ungrouped;
        model["settingsProblem"] = flow.SettingsProblem;
        model["projectPlcs"] = flow.ProjectPlcs;
        model["settingsFileToWrite"] = flow.SettingsFileToWrite;
        model["settingsFileExists"] = flow.SettingsFileExists;
        model["hasReading"] = flow.Snapshot != null;
        model["ownValues"] = Enumerable.Range(0, flow.Groups.Count).Select(g => MergeJson.Model(("group", g), ("objects", flow.OwnValuesOf(g)))).ToList();
        model["objectsToTick"] = Enumerable.Range(0, flow.Groups.Count).Select(g => MergeJson.Model(("group", g), ("objects", flow.ObjectsOfGroup(g).Select(o => MergeJson.Model(("name", o.Name), ("what", o.What), ("protected", flow.IsProtected(g, o.Name))))))).ToList();
    }
}
