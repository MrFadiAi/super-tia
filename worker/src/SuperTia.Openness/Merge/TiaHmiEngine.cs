#if !LEGACY_TIA_V16
// TIA Portal V16 has no WinCC Unified: this file is only compiled for V18 and V21 (see TiaHmiEngine.V16.cs).
using Siemens.Engineering;
using SuperTia.Merge;
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The engine of the HMI part of the window: the real one. Every job connects to the TIA Portal instance that
/// has the project open, does its work and disconnects. Before anything is written, the connections and the tags
/// the copy touches are read again on every panel and must be as they were when they were read; what is not
/// there stops the copy before the first write with a <see cref="WindowRefusedException"/>.
/// What is written to a panel is decided in <see cref="HmiPanelCopy"/>; this class connects, refuses, and reports.
/// </summary>
public sealed class TiaHmiEngine : IHmiEngine
{
    private readonly Action<string>? _log;

    public TiaHmiEngine(Action<string>? log = null) => _log = log;

    /// <summary>The projects TIA Portal has open. Nothing is connected, so TIA Portal asks for nothing.</summary>
    public IReadOnlyList<OpenProject> FindProjects()
    {
        try
        {
            return OpenProjectFinder.Find();
        }
        catch (Exception ex) when (ex is FileNotFoundException || ex is FileLoadException || ex is System.Reflection.ReflectionTypeLoadException)
        {
            throw new WindowException("TIA Portal " + TiaBuild.Name + " was not found on this PC. Super Tia needs TIA Portal " + TiaBuild.Name + " with the Openness option. (" + ex.Message + ")");
        }
        catch (Exception ex)
        {
            throw new WindowException("TIA Portal could not be asked which project is open: " + Describe(ex));
        }
    }

