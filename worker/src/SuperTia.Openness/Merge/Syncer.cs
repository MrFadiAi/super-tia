using SuperTia.Merge;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

/// <summary>
/// Carries out a plan with the TIA Portal instance of the session: refuses what must be refused before the
/// first write, then syncs one target PLC after another. Never saves the project and never downloads.
/// </summary>
public static class Syncer
{
    /// <summary>Name of the folder under the backup folder of a plan that holds the export of the targets made before the first write.</summary>
    public const string PreSyncFolderName = "_presync";

    /// <summary>Name of the folder under the backup folder of a plan that holds the export made before a rollback command writes.</summary>
    public const string RollbackCheckFolderName = "_rollback";

    /// <summary>
    /// Carries out the plan. step (the window) is told what the run is doing; stop is asked after every PLC and
    /// stops the run between two PLCs, never in the middle of one. The command line passes neither.
    /// </summary>
    public static SyncReport Run(TiaSession session, SyncPlan plan, SyncOptions options, string backupRoot, Action<string> log,
        Action<SyncStep>? step = null, Func<bool>? stop = null)
    {
        var report = new SyncReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, BackupRoot = backupRoot };
        // One program at a time writes with this state folder: the window, the command line, a second window.
        using var engineLock = EngineLock.Take(backupRoot);
        try
        {
            // Everything that can refuse the plan comes before the first write (design section 10, step 1).
            RejectWhatCannotRun(session, plan, options);
            var run = new SyncRun(plan, options, backupRoot, log, step);
            run.LoadSources();
            RejectBusyFolders(plan, backupRoot);
            var handles = Inventory.FindPlcSoftware(session);
            CheckStaleness(session, plan, handles, run, report);

            // Everything that could refuse the plan is behind. The blocks are written the way TIA Portal copies: one
            // master copy per block and type, from the PLC with the change (which is still as when the plan was made),
            // removed again when the sync ends. Master copies an interrupted sync left are removed first.
            using var copier = new NativeCopier(session.Project, plan.PlanId, log);
            NativeCopier.RemoveLeftovers(session.Project, log);
            if (!options.AllowChangedSource)
            {
                copier.Prepare(handles.First(h => Same(h.PlcName, plan.SourcePlc)).Software, plan);
                // An object that is only copied again has nothing else that could write it.
                var notCopied = plan.Targets.SelectMany(t => t.Operations).Where(o => o.Same && !copier.Has(o)).Select(o => o.Name).Distinct().ToList();
                if (notCopied.Count > 0)
                    throw new PlanRejectedException("The plan copies " + Count(notCopied.Count, "object") + " again because the target already has "
                        + (notCopied.Count == 1 ? "it" : "them") + " in the same form. That only works the way TIA Portal copies, and TIA Portal made no master copy of: "
                        + Names(notCopied) + ". Nothing was written.");
            }
            run.Copier = copier;

            for (var index = 0; index < plan.Targets.Count; index++)
            {
                var target = plan.Targets[index];
                var handle = handles.First(h => Same(h.PlcName, target.Plc));
                var result = new SyncPlcResult { Plc = target.Plc, BackupDir = BackupJournal.Folder(backupRoot, plan.PlanId, target.Plc) };
                report.Plcs.Add(result);
                log("");
                log(target.Plc + ": " + Count(target.Operations.Count, "operation"));
                run.Begin(target, index + 1, plan.Targets.Count);
                SyncPlc(handle, target, result, run);
                log(target.Plc + ": " + Describe(result));
                run.Step?.Invoke(new SyncStep { Phase = CopyPhase.Done, Plc = target.Plc, Index = index + 1, Total = plan.Targets.Count, Outcome = result.State });
                // A rollback that did not complete, or a lost connection, means that nothing can be trusted any more:
                // the other targets are left alone.
                if (result.State == PlcSyncState.RollbackFailed)
                {
                    report.StoppedReason = "The rollback of " + target.Plc + " did not complete, so the targets after it were not touched. " + result.Message;
                    break;
                }
                if (result.State == PlcSyncState.Stopped)
                {
                    report.StoppedReason = result.Message + " The targets after it were not touched.";
                    break;
                }
                // Stopped on request between two PLCs: the PLCs after it are named as not touched, not as lost.
                if (stop != null && stop() && index < plan.Targets.Count - 1)
                {
                    var left = plan.Targets.Skip(index + 1).Select(t => t.Plc).ToList();
                    report.StoppedReason = "Stopped after " + target.Plc + ", as it was asked. The PLCs after it were not touched: "
                        + string.Join(", ", left) + ".";
                    foreach (var plc in left)
                        report.Plcs.Add(new SyncPlcResult { Plc = plc, State = PlcSyncState.Stopped, Message = "stopped on request: nothing was written to this PLC." });
                    break;
                }
            }
        }
        catch (PlanRejectedException)
        {
            // The command shows the lines of the refusal; nothing was written.
            throw;
        }
        return report;
    }

    /// <summary>
    /// Undoes a sync for PLCs of the plan from their backup journals: re-imports what was replaced, sets tags
    /// and constants back, deletes what the sync created, compiles and verifies. A PLC that changed after the
    /// sync is left alone unless force is set; a PLC the sync never wrote to is skipped.
    /// </summary>
    public static SyncReport Rollback(TiaSession session, SyncPlan plan, IReadOnlyList<string> plcs, bool force, string backupRoot, Action<string> log,
        Action<SyncStep>? step = null)
    {
        var report = new SyncReport { PlanId = plan.PlanId, ProjectPath = plan.ProjectPath, BackupRoot = backupRoot };
        // One program at a time writes with this state folder: the window, the command line, a second window.
        using var engineLock = EngineLock.Take(backupRoot);
        if (!PathUtil.SamePath(session.ProjectPath, plan.ProjectPath))
            throw new PlanRejectedException("The plan belongs to project " + plan.ProjectPath + ", but TIA Portal has " + session.ProjectPath + " open.");
        // A sync that was interrupted may have left its master copies in the project library.
        NativeCopier.RemoveLeftovers(session.Project, log);
        var handles = Inventory.FindPlcSoftware(session);

        // Every PLC is judged on its own: one without a backup is skipped, the others are still rolled back.
        var journals = new List<KeyValuePair<BackupJournal, PlcSoftwareHandle>>();
        foreach (var plc in plcs)
        {
            var folder = BackupJournal.Folder(backupRoot, plan.PlanId, plc);
            var handle = handles.FirstOrDefault(h => Same(h.PlcName, plc));
            if (!File.Exists(BackupJournal.FileIn(folder)))
            {
                report.Plcs.Add(new SyncPlcResult
                {
                    Plc = plc, State = PlcSyncState.Skipped,
                    Message = "no backup of a sync was found in " + folder + "; nothing to roll back."
                });
                continue;
            }
            if (handle == null)
            {
                report.Plcs.Add(new SyncPlcResult { Plc = plc, State = PlcSyncState.Stopped, Message = "the project does not contain this PLC." });
                continue;
            }
            journals.Add(new KeyValuePair<BackupJournal, PlcSoftwareHandle>(BackupJournal.Load(folder), handle));
        }
        if (journals.Count == 0)
        {
            // Nothing can be done for any of the PLCs: that is a refusal, not a success.
            var notFound = report.Plcs.Where(p => p.State == PlcSyncState.Skipped).ToList();
            if (notFound.Count == report.Plcs.Count)
                throw new PlanRejectedException(notFound.Select(p => p.Plc + ": " + p.Message));
            return report;
        }

        log("");
        log("Exporting the " + Count(journals.Count, "PLC") + " again, to check that nothing was built on top of the sync ...");
        var fresh = Snapshotter.Run(session.ProjectPath, Path.Combine(backupRoot, plan.PlanId, RollbackCheckFolderName),
            journals.Select(j => j.Value).ToList(), Checking(step), null, PlanReading(plan)).Snapshot;
        var index = new ExportIndex(fresh);

        for (var number = 0; number < journals.Count; number++)
        {
            var pair = journals[number];
            var journal = pair.Key;
            var result = new SyncPlcResult { Plc = journal.Plc, BackupDir = BackupJournal.Folder(backupRoot, plan.PlanId, journal.Plc) };
            report.Plcs.Add(result);
            log("");
            if (journal.WasRolledBack)
            {
                result.State = PlcSyncState.RolledBack;
                result.Message = "was already rolled back at " + journal.RolledBackUtc + "; nothing was done.";
                log(journal.Plc + ": " + Describe(result));
                continue;
            }
            var writer = new PlcWriter(pair.Value.Software, result.BackupDir, journal, m => { result.Log.Add(m); log("  " + m); });
            try
            {
                if (journal.RollbackInterrupted)
                    log(journal.Plc + ": an earlier rollback of this plan was started at " + journal.RollbackStartedUtc + " and did not finish; it is continued.");
                // Only what an earlier rollback did not deal with yet is checked and then restored.
                var guard = RollbackGuard.Evaluate(SyncedObjectStates(writer, index, journal, plan, result.BackupDir, force));
                if (guard.Changed.Count > 0)
                {
                    result.State = PlcSyncState.Stopped;
                    result.Message = "not rolled back: something changed after the sync (" + string.Join("; ", guard.Changed)
                        + "). Roll back by hand from " + result.BackupDir + ", or force the rollback to overwrite these changes.";
                    log(journal.Plc + ": " + result.Message);
                    continue;
                }
                if (guard.SyncNotInProject)
                {
                    // The project was closed without saving after the sync, or the PLC was put back: there is nothing to undo.
                    journal.RolledBackUtc = UtcNow();
                    journal.RollbackNote = "The sync was no longer in the project: every object was as it was before the sync. Nothing was restored.";
                    journal.Save(result.BackupDir);
                    result.State = PlcSyncState.RolledBack;
                    result.Message = "the sync is no longer in this PLC: it is as it was before the sync"
                        + " (the project was closed without saving, or the PLC was put back). Nothing was restored.";
                    log(journal.Plc + ": " + Describe(result));
                    continue;
                }
                if (guard.NothingApplied)
                {
                    result.State = PlcSyncState.Skipped;
                    result.Message = "the sync did not write to this PLC; nothing to roll back.";
                    log(journal.Plc + ": " + Describe(result));
                    continue;
                }
                log(journal.Plc + ": rolling back " + Count(journal.Entries.Count(e => !e.RollbackDone), "operation"));
                step?.Invoke(new SyncStep { Phase = CopyPhase.RollingBack, Plc = journal.Plc, Index = number + 1, Total = journals.Count });
                // On disk before the first write: a rollback that is interrupted is continued by the next one.
                journal.RollbackStartedUtc = UtcNow();
                journal.Save(result.BackupDir);
                RestoreAndVerify(writer, journal, result, m => log("  " + m));
                journal.RolledBackUtc = UtcNow();
                journal.Save(result.BackupDir);
                result.State = PlcSyncState.RolledBack;
                result.Message = "rolled back with the rollback command.";
            }
            catch (Exception ex) when (CanHandle(ex))
            {
                result.State = PlcSyncState.RollbackFailed;
                result.Message = "the rollback did not complete: " + PlcWriter.Describe(ex)
                    + ". Run the rollback again to continue it, or close the project in TIA Portal without saving; the backups are in " + result.BackupDir + ".";
                report.StoppedReason = "The rollback of " + journal.Plc + " did not complete, so the PLCs after it were not touched. " + result.Message;
            }
            finally { writer.CleanUp(); }
            log(journal.Plc + ": " + Describe(result));
            step?.Invoke(new SyncStep { Phase = CopyPhase.Done, Plc = journal.Plc, Index = number + 1, Total = journals.Count, Outcome = result.State });
            if (result.State == PlcSyncState.RollbackFailed) break;
        }
        return report;
    }

    // ---- preconditions --------------------------------------------------------------------------------

    /// <summary>Everything that can refuse the plan, cheapest first. Nothing here writes to the project.</summary>
    private static void RejectWhatCannotRun(TiaSession session, SyncPlan plan, SyncOptions options)
    {
        if (plan.HasProblems)
            throw new PlanRejectedException("The plan has " + Count(plan.Targets.Sum(t => t.Problems.Count), "problem")
                + "; sync refuses it. Solve them and make a new plan.");
        if (plan.NeedsAcceptance && !options.AcceptOverwriteWarnings)
            throw new PlanRejectedException("The plan has " + Count(plan.Targets.Sum(t => t.Warnings.Count(w => w.NeedsAcceptance)), "warning")
                + " that say a target will lose a version of its own or a newer change. Look at them (the plan shows them)"
                + " and accept them explicitly when the target may lose that version.");
        var again = plan.Targets.SelectMany(t => t.Operations).Where(o => o.Same).ToList();
        if (again.Count > 0 && options.AllowChangedSource)
            // The window shows this line too, and has no option that allows it; the command line names its option.
            throw new PlanRejectedException("The plan copies " + Count(again.Count, "object") + " again because the target already has "
                + (again.Count == 1 ? "it" : "them") + " in the same form (" + Names(again.Select(o => o.Name)) + ")."
                + " That is only possible when the PLC with the change is exactly as when the plan was made.",
                PlanRefusal.ChangedSource);
        // The plan command never writes protected objects; the plan file could have been edited by hand since.
        var protectedHit = plan.Targets.SelectMany(t => t.Operations).FirstOrDefault(o =>
            options.Protected.Any(g => Glob.Matches(g, o.Name) || (o.TargetTable.Length > 0 && Glob.Matches(g, o.TargetTable))));
        if (protectedHit != null)
            throw new PlanRejectedException("The plan writes '" + protectedHit.Name + "', which tiamerge.json protects. A protected object is never written:"
                + " make a new plan with the plan command.");
        if (!PathUtil.SamePath(session.ProjectPath, plan.ProjectPath))
            throw new PlanRejectedException("The plan belongs to project " + plan.ProjectPath + ", but TIA Portal has " + session.ProjectPath + " open.");
        if (session.IsModified && !options.AllowUnsaved)
            // The window shows this line too, and has no option that allows it; the command line names its option.
            throw new PlanRejectedException("The project has unsaved changes. Save it in TIA Portal first, so that closing without saving undoes the whole sync.",
                PlanRefusal.UnsavedProject);
        if (plan.Targets.Count == 0 || plan.Targets.All(t => t.Operations.Count == 0))
            throw new PlanRejectedException("The plan has nothing to do.");
    }

    private static void RejectBusyFolders(SyncPlan plan, string backupRoot)
    {
        // The journal file is what makes the folder a backup: before it exists nothing was written to the PLC.
        var busy = plan.Targets.Where(t => File.Exists(BackupJournal.FileIn(BackupJournal.Folder(backupRoot, plan.PlanId, t.Plc))))
            .Select(t => t.Plc).ToList();
        if (busy.Count == 0) return;
        throw new PlanRejectedException(new[]
        {
            "There is already a backup of plan " + plan.PlanId + " for " + string.Join(", ", busy)
                + ": this plan was run before, completely or partly. Roll this plan back first, or make a new plan."
        });
    }

    /// <summary>
    /// Exports the targets and the source again (read-only) and refuses the plan when one of them is not as when
    /// the plan was made.
    /// </summary>
    private static void CheckStaleness(TiaSession session, SyncPlan plan, List<PlcSoftwareHandle> handles, SyncRun run, SyncReport report)
    {
        var missing = plan.TargetPlcs.Where(name => !handles.Any(h => Same(h.PlcName, name))).ToList();
        if (missing.Count > 0)
            throw new PlanRejectedException("The project does not contain the target PLC " + string.Join(", ", missing) + ".");
        var targets = handles.Where(h => plan.TargetPlcs.Any(name => Same(h.PlcName, name))).ToList();
        foreach (var handle in targets) handle.Family = plan.Family;
        var source = handles.FirstOrDefault(h => Same(h.PlcName, plan.SourcePlc))
            ?? throw new PlanRejectedException("The project does not contain " + plan.SourcePlc + ", the PLC whose changes the plan rolls out.");
        // The sync does not write the source PLC, but its changes are rolled out as they were in the snapshot. It is
        // looked at again when the plan says how it was, so that what was reviewed is what is written.
        var checkSource = plan.SourceFingerprint.Length > 0 && !run.Options.AllowChangedSource;
        var toExport = targets.ToList();
        if (checkSource && !toExport.Contains(source))
        {
            source.Family = plan.Family;
            toExport.Add(source);
        }

        run.Log("Exporting the " + Count(targets.Count, "target") + " again, to check that nothing changed since the plan was made ...");
        var fresh = Snapshotter.Run(session.ProjectPath, Path.Combine(run.BackupRoot, plan.PlanId, PreSyncFolderName), toExport, Checking(run.Step), null, PlanReading(plan)).Snapshot;
        report.PresyncSnapshotDir = fresh.Dir;

        var stale = new List<string>();
        foreach (var target in plan.Targets)
        {
            if (string.Equals(PlcFingerprint.Compute(fresh, target.Plc), target.Fingerprint, StringComparison.Ordinal)) continue;
            stale.Add(target.Plc + " is not as when the plan was made:");
            stale.AddRange(PlanStaleness.ChangedObjects(run.Planned, target.Plc, fresh).Select(line => "    " + line));
        }
        if (checkSource) stale.AddRange(PlanStaleness.SourceChanged(run.Planned, plan, fresh));
        if (stale.Count > 0)
            throw new PlanRejectedException(new[] { "The plan is stale, nothing was written. Make a new plan, so that what you reviewed is what is written." }.Concat(stale),
                PlanRefusal.Stale);
        run.TookFresh(fresh);
    }

    // ---- one target -----------------------------------------------------------------------------------

    private static void SyncPlc(PlcSoftwareHandle handle, PlanTarget target, SyncPlcResult result, SyncRun run)
    {
        run.Report(CopyPhase.Backup);
        var journal = new BackupJournal { PlanId = run.Plan.PlanId, Plc = target.Plc, ProjectPath = run.Plan.ProjectPath, CreatedUtc = UtcNow() };
        var writer = new PlcWriter(handle.Software, result.BackupDir, journal, m => { result.Log.Add(m); run.Log("  " + m); }, run.Copier);
        try
        {
            // 1. Objects of the target that were not compiled are compiled first. Their errors are not the change's,
            //    and a DB that changes with the plan must be exportable for its backup.
            CompileOutcome? before = null;
            var notCompiled = run.Fresh.EntriesOf(target.Plc).Count(e => e.Status == ExportStatus.Inconsistent);
            if (run.Options.Compile && notCompiled > 0)
            {
                run.Log("  " + Count(notCompiled, "object") + " of the target " + (notCompiled == 1 ? "was" : "were") + " not compiled: compiling before the change to know its errors");
                before = writer.Compile();
                result.ErrorsBefore = before.Errors;
                journal.ErrorsBeforeSync = before.Errors;
                journal.ErrorsBeforeSyncLines = before.ErrorLines;
            }

            // 2. Backup of everything that is replaced, and of the DBs that change with it, on disk before the first write.
            try
            {
                foreach (var op in target.Operations) writer.Backup(op);
                BackupDependents(writer, target, run);
                writer.SaveJournal();
            }
            catch (Exception ex) when (CanHandle(ex))
            {
                if (!Connected(handle)) throw new LostConnectionException(ex);
                result.State = PlcSyncState.Failed;
                result.Message = Sentence("nothing was written to " + target.Plc + ": the backup failed (" + PlcWriter.Describe(ex) + ")");
                return;
            }

            try
            {
                SyncCore(target, result, run, journal, writer, before);
            }
            catch (Exception ex) when (CanHandle(ex))
            {
                Fail(handle, target, result, run, journal, writer, PlcWriter.Describe(ex));
            }
        }
        catch (LostConnectionException ex)
        {
            // Nothing can be done about this PLC any more. The project is not saved, so closing it without saving undoes everything.
            result.State = PlcSyncState.Stopped;
            result.Message = "the connection to TIA Portal was lost while working on " + target.Plc + ": " + PlcWriter.Describe(ex.InnerException!)
                + ". " + (run.Written
                    ? "Changes were made to this PLC and are not undone: a rollback of this PLC restores them from " + result.BackupDir
                        + ", or close the project in TIA Portal without saving."
                    : "Nothing was written to this PLC.")
                + " The targets after it were not touched.";
        }
        finally
        {
            writer.CleanUp();
        }
    }

    /// <summary>
    /// DBs that change with the plan although it does not name them: every DB that uses a replaced PLC data
    /// type, and every instance DB of a replaced FB. The sync does not write them; they are only backed up,
    /// so that the rollback brings back their start values.
    /// </summary>
    private static void BackupDependents(PlcWriter writer, PlanTarget target, SyncRun run)
    {
        var planned = new HashSet<string>(target.Operations.Select(o => o.Name), StringComparer.OrdinalIgnoreCase);
        var dependents = new List<KeyValuePair<string, string>>();
        var unknown = false;
        foreach (var op in target.Operations)
        {
            // A created object replaces nothing, and one that is only copied again replaces it with the same form.
            if (op.Create || op.Same) continue;
            if (op.Kind == PlanOperationKind.ImportType)
            {
                dependents.AddRange(Dependents.DbsUsingType(run.Index, target.Plc, op.Name).Select(db => new KeyValuePair<string, string>(op.Name, db.Name)));
                unknown |= run.Fresh.EntriesOf(target.Plc).Any(e => IsDb(e) && !e.IsExported);
            }
            else if (op.Kind == PlanOperationKind.ImportBlock && op.BlockType == "FB")
            {
                dependents.AddRange(Dependents.InstanceDbsOf(run.Index, target.Plc, op.Name).Select(db => new KeyValuePair<string, string>(op.Name, db.Name)));
                unknown |= run.Fresh.EntriesOf(target.Plc).Any(e => IsDb(e) && !e.IsExported);
            }
        }
        if (unknown)
            throw new SyncOperationException("the plan replaces a PLC data type or an FB, and the target has a DB that could not be exported. "
                + "It cannot be known whether that DB changes with it, so it cannot be backed up. Compile the target PLC in TIA Portal and make a new plan.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in dependents)
        {
            if (planned.Contains(pair.Value) || !seen.Add(pair.Value)) continue;
            writer.BackupDependent(pair.Value, pair.Key);
        }
    }

    private static bool IsDb(ManifestEntry entry) =>
        entry.Kind == ObjectKind.Block && (entry.BlockType == "GlobalDB" || entry.BlockType == "InstanceDB");

    private static void SyncCore(PlanTarget target, SyncPlcResult result, SyncRun run, BackupJournal journal, PlcWriter writer, CompileOutcome? before)
    {
        // 3. The operations, in the order of the plan.
        run.Report(CopyPhase.Import);
        foreach (var op in target.Operations)
        {
            run.Written = true;
            writer.Apply(op, run.SourceFile(op), run.SourceTag(op), run.SourceConstant(op));
            result.Done.Add(OpText(op));
        }

        // 4. Compile, 5. verify. Both throw when the change did not land well.
        run.Report(CopyPhase.Compile);
        var after = writer.CompileIfNeeded(run.Options.Compile);
        if (after != null)
        {
            run.Report(CopyPhase.Verify);
            Verify(writer, target, result, run, before, after);
        }

        journal.SyncedUtc = UtcNow();
        writer.RecordHashesAfter(target.Operations);
        journal.Save(result.BackupDir);
        result.State = PlcSyncState.Succeeded;
    }

    /// <summary>A change was made to the PLC and something went wrong: roll the PLC back, or say why not.</summary>
    private static void Fail(PlcSoftwareHandle handle, PlanTarget target, SyncPlcResult result, SyncRun run, BackupJournal journal, PlcWriter writer, string reason)
    {
        if (!Connected(handle)) throw new LostConnectionException(new Exception(reason));
        if (!run.Written)
        {
            result.State = PlcSyncState.Failed;
            result.Message = Sentence("nothing was written to " + target.Plc + ": " + reason);
            return;
        }
        if (!run.Options.RollbackPlcOnCompileError)
        {
            result.State = PlcSyncState.Failed;
            result.Message = Sentence(reason) + " Automatic rollback is off (sync.rollbackPlcOnCompileError in tiamerge.json): the change stays on this PLC, its backup is in "
                + result.BackupDir + ". A rollback of this PLC removes the change.";
            return;
        }
        run.Log("  rolling back " + target.Plc + ", because " + reason);
        run.Report(CopyPhase.RollingBack);
        try
        {
            // On disk before the first write of the rollback: when it is interrupted, 'tiamerge rollback' continues it.
            journal.RollbackStartedUtc = UtcNow();
            journal.Save(result.BackupDir);
            RestoreAndVerify(writer, journal, result, m => run.Log("  " + m));
            journal.RolledBackUtc = UtcNow();
            journal.Save(result.BackupDir);
            result.State = PlcSyncState.RolledBack;
            result.Message = Sentence("the change was undone, because " + reason);
        }
        catch (Exception rollbackEx) when (CanHandle(rollbackEx))
        {
            result.State = PlcSyncState.RollbackFailed;
            result.Message = "the change was made and could not be undone (" + reason.TrimEnd('.', ' ') + "): " + PlcWriter.Describe(rollbackEx)
                + ". Run the rollback of this PLC again to continue it, or close the project in TIA Portal without saving;"
                + " the backups are in " + result.BackupDir + ".";
        }
    }

    private static void Verify(PlcWriter writer, PlanTarget target, SyncPlcResult result, SyncRun run, CompileOutcome? before, CompileOutcome after)
    {
        result.ErrorsAfter = after.Errors;
        result.Warnings = after.Warnings;
        // Errors the target already had (objects that were not compiled) are not the change's.
        result.NewErrors = ErrorComparison.NewErrors(after.Errors, after.ErrorLines, before?.Errors ?? 0, before?.ErrorLines ?? new List<string>());

        var differences = new List<string>();
        var instanceDbs = new List<string>();
        foreach (var op in target.Operations)
        {
            if (op.Kind == PlanOperationKind.ImportType || op.Kind == PlanOperationKind.ImportBlock)
            {
                var current = writer.CurrentHash(op.Kind, op.Name, run.SourceFile(op));
                if (current.Length == 0) differences.Add(op.Name + " could not be exported after the sync (it is not compiled)");
                else if (!string.Equals(current, run.SourceContent(op), StringComparison.Ordinal)) differences.Add(op.Name + " is not as its source");
            }
            else
            {
                differences.AddRange(writer.TagDifferences(op, run.SourceTag(op), run.SourceConstant(op)));
            }
            // Instance DBs of a replaced FB are updated by the compile; that is reported, not repaired.
            if (op.Kind == PlanOperationKind.ImportBlock && op.BlockType == "FB" && !op.Create)
                instanceDbs.AddRange(writer.InstanceDbsUpdatedBy(op.Name));
        }
        result.InstanceDbsUpdated = instanceDbs;
        result.Differences = differences;

        if (result.NewErrors.Count > 0)
            throw new SyncOperationException("the change does not compile on this PLC (" + Count(result.NewErrors.Count, "compile error") + ")"
                + (result.NewErrors.Any(e => e != "(an error without a text)") ? ": " + string.Join("; ", result.NewErrors.Where(e => e != "(an error without a text)").Take(3)) : ""));
        if (differences.Count > 0)
            throw new SyncOperationException("after the sync " + Count(differences.Count, "object") + " " + (differences.Count == 1 ? "is" : "are")
                + " not as " + (differences.Count == 1 ? "its" : "their") + " source: " + string.Join("; ", differences.Take(5)));
        result.Verified = true;
    }

    /// <summary>
    /// Restores the PLC from its journal, compiles, and checks that every restored object is as its backup and
    /// that the PLC has no compile errors it did not have before the sync. Used by the automatic rollback of a
    /// sync and by the rollback command.
    /// </summary>
    private static void RestoreAndVerify(PlcWriter writer, BackupJournal journal, SyncPlcResult result, Action<string> log)
    {
        writer.Restore();
        var after = writer.CompileIfNeeded(true)!;
        var differences = new List<string>();
        foreach (var entry in journal.Entries.Where(e => !e.Created && e.IsFile))
        {
            var backup = Path.Combine(result.BackupDir, entry.File.Replace('/', Path.DirectorySeparatorChar));
            var current = writer.CurrentHash(entry.Kind, entry.Name, backup);
            // Kept for the plan that is made after the rollback: the object's date is the time of the rollback now, which is not a change.
            entry.HashRestored = current;
            if (current.Length == 0 || !string.Equals(current, ExportCanonical.Hash(backup), StringComparison.Ordinal)) differences.Add(entry.Name);
        }
        foreach (var entry in journal.Entries.Where(e => !e.Created && e.Kind == PlanOperationKind.UpsertTag))
            differences.AddRange(writer.TagDifferences(entry));
        foreach (var entry in journal.Entries.Where(e => !e.Created && e.Kind == PlanOperationKind.UpsertConstant))
            differences.AddRange(writer.TagDifferences(entry));

        var newErrors = ErrorComparison.NewErrors(after.Errors, after.ErrorLines, journal.ErrorsBeforeSync, journal.ErrorsBeforeSyncLines);
        if (newErrors.Count > 0)
            throw new SyncOperationException("after the rollback the PLC has " + Count(newErrors.Count, "compile error") + " it did not have before the sync"
                + (newErrors.Any(e => e != "(an error without a text)") ? ": " + string.Join("; ", newErrors.Where(e => e != "(an error without a text)").Take(3)) : ""));
        if (differences.Count > 0)
            throw new SyncOperationException("after the rollback " + Count(differences.Count, "object") + " " + (differences.Count == 1 ? "is" : "are")
                + " not as before the sync: " + string.Join(", ", differences.Take(8)));
        log("rollback verified: " + Count(journal.Entries.Count, "object") + " as before the sync, "
            + (journal.ErrorsBeforeSync > 0 ? Count(journal.ErrorsBeforeSync, "compile error") + " that the PLC already had" : "no compile errors"));
    }

    /// <summary>
    /// How every object the sync wrote to looks now (see RollbackGuard). Objects the sync replaced or changed
    /// must still have the version it gave them; what it created must not be used by anything else since; and
    /// an operation the sync did not reach is not checked, because the sync cannot have changed it. With force
    /// nothing is looked at.
    /// </summary>
    private static List<KeyValuePair<string, SyncedObjectState>> SyncedObjectStates(PlcWriter writer, ExportIndex index, BackupJournal journal,
        SyncPlan plan, string backupDir, bool force)
    {
        var states = new List<KeyValuePair<string, SyncedObjectState>>();
        if (force) return states;
        foreach (var entry in journal.Entries.Where(e => e.Applied && !e.RollbackDone))
        {
            if (entry.Created)
            {
                if (!writer.Exists(entry.Kind, entry.Name))
                {
                    states.Add(new KeyValuePair<string, SyncedObjectState>(entry.Name, SyncedObjectState.AsBeforeTheSync));
                    continue;
                }
                // Objects the same sync replaced are restored first, so their references to the created object go away.
                var users = Dependents.UsersOf(index, journal.Plc, entry.Name, entry.Kind == PlanOperationKind.ImportBlock && entry.BlockType == "FB")
                    .Where(u => !journal.Entries.Any(e => Same(e.Name, u))).ToList();
                states.Add(new KeyValuePair<string, SyncedObjectState>(entry.Name, users.Count > 0 ? SyncedObjectState.ChangedSince : SyncedObjectState.AsTheSyncLeftIt));
            }
            else if (entry.IsFile)
            {
                var backup = Path.Combine(backupDir, entry.File.Replace('/', Path.DirectorySeparatorChar));
                var before = entry.File.Length > 0 && File.Exists(backup) ? ExportCanonical.Hash(backup) : "";
                // The export the sync gave the PLC (the source of the copy) lies in the reading the plan was made from.
                var operation = plan.Targets.FirstOrDefault(t => Same(t.Plc, journal.Plc))?.Operations
                    .FirstOrDefault(o => Same(o.Name, entry.Name) && o.SourceHash.Length > 0);
                var after = operation == null ? "" : Path.Combine(plan.SnapshotDir, "objects", operation.SourceHash + ".xml");
                states.Add(new KeyValuePair<string, SyncedObjectState>(entry.Name,
                    RollbackGuard.StateOf(writer.CurrentHash(entry.Kind, entry.Name, backup, after), entry.HashAfter, before)));
            }
            else
            {
                // The values after the sync are recorded once the sync wrote them (a data type is always set then).
                var leftRecorded = entry.DataTypeAfter.Length > 0;
                var state = leftRecorded && writer.SameAsLeft(entry) ? SyncedObjectState.AsTheSyncLeftIt
                    : writer.SameAsBefore(entry) ? SyncedObjectState.AsBeforeTheSync
                    : leftRecorded ? SyncedObjectState.ChangedSince : SyncedObjectState.Unknown;
                states.Add(new KeyValuePair<string, SyncedObjectState>(entry.Name, state));
            }
        }
        return states;
    }

    // ---- helpers --------------------------------------------------------------------------------------

    /// <summary>Thrown inside SyncPlc when TIA Portal stopped answering; it means the PLC cannot be rolled back.</summary>
    private sealed class LostConnectionException : Exception
    {
        public LostConnectionException(Exception inner) : base(inner.Message, inner) { }
    }

    private static bool Connected(PlcSoftwareHandle handle)
    {
        try { _ = handle.Software.Name; return true; }
        catch (Exception ex) when (CanHandle(ex)) { return false; }
    }

    private static bool CanHandle(Exception ex) =>
        !(ex is OutOfMemoryException || ex is StackOverflowException || ex is System.Threading.ThreadAbortException);

    private static bool Same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    internal static string UtcNow() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    internal static string Count(int count, string thing) => count + " " + thing + (count == 1 ? "" : "s");

    /// <summary>The text as one sentence: it ends with a full stop, and never with two.</summary>
    private static string Sentence(string text) => text.TrimEnd('.', ' ') + ".";

    /// <summary>"replace FC_TEST", "create STOP", "update MAX_HOOGTE".</summary>
    public static string OpText(PlanOperation op) =>
        (op.Same ? "copy again " : op.Create ? "create "
            : op.Kind == PlanOperationKind.UpsertTag || op.Kind == PlanOperationKind.UpsertConstant ? "update " : "replace ") + op.Name;

    /// <summary>"FC_A and FC_B", or the first five and "...".</summary>
    private static string Names(IEnumerable<string> names)
    {
        var all = names.ToList();
        return string.Join(", ", all.Take(5)) + (all.Count > 5 ? ", ..." : "");
    }

    public static string Describe(SyncPlcResult result)
    {
        switch (result.State)
        {
            case PlcSyncState.Succeeded:
                return "synced: " + Count(result.Done.Count, "operation") + ", " + Count(result.ErrorsAfter, "compile error") + ", " + Count(result.Warnings, "warning")
                    + (result.Verified ? ", every object verified against its source" : ", not verified (compile is switched off)");
            case PlcSyncState.RolledBack: return "rolled back: " + result.Message;
            case PlcSyncState.RollbackFailed: return "ROLLBACK FAILED: " + result.Message;
            case PlcSyncState.Stopped: return "stopped: " + result.Message;
            case PlcSyncState.Skipped: return "skipped: " + result.Message;
            default: return "failed: " + result.Message;
        }
    }

    /// <summary>The progress of an export that is made to check something, as steps: which PLC of how many, how many objects.</summary>
    /// <summary>
    /// The reading the plan was made from. A block that TIA Portal exports without its "AutoNumber" and
    /// "MemoryLayout" lines is completed with it in the checks of the sync, exactly as that reading completed it,
    /// so that the checks judge like the plan does. A reading that cannot be loaded proves nothing.
    /// </summary>
    private static IEnumerable<Snapshot> PlanReading(SyncPlan plan)
    {
        try { return new[] { Snapshot.Load(plan.SnapshotDir) }; }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is System.Text.Json.JsonException)
        {
            return Array.Empty<Snapshot>();
        }
    }

    private static Action<SnapshotProgress>? Checking(Action<SyncStep>? step) => step == null ? null : p =>
        step(new SyncStep { Phase = CopyPhase.Checking, Plc = p.Plc, Index = p.PlcIndex, Total = p.Plcs, Done = p.Done, Objects = p.Total });

    /// <summary>What the whole run shares: the plan, its options, the files and values that are imported.</summary>
    private sealed class SyncRun
    {
        private readonly Dictionary<string, string> _sourceContent = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TagSet> _sourceTables = new(StringComparer.OrdinalIgnoreCase);

        public SyncRun(SyncPlan plan, SyncOptions options, string backupRoot, Action<string> log, Action<SyncStep>? step)
        {
            Plan = plan;
            Options = options;
            BackupRoot = backupRoot;
            Log = log;
            Step = step;
        }

        public SyncPlan Plan { get; }
        public SyncOptions Options { get; }
        public string BackupRoot { get; }
        public Action<string> Log { get; }

        /// <summary>Tells the window what the run is doing; null for the command line.</summary>
        public Action<SyncStep>? Step { get; }

        /// <summary>The master copies of the blocks and types of the plan; null when nothing may be copied from them.</summary>
        public NativeCopier? Copier { get; set; }

        private string StepPlc { get; set; } = "";

        private int StepIndex { get; set; }

        private int StepTotal { get; set; }

        /// <summary>The run starts on this PLC, the nth of all.</summary>
        public void Begin(PlanTarget target, int index, int total)
        {
            Written = false;
            StepPlc = target.Plc;
            StepIndex = index;
            StepTotal = total;
        }

        /// <summary>Tells what the run is doing on the current PLC.</summary>
        public void Report(CopyPhase phase) =>
            Step?.Invoke(new SyncStep { Phase = phase, Plc = StepPlc, Index = StepIndex, Total = StepTotal });

        /// <summary>The snapshot the plan was made from.</summary>
        public Snapshot Planned { get; private set; } = null!;

        /// <summary>The export of the targets taken before the first write of this run.</summary>
        public Snapshot Fresh { get; private set; } = null!;

        /// <summary>Reads the exports of <see cref="Fresh"/> once: which DB uses which data type, which block refers to what.</summary>
        public ExportIndex Index { get; private set; } = null!;

        /// <summary>Remembers the export of the targets that was taken before the first write.</summary>
        public void TookFresh(Snapshot fresh)
        {
            Fresh = fresh;
            Index = new ExportIndex(fresh);
        }

        /// <summary>True after the first write to the PLC that is being processed.</summary>
        public bool Written { get; set; }

        /// <summary>
        /// Checks that every file the plan imports is the file that was reviewed (the plan names it by hash), and
        /// computes the logical hash the imported blocks must have afterwards.
        /// </summary>
        public void LoadSources()
        {
            Planned = Snapshot.Load(Plan.SnapshotDir);
            var problems = new List<string>();
            foreach (var hash in Plan.Targets.SelectMany(t => t.Operations).Select(o => o.SourceHash).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var path = Path.Combine(Plan.SnapshotDir, "objects", hash + ".xml");
                string actual;
                try { actual = Hashing.Sha256Hex(File.ReadAllBytes(path)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
                {
                    problems.Add("The snapshot file of a source object is missing: " + path);
                    continue;
                }
                if (!string.Equals(actual, hash, StringComparison.Ordinal))
                {
                    problems.Add("The snapshot file " + path + " is not the file the plan was made from.");
                    continue;
                }
            }
            if (problems.Count > 0)
                throw new PlanRejectedException(problems.Concat(new[] { "Take a new snapshot and make a new plan." }));
        }

        public string SourceFile(PlanOperation op) => Path.Combine(Plan.SnapshotDir, "objects", op.SourceHash + ".xml");

        /// <summary>The logical hash the object must have in the target after the sync.</summary>
        public string SourceContent(PlanOperation op)
        {
            if (!_sourceContent.TryGetValue(op.SourceHash, out var content)) _sourceContent[op.SourceHash] = content = ExportCanonical.Hash(SourceFile(op));
            return content;
        }

        /// <summary>
        /// The values of a tag come from the table file the plan names, not from the snapshot's manifest: that
        /// could have been changed after the plan was made.
        /// </summary>
        public TagDef? SourceTag(PlanOperation op) => SourceTable(op).Tags.TryGetValue(op.Name, out var tag) ? tag : null;

        public ConstantDef? SourceConstant(PlanOperation op) => SourceTable(op).Constants.TryGetValue(op.Name, out var constant) ? constant : null;

        private TagSet SourceTable(PlanOperation op)
        {
            var path = SourceFile(op);
            if (!_sourceTables.TryGetValue(path, out var set))
            {
                var name = op.SourceGroupPath;
                var slash = name.LastIndexOf('/');
                if (slash >= 0) name = name.Substring(slash + 1);
                set = TagSet.Read(new[] { new TableSource { Name = name, Path = path } });
                _sourceTables[path] = set;
            }
            return set;
        }
    }
}
