using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Hmi;

/// <summary>What came out of a copy or an undo: one title and the lines under it.</summary>
public sealed class HmiSummary
{
    public string Title { get; set; } = "";
    public List<string> Lines { get; set; } = new();

    /// <summary>True when something did not go as planned: a panel put back, stopped, or nothing copied.</summary>
    public bool HasAlarm { get; set; }
    public string PlansFolder { get; set; } = "";

    private static string N(int count, string thing) => count + " " + thing + (count == 1 ? "" : "s");

    public static HmiSummary OfCopy(HmiPlan plan, HmiCopyReport report)
    {
        var updated = report.Panels.Count(p => p.State == HmiPanelState.Updated);
        var putBack = report.Panels.Count(p => p.State == HmiPanelState.PutBack && p.PutBackCompletely);
        // A panel that could not be put back completely still holds something of the copy: its journal says what.
        var leftPartly = report.Panels.Count(p => p.State == HmiPanelState.PutBack && !p.PutBackCompletely);
        var stopped = report.Panels.Count(p => p.State == HmiPanelState.Stopped);
        var title = HmiFlow.Panels(updated) + " updated and checked";
        if (putBack > 0) title += ", " + putBack + " put back";
        if (leftPartly > 0) title += ", " + HmiFlow.Panels(leftPartly) + " left partly changed";
        if (stopped > 0) title += ", " + HmiFlow.Panels(stopped) + " not touched";
        var summary = new HmiSummary
        {
            Title = title, PlansFolder = report.PlansFolder, HasAlarm = putBack + leftPartly + stopped > 0 || updated == 0
        };
        foreach (var panel in report.Panels)
        {
            switch (panel.State)
            {
                case HmiPanelState.Updated:
                    summary.Lines.Add(panel.Hmi + ": " + N(panel.Created, "tag") + " made, " + N(panel.Changed, "tag") + " changed. Every tag is as its source.");
                    break;
                case HmiPanelState.PutBack:
                    summary.Lines.Add(panel.Hmi + (panel.PutBackCompletely ? ": put back as it was. " : ": NOT put back completely. ") + panel.Message);
                    break;
                default:
                    summary.Lines.Add(panel.Hmi + ": not touched. " + panel.Message);
                    break;
            }
        }
        if (leftPartly > 0)
            summary.Lines.Add("! A panel that is left partly changed can be put back with 'Undo an earlier copy'. Do not save the project before that is done.");
        if (!string.IsNullOrEmpty(report.StoppedReason)) summary.Lines.Add(report.StoppedReason);
        summary.Lines.Add(CopySummary.NotSavedLine);
        summary.Lines.Add(leftPartly > 0
            ? "Good?  Check the panels in TIA Portal.   Not good?  'Undo an earlier copy' puts every panel back as it was, also " + HmiFlow.Panels(leftPartly) + " left partly changed."
            : "Good?  Check the panels in TIA Portal and save there (Ctrl+S).   Not good?  Undo this copy.");
        summary.Lines.Add("Journals of this copy: " + Path.Combine(report.PlansFolder, plan.PlanId));
        return summary;
    }

    public static HmiSummary OfUndo(HmiCopyReport report)
    {
        var undone = report.Panels.Count(p => p.State == HmiPanelState.Undone);
        var summary = new HmiSummary
        {
            Title = HmiFlow.Panels(undone) + " put back as they were", PlansFolder = report.PlansFolder, HasAlarm = undone != report.Panels.Count
        };
        foreach (var panel in report.Panels)
            summary.Lines.Add(panel.State == HmiPanelState.Undone
                ? panel.Hmi + ": put back as it was before the copy."
                : panel.Hmi + ": not undone. " + panel.Message);
        summary.Lines.Add(CopySummary.NotSavedLine);
        return summary;
    }
}

public sealed partial class HmiFlow
{
    private HmiPlan? _lastPlan;
    private HmiCopyReport? _lastReport;

    /// <summary>The step of the copy or the undo that runs; null when none runs.</summary>
    public HmiStep? Step { get; private set; }

    /// <summary>What the engine does now, in words.</summary>
    public string StepLine => Step == null ? "" : Step.Phase switch
    {
        HmiCopyPhase.Checking => "Checking that nothing changed since the reading: " + Step.Hmi + " (" + Step.Index + " of " + Step.Total + ")",
        HmiCopyPhase.Making => "Making and changing the tags of " + Step.Hmi + " (" + Step.Index + " of " + Step.Total + ")",
        HmiCopyPhase.CheckingPanel => "Reading the tags of " + Step.Hmi + " back",
        HmiCopyPhase.Undoing => "Putting back " + Step.Hmi + " (" + Step.Index + " of " + Step.Total + ")",
        _ => Step.Hmi + " done" + (Step.Outcome == HmiPanelState.PutBack ? ": put back" : "")
    };

    /// <summary>How many panels are updated (or undone), put back, and not done.</summary>
    public int Done { get; private set; }
    public int PutBack { get; private set; }
    public int NotDone { get; private set; }

    /// <summary>How many panels the job that runs is for: the ticked panels of the copy, or the panels of an undo.</summary>
    public int JobTotal => _jobTotal;
    private int _jobTotal;

