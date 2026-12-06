#if LEGACY_TIA_V16
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The engine of the HMI part of the window on TIA Portal V16: that version has no WinCC Unified, so there is
/// nothing a program can read or write. Every job refuses with a clear text before anything is done.
/// </summary>
public sealed class TiaHmiEngine : IHmiEngine
{
    private static readonly string Why = "HMI tags cannot be rolled out on TIA Portal " + TiaBuild.Name + ": that version has no WinCC Unified panels that a program can read and write (the HMI tags of Super Tia are for V18 and later). Nothing was changed in the project.";

    public TiaHmiEngine(Action<string>? log = null)
    {
    }

    public IReadOnlyList<OpenProject> FindProjects() => OpenProjectFinder.Find();

    public HmiReading Read(string projectPath, string readingsFolder, Action<HmiProgress> progress) => throw new WindowException(Why);

    public bool HasUnsavedChanges(string projectPath) => throw new WindowException(Why);

    public HmiCopyReport Copy(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step, Func<bool> stop) =>
        throw new WindowRefusedException(Why);

    public HmiCopyReport Undo(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step) =>
        throw new WindowRefusedException(Why);
}
#endif
