using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Window;

public sealed partial class WindowFlow
{
    private const string StoppedOnRequest = "stopped on request";
    private bool _stopAsked;

    // ---- copying -------------------------------------------------------------------------------------

    /// <summary>What the copy or the undo is doing now; null when nothing runs.</summary>
    public SyncStep? Step { get; private set; }

    /// <summary>How many PLCs the copy or the undo that runs now has in total.</summary>
    public int JobTotal { get; private set; }

    /// <summary>Every line the engine reported while it copied or undid, each with its time; of the job that runs now or ran last.</summary>
    public IReadOnlyList<string> RunLog
    {
        get { lock (_runLogGate) return _runLog.ToList(); }
    }

    /// <summary>PLCs that are finished, counted while the job runs: updated, put back, or not done well.</summary>
    public int Done { get; private set; }
    public int PutBack { get; private set; }
    public int NotDone { get; private set; }

    /// <summary>True after "Stop after this PLC": the PLCs after the current one are not touched.</summary>
    public bool StopAsked => Volatile.Read(ref _stopAsked);

    public SyncPlan? LastPlan { get; private set; }
    public SyncReport? LastReport { get; private set; }
    public CopySummary? Summary { get; private set; }
    public bool LastWasUndo { get; private set; }
    public string LastReportFile { get; private set; } = "";

    /// <summary>When the copy or the undo that ran last began and ended.</summary>
    public DateTime? LastStarted { get; private set; }
    public DateTime? LastFinished { get; private set; }

    /// <summary>Where the backups of the copy that ran last are; empty when nothing was written.</summary>
    public string LastBackupFolder { get; private set; } = "";

    /// <summary>The result screen can offer "Undo this copy": a copy was made and at least one PLC was updated.</summary>
    public bool CanUndoLast => State == WindowState.Result && !LastWasUndo && LastReport != null && LastReport.Plcs.Any(p => p.State == PlcSyncState.Succeeded);

    /// <summary>The line of the step the copy or the undo is on now; empty when nothing runs.</summary>
    public string StepLine => Step == null ? "" : StepText.Of(Step);

    /// <summary>"about 8 min left" from the PLCs that are finished; empty when it cannot be said yet.</summary>
    public string TimeLeftText => JobStarted == null || Step == null
        ? ""
        : TimeLeft.Text(JobStarted.Value, DateTime.Now, Done + PutBack + NotDone, JobTotal);

    public WindowConfirmation CopyConfirmation()
    {
        var n = TargetCount;
        var unticked = TargetRows.Where(r => !r.Ticked).Select(r => r.Plc).ToList();
        var leftOut = LeftOutByRule;
        var again = TargetRows.Where(r => r.Ticked && r.Again > 0).ToList();
        return new WindowConfirmation
        {
            Title = "Copy to " + Count(n, "PLC") + "?",
            YesButton = "Copy to " + Count(n, "PLC"),
            Text = "The changes of " + Source?.Plc + " are copied to " + Count(n, "PLC") + ". Super Tia backs up everything it changes and checks every PLC."
                + "\nDo not change these PLCs in TIA Portal while it runs."
                + (unticked.Count > 0 ? "\n" + Count(unticked.Count, "PLC") + " " + (unticked.Count == 1 ? "is" : "are") + " not ticked and " + (unticked.Count == 1 ? "gets" : "get") + " nothing: " + Joined(unticked) + "." : "")
                + (leftOut.Count > 0 ? "\nAlways left out from " + Source?.Plc + ": " + Joined(leftOut) + "." : "")
                + (again.Count > 0
                    ? "\n" + Count(again.Count, "PLC") + " " + (again.Count == 1 ? "has" : "have") + " some objects already: " + (again.Count == 1 ? "it" : "they") + " only get them again, so that the compare of TIA Portal shows them as identical."
                    : "")
                + "\nThe project is not saved by Super Tia."
        };
    }