    public HmiReading Read(string projectPath, string readingsFolder, Action<HmiProgress> progress)
    {
        try
        {
            using var session = Attach(projectPath);
            session.NoteSlowConnect(_log);
            var reading = new HmiReading { ProjectPath = session.ProjectPath, ReadUtc = Now(), ToolVersion = Tool.Version };
            var hmis = HmiInventory.Find(session);
            void Tell(HmiProgress p) { try { progress(p); } catch (Exception ex) { Note("the window could not be told of the progress", ex); } }
            for (var i = 0; i < hmis.Count; i++)
            {
                HmiInfo info;
                try { info = HmiReader.Read(hmis[i]); }
                catch (EngineeringException ex)
                {
                    throw new WindowException("Reading stopped at HMI " + hmis[i].DeviceName + ": " + Short(Describe(ex))
                        + " Nothing was changed in the project. Click Read the HMIs again.");
                }
                reading.Hmis.Add(info);
                Tell(new HmiProgress { Hmi = hmis[i].DeviceName, Index = i + 1, Total = hmis.Count });
            }
            reading.IsModified = session.IsModified;
            reading.Save(Path.Combine(readingsFolder, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")));
            return reading;
        }
        catch (TiaSessionException ex)
        {
            throw NotConnected(ex, "Click Read the HMIs again");
        }
    }

    public bool HasUnsavedChanges(string projectPath)
    {
        try
        {
            using var session = Attach(projectPath);
            return session.IsModified;
        }
        catch (TiaSessionException ex)
        {
            throw NotConnected(ex, "Click 'I saved it, check again'");
        }
    }

    public HmiCopyReport Copy(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step, Func<bool> stop)
    {
        var report = new HmiCopyReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, PlansFolder = store.Root };
        try
        {
            using var session = Attach(plan.ProjectPath, log);
            // Everything that can refuse the copy comes before the first write.
            if (!PathUtil.SamePath(session.ProjectPath, plan.ProjectPath))
                throw new WindowRefusedException("The plan belongs to another project than the one that is open in TIA Portal. Nothing was written.");
            if (session.IsModified)
                throw new WindowRefusedException("The project has changes that are not saved in TIA Portal. Save it there (Ctrl+S), then try again."
                    + " Nothing was written.", RefusalReason.UnsavedProject);
            var madeBefore = hmis.Where(h => store.HasJournal(plan.PlanId, h)).ToList();
            if (madeBefore.Count > 0)
                throw new WindowRefusedException("This copy was carried out before (" + string.Join(", ", madeBefore) + "). Nothing is written a second time."
                    + " Undo it if that is not what you want.");
            session.NoteSlowConnect(log);
            var handles = HmiInventory.Find(session, hmis);
            log("");
            log("Reading the connections of the " + HmiFlow.Panels(handles.Count) + " and the tags the copy touches again, to check that nothing changed since the reading ...");
            var stale = new List<(string Hmi, string What)>();
            for (var i = 0; i < handles.Count; i++)
            {
                Tell(step, new HmiStep { Phase = HmiCopyPhase.Checking, Hmi = handles[i].DeviceName, Index = i + 1, Total = handles.Count });
                var target = Target(plan, handles[i].DeviceName);
                var changed = HmiWriter.WhatChangedSince(handles[i], target);
                if (changed == null) continue;
                stale.Add((handles[i].DeviceName, changed));
                log(handles[i].DeviceName + ": " + changed + ".");
            }
            if (stale.Count > 0) throw new WindowRefusedException(HmiRefusal.Stale(stale), RefusalReason.Stale);

            for (var i = 0; i < handles.Count; i++)
            {
                var target = Target(plan, handles[i].DeviceName);
                var name = handles[i].DeviceName;
                var made = target.Operations.Count(o => o.Create);
                var changed = target.Operations.Count(o => !o.Create);
                log("");
                log(name + " (" + (i + 1) + " of " + handles.Count + "): " + made + (made == 1 ? " tag" : " tags") + " to make, "
                    + changed + (changed == 1 ? " tag" : " tags") + " to change");
                try
                {
                    HmiWriter.Apply(handles[i], plan, target, store, log, phase =>
                        Tell(step, new HmiStep { Phase = phase, Hmi = name, Index = i + 1, Total = handles.Count }));
                    log(name + ": " + made + (made == 1 ? " tag" : " tags") + " made, " + changed + (changed == 1 ? " tag" : " tags") + " changed. Every tag is as its source.");
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.Updated, Created = made, Changed = changed });
                    Tell(step, new HmiStep { Phase = HmiCopyPhase.Done, Hmi = name, Index = i + 1, Total = handles.Count, Outcome = HmiPanelState.Updated });
                }
                catch (HmiPanelFailedException ex)
                {
                    // Not completely: something of the copy is still on the panel. Its journal says what, so that the panel can be put back.
                    log(name + (ex.PutBackCompletely ? ": put back as it was. " : ": NOT put back completely. ") + ex.Message);
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.PutBack, Message = ex.Message, PutBackCompletely = ex.PutBackCompletely });
                    Tell(step, new HmiStep { Phase = HmiCopyPhase.Done, Hmi = name, Index = i + 1, Total = handles.Count, Outcome = HmiPanelState.PutBack });
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    // The journal of this panel could not be written before anything was written to it. What is
                    // written must be journalled, so no panel after this one is touched.
                    var why = "its journal could not be written (" + ex.Message + ")";
                    log(name + ": not written, " + why + ". The panels after it are not touched.");
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.Stopped, Message = "not written: " + why });
                    foreach (var left in handles.Skip(i + 1))
                        report.Panels.Add(new HmiPanelResult { Hmi = left.DeviceName, State = HmiPanelState.Stopped, Message = "not touched: the copy stopped because a journal could not be written." });
                    report.StoppedReason = "Stopped before " + name + ": " + why + ". The panels before it are copied.";
                    break;
                }
                // When TIA Portal stops answering while a panel is written or put back, the exception goes out of the loop:
                // the catch below says it, and no panel after it gets a journal.
                bool stopNow;
                try { stopNow = stop(); } catch (Exception) { stopNow = false; }
                if (stopNow && i < handles.Count - 1)
                {
                    foreach (var left in handles.Skip(i + 1))
                    {
                        report.Panels.Add(new HmiPanelResult { Hmi = left.DeviceName, State = HmiPanelState.Stopped, Message = "stopped on request: nothing was written to this panel." });
                        log(left.DeviceName + ": not touched, stopped on request.");
                    }
                    report.StoppedReason = "Stopped after " + name + ", as it was asked.";
                    break;
                }
            }
            return report;
        }
        catch (TiaSessionException ex)
        {
            // The connection failed at the start, so nothing was written.
            throw new WindowRefusedException(NotConnected(ex, "Click Copy again").Message);
        }
        catch (Exception ex) when (HmiPanel.PortalGone(ex))
        {
            // TIA Portal stopped answering while a panel was written or put back. The journals on disk say what was
            // written; "Undo an earlier copy" puts it back.
            var copied = report.Panels.Count(p => p.State == HmiPanelState.Updated);
            throw new WindowException("TIA Portal stopped answering during the copy: " + Short(Describe(ex))
                + (copied > 0
                    ? " The " + HmiFlow.Panels(copied) + " before it " + (copied == 1 ? "is" : "are") + " copied; 'Undo an earlier copy' puts them back from their journals."
                    : " Nothing was written by this copy.")
                + " The project is not saved. Open the project again in TIA Portal, then click Search.");
        }
        catch (Exception ex) when (ex is EngineeringException || ex is ObjectDisposedException || ex is HmiPanelException)
        {
            // Before the first write (reading the connections or the tags of a panel): nothing was written.
            throw new WindowException("TIA Portal failed before anything was written: " + Short(Describe(ex))
                + " Click Copy again. Nothing was changed in the project.");
        }
    }

    public HmiCopyReport Undo(HmiPlan plan, IReadOnlyList<string> hmis, HmiPlanStore store, Action<string> log, Action<HmiStep> step)
    {
        var report = new HmiCopyReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, PlansFolder = store.Root };
        try
        {
            using var session = Attach(plan.ProjectPath, log);
            if (!PathUtil.SamePath(session.ProjectPath, plan.ProjectPath))
                throw new WindowRefusedException("The plan belongs to another project than the one that is open in TIA Portal. Nothing was written.");
            session.NoteSlowConnect(log);
            // One walk over the devices for all panels (a walk per panel re-enumerated the whole device tree).
            // A missing panel still fails per panel, inside the loop, as it did before.
            var byName = HmiInventory.Find(session).ToDictionary(h => h.DeviceName, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < hmis.Count; i++)
            {
                var name = hmis[i];
                HmiJournal journal;
                try { journal = store.LoadJournal(plan.PlanId, name); }
                catch (InvalidDataException ex)
                {
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.Stopped, Message = ex.Message });
                    log(name + ": not undone. " + ex.Message);
                    continue;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    var why = "its journal could not be read (" + ex.Message + ")";
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.Stopped, Message = why });
                    log(name + ": not undone. " + why);
                    continue;
                }
                log("");
                log(name + " (" + (i + 1) + " of " + hmis.Count + "): putting back what was there before the copy ...");
                Tell(step, new HmiStep { Phase = HmiCopyPhase.Undoing, Hmi = name, Index = i + 1, Total = hmis.Count });
                try
                {
                    if (!byName.TryGetValue(name, out var handle))
                        throw new WindowException("This project has no HMI named '" + name + "' any more. Read the HMIs again.");
                    HmiWriter.Undo(handle, Target(plan, name), journal, store, log);
                    log(name + ": put back as it was before the copy.");
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.Undone });
                    Tell(step, new HmiStep { Phase = HmiCopyPhase.Done, Hmi = name, Index = i + 1, Total = hmis.Count, Outcome = HmiPanelState.Undone });
                }
                // A TIA Portal that stopped answering is not caught here: then no panel after it can be undone either.
                catch (Exception ex) when (!HmiPanel.PortalGone(ex) && IsPanelFailure(ex))
                {
                    log(name + ": not undone completely. " + ex.Message);
                    report.Panels.Add(new HmiPanelResult { Hmi = name, State = HmiPanelState.Stopped, Message = ex.Message });
                    Tell(step, new HmiStep { Phase = HmiCopyPhase.Done, Hmi = name, Index = i + 1, Total = hmis.Count });
                }
            }
            return report;
        }
        catch (TiaSessionException ex)
        {
            throw new WindowRefusedException(NotConnected(ex, "Click Undo again").Message);
        }
        catch (Exception ex) when (HmiPanel.PortalGone(ex))
        {
            var undone = report.Panels.Count(p => p.State == HmiPanelState.Undone);
            throw new WindowException("TIA Portal stopped answering during the undo: " + Short(Describe(ex))
                + (undone > 0 ? " The " + HmiFlow.Panels(undone) + " before it " + (undone == 1 ? "is" : "are") + " put back." : "")
                + " The other panels are not touched. Open the project again in TIA Portal, then click Search. The project is not saved.");
        }
    }

    private static bool IsPanelFailure(Exception ex) =>
        ex is HmiPanelFailedException || ex is HmiPanelException || ex is EngineeringException || ex is WindowException
        || ex is IOException || ex is UnauthorizedAccessException || ex is ObjectDisposedException;

    // ---- helpers -------------------------------------------------------------------------------------

    private static HmiPlanTarget Target(HmiPlan plan, string hmi) =>
        plan.Targets.FirstOrDefault(t => string.Equals(t.Hmi, hmi, StringComparison.OrdinalIgnoreCase))
        ?? throw new WindowException("The plan has no panel named '" + hmi + "'.");

    private static void Tell(Action<HmiStep> step, HmiStep value)
    {
        try { step(value); } catch (Exception ex) { Note("the window could not be told of the step", ex); }
    }

    private static TiaSession Attach(string projectPath, Action<string>? log = null) =>
        TiaSession.Attach(projectPath, log == null ? null : line => { try { log(line); } catch (Exception ex) { Note("the window could not be told", ex); } });

    private static WindowException NotConnected(TiaSessionException ex, string again) =>
        ex.Message.StartsWith("No running TIA Portal instance", StringComparison.Ordinal)
            ? new WindowException("This project is not open in TIA Portal any more. Open it in TIA Portal, then click Search again.")
            : new WindowException("TIA Portal did not let Super Tia connect. Nothing was changed. " + again
                + " and answer the question in the TIA Portal window (Yes to all). (" + Short(ex.Message) + ")");

    /// <summary>The reason without the stack and paths TIA Portal puts in it, for between brackets.</summary>
    private static string Short(string message)
    {
        var length = Math.Min(message.Length, 200);
        return message.Substring(0, length) + (length < message.Length ? " ..." : "");
    }

    private static string Describe(Exception ex)
    {
        var text = ex.Message;
        for (var inner = ex.InnerException; inner != null; inner = inner.InnerException)
            if (inner.Message.Length > text.Length) text = inner.Message;
        return text;
    }

    private static string Now() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static void Note(string what, Exception ex)
    {
        try { Console.Error.WriteLine(what + ": " + ex.Message); } catch (Exception) { }
    }
}
#endif