    /// <summary>How long the rest of the copy still takes, when that can be said.</summary>
    public string TimeLeftText => JobStarted == null || Step == null
        ? ""
        : TimeLeft.Text(JobStarted.Value, DateTime.Now, Done + PutBack + NotDone, JobTotal);

    private bool _stopAsked;

    /// <summary>
    /// True from "Stop after this panel" until the job ends: the panels after the current one are left alone.
    /// The window sets it on its own thread while the job runs on the thread of the engine.
    /// </summary>
    public bool StopAsked
    {
        get => Volatile.Read(ref _stopAsked);
        private set => Volatile.Write(ref _stopAsked, value);
    }

    public HmiSummary? Summary { get; private set; }

    /// <summary>The lines of the result: its title first.</summary>
    public IReadOnlyList<string> ResultLines()
    {
        var lines = new List<string>();
        if (Summary != null)
        {
            lines.Add(Summary.Title);
            lines.AddRange(Summary.Lines);
        }
        return lines;
    }

    /// <summary>Stops after the panel that is being written now. The rest is not touched and the result names it.</summary>
    public void StopAfterThisHmi()
    {
        if (!IsBusy || StopAsked) return;
        StopAsked = true;
        Say("Stop after this panel, as it was asked.");
        Touch();
    }

    private void Count(HmiStep step)
    {
        if (step.Phase != HmiCopyPhase.Done) return;
        if (step.Outcome == HmiPanelState.PutBack) PutBack++;
        else if (step.Outcome == HmiPanelState.Updated || step.Outcome == HmiPanelState.Undone) Done++;
        else NotDone++;
    }

    private bool AskedToStop() => StopAsked;

    private void StartJob(int panels)
    {
        StopAsked = false;
        Done = 0;
        PutBack = 0;
        NotDone = 0;
        Step = null;
        _jobTotal = panels;
        // The log shows what this job says, not what the job before it said.
        lock (_runLogGate) _runLog.Clear();
    }

    /// <summary>
    /// Carries out the plan on the ticked panels. The window asked before this. True when the copy ran to a
    /// result; false when it was refused or failed before anything was written (then the window is still on the review).
    /// A plan is carried out once: from the result on, this does nothing.
    /// </summary>
    public bool ConfirmCopy()
    {
        if (IsBusy || _plan == null || State != WindowState.Review || TickedTargets.Count == 0) return false;
        var plan = TickedPlan();
        // The plan is on disk before anything is written: its journals lie next to it.
        try { Store.SavePlan(plan); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Error = "The plan could not be written: " + ex.Message + " Nothing was changed in the project.";
            Touch();
            return false;
        }
        _lastPlan = plan;
        _lastReport = null;
        StartJob(plan.Targets.Count);
        Summary = null;
        State = WindowState.Copying;
        Run("Copying tags to " + Panels(plan.Targets.Count) + " ...", () =>
        {
            Say("");
            _lastReport = _engine.Copy(plan, plan.Targets.Select(t => t.Hmi).ToList(), Store, Say, step => { Step = step; Count(step); Touch(); }, AskedToStop);
            CountFrom(_lastReport);
            Summary = HmiSummary.OfCopy(plan, _lastReport);
            State = WindowState.Result;
        });
        // Refused or failed before a result: back on the review, with the reason.
        if (State == WindowState.Copying) State = WindowState.Review;
        Step = null;
        StopAsked = false;
        Touch();
        return State == WindowState.Result;
    }

    private void CountFrom(HmiCopyReport report)
    {
        Done = report.Panels.Count(p => p.State == HmiPanelState.Updated || p.State == HmiPanelState.Undone);
        PutBack = report.Panels.Count(p => p.State == HmiPanelState.PutBack);
        NotDone = report.Panels.Count(p => p.State == HmiPanelState.Stopped);
    }

    /// <summary>Back to the start, for a new copy.</summary>
    public void NewCopy()
    {
        if (IsBusy) return;
        State = WindowState.Start;
        _plan = null;
        _reading = null;
        Source = null;
        Summary = null;
        Notice = "";
        Error = "";
        Touch();
    }

    // ---- undo --------------------------------------------------------------------------------------------

    /// <summary>True when a panel of the last copy can still be put back from its journal.</summary>
    public bool CanUndoLast => _lastPlan != null && CanStillUndo(_lastPlan);

