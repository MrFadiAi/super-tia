using SuperTia.Merge.Config;
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Service;

/// <summary>A refusal the engine threw before it wrote anything, as the actions report it: the reason and the lines.</summary>
public sealed class MergeRefusalRecord
{
    public MergeRefusalRecord(WindowRefusedException ex)
    {
        Reason = ex.Reason switch
        {
            RefusalReason.UnsavedProject => "unsavedProject",
            RefusalReason.Stale => "stale",
            _ => "other"
        };
        Lines = ex.Lines.ToList();
        Text = string.Join("\n", ex.Lines);
    }

    public string Reason { get; }

    public IReadOnlyList<string> Lines { get; }

    public string Text { get; }
}

/// <summary>
/// Wraps the engine the flows talk to and remembers the last refusal (WindowRefusedException) that went through
/// it, with its reason. The flows catch that exception themselves and keep only its lines, and a job wants to say
/// why it was refused (unsaved project, stale). Nothing else changes: every call goes straight to the real engine.
/// </summary>
public sealed class MergeEngineRecorder : IWindowEngine, IHmiEngine
{
    private readonly IWindowEngine? _window;
    private readonly IHmiEngine? _hmi;

    public MergeEngineRecorder(IWindowEngine engine) => _window = engine;

    public MergeEngineRecorder(IHmiEngine engine) => _hmi = engine;

    /// <summary>The last refusal that went through; null when there was none. The action reads it after the flow returned.</summary>
    public MergeRefusalRecord? LastRefusal { get; private set; }

    public void Forget() => LastRefusal = null;

    private T Record<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (WindowRefusedException ex)
        {
            LastRefusal = new MergeRefusalRecord(ex);
            throw;
        }
    }

    // ---- IWindowEngine ------------------------------------------------------------------------------------------------

    public IReadOnlyList<OpenProject> FindProjects() => _window!.FindProjects();

    public IReadOnlyList<PlcInfo> ListPlcs(string projectPath) => Record(() => _window!.ListPlcs(projectPath));

    public ProjectReading ReadAll(string projectPath, IReadOnlyList<FamilyConfig> families, string snapshotDir, Snapshot? baseline, string readingsFolder, Action<SnapshotProgress> progress, string? siblingsRoot = null) =>
        Record(() => _window!.ReadAll(projectPath, families, snapshotDir, baseline, readingsFolder, progress, siblingsRoot));

    public bool HasUnsavedChanges(string projectPath) => Record(() => _window!.HasUnsavedChanges(projectPath));

    public PlcCompileReport CompilePlc(string projectPath, string plcName) => Record(() => _window!.CompilePlc(projectPath, plcName));

    public SyncReport Copy(SyncPlan plan, IReadOnlyList<string> protectedObjects, string backupRoot, Action<string> log, Action<SyncStep> step, Func<bool> stop) =>
        Record(() => _window!.Copy(plan, protectedObjects, backupRoot, log, step, stop));

    public SyncReport Undo(SyncPlan plan, IReadOnlyList<string> plcs, string backupRoot, Action<string> log, Action<SyncStep> step) =>
        Record(() => _window!.Undo(plan, plcs, backupRoot, log, step));

    // ---- IHmiEngine ---------------------------------------------------------------------------------------------------

    IReadOnlyList<OpenProject> IHmiEngine.FindProjects() => _hmi!.FindProjects();

    public HmiReading Read(string projectPath, string readingsFolder, Action<HmiProgress> progress) =>
        Record(() => _hmi!.Read(projectPath, readingsFolder, progress));

    bool IHmiEngine.HasUnsavedChanges(string projectPath) => Record(() => _hmi!.HasUnsavedChanges(projectPath));

    public HmiCopyReport Copy(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step, Func<bool> stop) =>
        Record(() => _hmi!.Copy(plan, hmis, store, log, step, stop));

    public HmiCopyReport Undo(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step) =>
        Record(() => _hmi!.Undo(plan, hmis, store, log, step));
}