    /// <summary>Writes the plan file, then carries it out. False when nothing was written; the reason is in <see cref="Error"/>.</summary>
    public bool ConfirmCopy()
    {
        if (IsBusy) return false;
        var refusal = CopyRefusal;
        if (refusal != null)
        {
            Error = refusal;
            Touch();
            return false;
        }
        var plan = MakePlan(_newPlanId());
        if (plan.HasProblems)
        {
            RefreshPlan();
            Error = "The copy cannot be carried out yet: " + string.Join(" ", plan.Targets.SelectMany(t => t.Problems).Select(p => p.Message).Distinct());
            Touch();
            return false;
        }
        try
        {
            _store.Save(plan, null);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            Error = "The plan could not be written to " + _store.PlansDir + ": " + ex.Message + " Nothing was changed in the project.";
            Log("error: " + ex.Message);
            Touch();
            return false;
        }
        return RunCopy(plan, undo: false);
    }

    private bool RunCopy(SyncPlan plan, bool undo)
    {
        LastPlan = plan;
        LastWasUndo = undo;
        LastReport = null;
        Summary = null;
        Step = null;
        Done = PutBack = NotDone = 0;
        _stopAsked = false;
        lock (_runLogGate) _runLog.Clear();
        var plcs = undo ? TickedUndoPlcs.ToList() : plan.TargetPlcs.ToList();
        JobTotal = plcs.Count;
        Busy = undo
            ? "Undoing the copy of " + plan.SourcePlc + " on " + Count(JobTotal, "PLC")
            : "Copying the changes of " + plan.SourcePlc + " to " + Count(JobTotal, "PLC");
        State = undo ? WindowState.Undoing : WindowState.Copying;
        Notice = "";
        Error = "";
        JobStarted = DateTime.Now;
        LastStarted = JobStarted;
        LastFinished = null;
        LastBackupFolder = "";
        Touch();
        SyncReport report;
        try
        {
            report = undo
                ? _engine.Undo(plan, plcs, _store.BackupsDir, AddLog, OnStep)
                : _engine.Copy(plan, ProtectedObjects(), _store.BackupsDir, AddLog, OnStep, () => Volatile.Read(ref _stopAsked));
        }
        catch (WindowRefusedException ex)
        {
            // The engine refuses before the first write, so nothing was written. The window stays where it was and shows the lines.
            if (ex.Reason == RefusalReason.UnsavedProject && ProjectState != null)
                ProjectState = new ProjectState { ProjectPath = ProjectState.ProjectPath, IsModified = true, Plcs = ProjectState.Plcs };
            Busy = "";
            JobStarted = null;
            State = undo ? WindowState.Undo : WindowState.Review;
            Error = string.Join("\n", ex.Lines) + (ex.Reason == RefusalReason.Stale ? "\nClick 'Read again' to read the PLCs as they are now." : "");
            Log("refused: " + ex.Message);
            Touch();
            return false;
        }
        catch (Exception ex)
        {
            // No report of what was written: the backup journals on disk are the way to undo it.
            Busy = "";
            JobStarted = null;
            var message = ex is WindowException ? ex.Message : "Something unexpected went wrong: " + ex.Message;
            Error = undo
                ? message
                : message + "\nThe PLC it was working on may be partly changed. Do NOT save the project. Click 'Undo an earlier copy', or close the project in TIA Portal without saving.";
            AddLog("error: " + ex.Message);
            Log("unexpected during " + (undo ? "undo" : "copy") + ": " + ex);
            State = WindowState.Start;
            Touch();
            return false;
        }
        Busy = "";
        JobStarted = null;
        LastReport = report;
        Summary = undo ? CopySummary.OfUndo(report) : CopySummary.Of(report);
        Done = report.Plcs.Count(p => p.State == (undo ? PlcSyncState.RolledBack : PlcSyncState.Succeeded));
        PutBack = undo ? 0 : report.Plcs.Count(p => p.State == PlcSyncState.RolledBack);
        NotDone = report.Plcs.Count - Done - PutBack - Summary.NotTouched.Count;
        try { LastReportFile = _store.SaveReport(report, undo); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { LastReportFile = ""; }
        LastFinished = DateTime.Now;
        LastBackupFolder = report.BackupRoot.Length > 0 && report.PlanId.Length > 0 ? Path.Combine(report.BackupRoot, report.PlanId) : "";
        Step = null;
        _stopAsked = false;
        State = WindowState.Result;
        Touch();
        return true;
    }

    /// <summary>Asks the copy to stop after the PLC it is working on. Never in the middle of a PLC.</summary>
    public void StopAfterThisPlc()
    {
        if (!IsBusy || State != WindowState.Copying) return;
        // Set on the thread of the window while the job runs on the thread of the engine.
        Volatile.Write(ref _stopAsked, true);
        Touch();
    }

    private void OnStep(SyncStep step)
    {
        if (step.Phase == CopyPhase.Done)
        {
            if (step.Outcome == PlcSyncState.Succeeded) Done++;
            else if (step.Outcome == PlcSyncState.RolledBack) PutBack++;
            else NotDone++;
        }
        Step = step;
        Touch();
    }

    private void AddLog(string line)
    {
        if (line.Length > 0)
        {
            lock (_runLogGate) _runLog.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + line);
        }
        Log(line);
    }