    private bool CanStillUndo(HmiPlan plan)
    {
        try
        {
            return Store.List(plan.ProjectPath).Any(r => r.PlanId == plan.PlanId && r.Panels.Any(p => p.CanUndo));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }

    public WindowConfirmation UndoLastConfirmation() => new()
    {
        Title = "Undo this copy?",
        Text = "Put back on every panel of this copy what was there before it. The project is not saved by Super Tia.",
        YesButton = "Undo this copy"
    };

    /// <summary>Undoes the last copy on every panel it updated.</summary>
    public bool UndoLast()
    {
        if (IsBusy || _lastPlan == null || _lastReport == null) return false;
        var hmis = _lastReport.Panels.Where(p => p.State == HmiPanelState.Updated).Select(p => p.Hmi).ToList();
        return UndoPanels(_lastPlan, hmis, WindowState.Result);
    }

    /// <summary>
    /// Undoes a plan on the given panels. True when the undo ran to a result. When it is refused or fails
    /// before that, the window goes back to where the undo was asked for ("back"), with the reason.
    /// </summary>
    private bool UndoPanels(HmiPlan plan, IReadOnlyList<string> hmis, WindowState back)
    {
        if (hmis.Count == 0) return false;
        StartJob(hmis.Count);
        State = WindowState.Undoing;
        var ran = false;
        Run("Undoing the copy of HMI tags on " + Panels(hmis.Count) + " ...", () =>
        {
            Say("");
            var report = _engine.Undo(plan, hmis, Store, Say, step => { Step = step; Count(step); Touch(); });
            CountFrom(report);
            Summary = HmiSummary.OfUndo(report);
            State = WindowState.Result;
            ran = true;
        });
        if (!ran) State = back;
        Step = null;
        StopAsked = false;
        Touch();
        return ran;
    }

    /// <summary>The earlier copies of HMI tags in this project, newest first.</summary>
    public IReadOnlyList<HmiRecord> HistoryOfProject { get; private set; } = Array.Empty<HmiRecord>();

    /// <summary>
    /// True when the project has earlier copies of HMI tags that can still be undone: the start screen then
    /// offers the way there (an interrupted copy says to undo it — the way must be on the screen that says so).
    /// </summary>
    public bool HasUndoableCopies
    {
        get
        {
            if (!ProjectOpen || IsBusy) return false;
            try
            {
                return Store.List(Project != null && Project.HasProject ? Project.ProjectPath : Config.ProjectPath)
                    .Any(r => Project == null || PathUtil.SamePath(r.ProjectPath, Project.ProjectPath));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return false;
            }
        }
    }
    public HmiRecord? SelectedRecord { get; private set; }

    /// <summary>The panels of the chosen earlier copy that are ticked to be put back.</summary>
    public IReadOnlyList<string> TickedUndoHmis { get; private set; } = Array.Empty<string>();

    public void ShowUndo()
    {
        if (IsBusy) return;
        try
        {
            HistoryOfProject = Store.List(Project != null && Project.HasProject ? Project.ProjectPath : Config.ProjectPath);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            HistoryOfProject = Array.Empty<HmiRecord>();
            Error = "The earlier copies could not be read: " + ex.Message;
        }
        // The newest copy that still has a panel to put back; else the newest.
        SelectedRecord = HistoryOfProject.FirstOrDefault(r => r.Panels.Any(p => p.CanUndo)) ?? HistoryOfProject.FirstOrDefault();
        TickedUndoHmis = Undoable(SelectedRecord);
        State = WindowState.Undo;
        Notice = "";
        Error = Error.StartsWith("The earlier copies", StringComparison.Ordinal) ? Error : "";
        Touch();
    }

    private static IReadOnlyList<string> Undoable(HmiRecord? record) =>
        record == null ? Array.Empty<string>() : record.Panels.Where(p => p.CanUndo).Select(p => p.Hmi).ToList();

    public void SelectRecord(HmiRecord record)
    {
        if (IsBusy) return;
        SelectedRecord = HistoryOfProject.FirstOrDefault(r => r.PlanId == record.PlanId) ?? record;
        TickedUndoHmis = Undoable(SelectedRecord);
        Touch();
    }

    public void ToggleUndoHmi(string hmi, bool on)
    {
        if (IsBusy || SelectedRecord == null || !SelectedRecord.Panels.Any(p => p.Hmi == hmi && p.CanUndo)) return;
        var ticked = TickedUndoHmis.ToList();
        if (on && !ticked.Contains(hmi, StringComparer.OrdinalIgnoreCase)) ticked.Add(hmi);
        if (!on) ticked.RemoveAll(t => string.Equals(t, hmi, StringComparison.OrdinalIgnoreCase));
        TickedUndoHmis = ticked.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        Touch();
    }

    public bool CanUndo => !IsBusy && State == WindowState.Undo && SelectedRecord != null && TickedUndoHmis.Count > 0;

    public WindowConfirmation UndoConfirmation() => new()
    {
        Title = "Undo " + Panels(TickedUndoHmis.Count) + "?",
        Text = "Put back on " + Panels(TickedUndoHmis.Count) + " of the copy of " + (SelectedRecord?.Source ?? "")
            + " what was there before that copy. The project is not saved by Super Tia.",
        YesButton = "Undo " + Panels(TickedUndoHmis.Count)
    };

    /// <summary>Undoes the chosen earlier copy on the ticked panels. True when the undo ran to a result.</summary>
    public bool ConfirmUndo()
    {
        if (!CanUndo || SelectedRecord == null) return false;
        HmiPlan plan;
        try { plan = Store.LoadPlan(SelectedRecord.PlanId); }
        catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException)
        {
            Error = ex.Message + " Nothing was changed in the project.";
            Touch();
            return false;
        }
        return UndoPanels(plan, TickedUndoHmis.ToList(), WindowState.Undo);
    }
}
