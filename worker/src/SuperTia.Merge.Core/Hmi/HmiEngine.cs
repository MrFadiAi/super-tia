using SuperTia.Merge.Window;

namespace SuperTia.Merge.Hmi;

/// <summary>Progress of a reading of the HMIs: which panel (the nth of all).</summary>
public sealed class HmiProgress
{
    public string Hmi { get; set; } = "";
    public int Index { get; set; }
    public int Total { get; set; }
}

public enum HmiCopyPhase
{
    /// <summary>The panels are read again to check that nothing changed since the reading.</summary>
    Checking,
    Making,
    CheckingPanel,
    Done,
    Undoing
}

/// <summary>One step of a copy or an undo, for the screen.</summary>
public sealed class HmiStep
{
    public HmiCopyPhase Phase { get; set; }
    public string Hmi { get; set; } = "";
    public int Index { get; set; }
    public int Total { get; set; }

    /// <summary>How the panel ended; only with <see cref="HmiCopyPhase.Done"/>.</summary>
    public HmiPanelState? Outcome { get; set; }
}

public enum HmiPanelState
{
    Updated,

    /// <summary>The check failed or TIA Portal refused a tag: the panel was put back as it was.</summary>
    PutBack,
    Stopped,

    /// <summary>Of an undo: the panel is as it was before the copy.</summary>
    Undone
}

public sealed class HmiPanelResult
{
    public string Hmi { get; set; } = "";
    public HmiPanelState State { get; set; }
    public string Message { get; set; } = "";

    /// <summary>For a panel that was put back: false when something of the copy is still on the panel. Its journal says what.</summary>
    public bool PutBackCompletely { get; set; } = true;

    public int Created { get; set; }
    public int Changed { get; set; }
}

public sealed class HmiCopyReport
{
    public string PlanId { get; set; } = "";
    public string ProjectPath { get; set; } = "";
    public string PlansFolder { get; set; } = "";
    public List<HmiPanelResult> Panels { get; set; } = new();
    public string StoppedReason { get; set; } = "";

    public bool AllPutBackOrStopped => Panels.Count > 0 && Panels.All(p => p.State != HmiPanelState.Updated);
}

/// <summary>
/// What the HMI part of the window needs from TIA Portal. Every method blocks until it is done and is called
/// on the window's worker thread. A refusal before anything was written is a <see cref="WindowRefusedException"/>;
/// anything else that goes wrong is a <see cref="WindowException"/> with a message for the user.
/// </summary>
public interface IHmiEngine
{
    /// <summary>The projects TIA Portal has open; nothing is connected.</summary>
    IReadOnlyList<OpenProject> FindProjects();

    /// <summary>
    /// Connects once: tells whether the project has unsaved changes, and reads the connections and the tags of
    /// every Unified panel into a new folder under readingsFolder. Never writes the project.
    /// </summary>
    HmiReading Read(string projectPath, string readingsFolder, Action<HmiProgress> progress);

    bool HasUnsavedChanges(string projectPath);

    /// <summary>
    /// Carries out the plan on the given panels. stop is asked between two panels; when it says yes the panels
    /// after the current one are left alone and the report names them.
    /// </summary>
    HmiCopyReport Copy(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step, Func<bool> stop);

    /// <summary>Undoes the plan on the given panels from their journals.</summary>
    HmiCopyReport Undo(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step);
}