    /// <summary>The objects the settings protect; the copy refuses a plan that writes one of them.</summary>
    private IReadOnlyList<string> ProtectedObjects() => Config.GetFamily(_family.Name)?.Protected.ToList() ?? new List<string>();

    /// <summary>
    /// The lines of the result screen under its title: the PLCs that got nothing, the PLCs put back, why a
    /// PLC was not done, and the alarms in red.
    /// </summary>
    public IReadOnlyList<string> ResultLines()
    {
        var summary = Summary;
        if (summary == null) return Array.Empty<string>();
        var lines = new List<string>();
        if (!LastWasUndo)
        {
            var left = TargetRows.Where(r => !r.Ticked).Select(r => r.Plc).ToList();
            if (left.Count > 0) lines.Add(Count(left.Count, "PLC") + " not ticked, " + (left.Count == 1 ? "it gets" : "they get") + " nothing: " + Joined(left));
            lines.Add(Count(summary.PutBack, "PLC") + " put back");
        }
        if (summary.NotTouched.Count > 0)
            lines.Add("Stopped as you asked. " + Count(summary.NotTouched.Count, "PLC") + " " + (summary.NotTouched.Count == 1 ? "was" : "were") + " not touched: "
                + Joined(summary.NotTouched) + ".");
        lines.AddRange(summary.Reasons);
        return lines;
    }

    /// <summary>Back to the start; a new reading is needed before the next copy.</summary>
    public void NewCopy()
    {
        if (IsBusy) return;
        Overview = null;
        _offered = null;
        LastPlan = null;
        LastReport = null;
        Summary = null;
        Step = null;
        Notice = "";
        Error = "";
        Search();
    }

    // ---- undo ---------------------------------------------------------------------------------------

    public IReadOnlyList<SyncRecord> History { get; private set; } = Array.Empty<SyncRecord>();
    public SyncRecord? SelectedRecord { get; private set; }

    /// <summary>The earlier copies in the open project; a copy made in another folder with the same settings is not shown.</summary>
    public IReadOnlyList<SyncRecord> HistoryOfProject =>
        History.Where(r => Project == null || PathUtil.SamePath(r.ProjectPath, Project.ProjectPath)).ToList();

    /// <summary>The PLCs of the selected copy that are ticked for undo; at first every PLC that can still be undone.</summary>
    public IReadOnlyCollection<string> TickedUndoPlcs =>
        _tickedUndoPlcs ?? new HashSet<string>(SelectedRecord?.Plcs.Where(p => p.CanRollback).Select(p => p.Plc) ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

    public void ShowUndo()
    {
        if (IsBusy) return;
        Run("Reading the earlier copies ...", () =>
        {
            History = _store.ListSyncs();
            var interrupted = InterruptedCopy;
            SelectedRecord = interrupted != null ? HistoryOfProject.FirstOrDefault(r => Same(r.PlanId, interrupted.PlanId)) : null;
            _tickedUndoPlcs = null;
            State = WindowState.Undo;
            Notice = HistoryOfProject.Count == 0 ? "There is no earlier copy in this project to undo." : "";
        });
    }

    /// <summary>He chose an earlier copy from the list.</summary>
    public void SelectRecord(SyncRecord record)
    {
        if (IsBusy) return;
        SelectedRecord = History.FirstOrDefault(r => Same(r.PlanId, record.PlanId)) ?? record;
        _tickedUndoPlcs = null;
        Error = "";
        Touch();
    }

    public void ToggleUndoPlc(string plc, bool on)
    {
        if (IsBusy || SelectedRecord == null) return;
        var set = new HashSet<string>(TickedUndoPlcs, StringComparer.OrdinalIgnoreCase);
        if (on && SelectedRecord.Plcs.Any(p => Same(p.Plc, plc) && p.CanRollback)) set.Add(plc);
        else set.Remove(plc);
        _tickedUndoPlcs = set;
        Touch();
    }

    public bool CanUndo => State == WindowState.Undo && !IsBusy && SelectedRecord != null && TickedUndoPlcs.Count > 0;

    public WindowConfirmation UndoConfirmation()
    {
        var n = TickedUndoPlcs.Count;
        return new WindowConfirmation
        {
            Title = "Undo " + Count(n, "PLC") + "?",
            YesButton = "Undo " + Count(n, "PLC"),
            Text = "On " + Count(n, "PLC") + " everything is put back as it was before the copy of " + When(SelectedRecord?.CreatedUtc ?? "") + "."
                + "\nPLCs you changed in TIA Portal after the copy are left alone and are named."
                + "\nThe project is not saved by Super Tia."
        };
    }

    public bool ConfirmUndo()
    {
        if (!CanUndo) return false;
        SyncPlan plan;
        try
        {
            plan = _store.LoadPlan(SelectedRecord!.PlanFile);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
        {
            Error = "The plan of this copy cannot be read: " + ex.Message + " Nothing was changed in the project.";
            Log("error: " + ex.Message);
            Touch();
            return false;
        }
        return RunCopy(plan, undo: true);
    }

    /// <summary>Asks to undo the copy that was just made; only PLCs that were updated are ticked.</summary>
    public WindowConfirmation UndoLastConfirmation()
    {
        var done = LastReport?.Plcs.Where(p => p.State == PlcSyncState.Succeeded).Select(p => p.Plc).ToList() ?? new List<string>();
        _tickedUndoPlcs = new HashSet<string>(done, StringComparer.OrdinalIgnoreCase);
        return new WindowConfirmation
        {
            Title = "Undo this copy?",
            YesButton = "Undo " + Count(done.Count, "PLC"),
            Text = "On " + Count(done.Count, "PLC") + " everything is put back as it was before the copy.\nThe project is not saved by Super Tia."
        };
    }

    public bool UndoLast()
    {
        if (IsBusy || LastPlan == null || LastWasUndo || _tickedUndoPlcs == null || _tickedUndoPlcs.Count == 0) return false;
        var record = _store.ListSyncs().FirstOrDefault(r => Same(r.PlanId, LastPlan.PlanId));
        if (record == null)
        {
            Error = "This copy cannot be undone from here: its plan was not found under " + _store.PlansDir + ".";
            Touch();
            return false;
        }
        History = _store.ListSyncs();
        SelectedRecord = record;
        return RunCopy(LastPlan, undo: true);
    }
}
