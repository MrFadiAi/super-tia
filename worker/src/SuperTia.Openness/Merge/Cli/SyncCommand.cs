using System.Text;
using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Openness.Merge;

/// <summary>Carries out a plan file. Without --yes it only shows the plan.</summary>
internal sealed class SyncCommand
{
    private static readonly string[] Flags =
        { "help", "h", "yes", "accept-overwrite-warnings", "allow-unsaved", "no-compile", "allow-changed-source" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        commandLine.Require(Flags, "config", "plan");
        var config = context.Config!;
        var store = new PlanStore(context.StateDir);
        var plan = PlanCommands.ReadPlan(commandLine, context, store, allowId: false);
        PlanCommands.CheckProject(config, plan);

        if (plan.HasProblems)
        {
            foreach (var line in PlanReport.ToConsoleLines(plan)) context.Print(line);
            context.Log("The plan has problems; nothing was written. Solve them and make a new plan.");
            return ExitCodes.PlanProblem;
        }
        if (!commandLine.Flag("yes"))
        {
            foreach (var line in PlanReport.ToConsoleLines(plan)) context.Print(line);
            context.Print();
            context.Print(plan.NeedsAcceptance && !commandLine.Flag("accept-overwrite-warnings")
                ? "Nothing was written. This plan needs --accept-overwrite-warnings besides --yes: look at the warnings marked [needs your acceptance] above."
                : "Nothing was written. Pass --yes to carry out the plan.");
            return ExitCodes.Success;
        }

        var options = new SyncOptions
        {
            Compile = config.Sync.Compile && !commandLine.Flag("no-compile"),
            RollbackPlcOnCompileError = config.Sync.RollbackPlcOnCompileError,
            AllowUnsaved = commandLine.Flag("allow-unsaved"),
            AcceptOverwriteWarnings = commandLine.Flag("accept-overwrite-warnings"),
            AllowChangedSource = commandLine.Flag("allow-changed-source"),
            // Checked again here, although the plan command never writes protected objects: the plan file could have been edited since.
            Protected = config.GetFamily(plan.Family)?.Protected ?? new List<string>()
        };
        SyncReport report;
        try
        {
            using var session = TiaSession.Attach(plan.ProjectPath, context.Log);
            try
            {
                report = Syncer.Run(session, plan, options, store.BackupsDir, context.Log);
            }
            catch (PlanRejectedException ex)
            {
                // The refusals name no options, because the window shows them too; here the options belong to them.
                throw new PlanRejectedException(ex.Lines.Concat(OptionHints(plan, options, session.IsModified)));
            }
        }
        catch (InvalidDataException ex)
        {
            // The snapshot the plan imports from is not readable any more: nothing was written.
            throw new UsageException("The snapshot the plan was made from cannot be read: " + ex.Message);
        }
        PlanCommands.Print(report, "Super Tia sync of plan " + plan.PlanId, context, store, rollback: false);
        return report.AllSucceeded ? ExitCodes.Success : ExitCodes.Failed;
    }

    /// <summary>The options that belong to a refusal, in so far as they were not given.</summary>
    private static IEnumerable<string> OptionHints(SyncPlan plan, SyncOptions options, bool projectModified)
    {
        if (plan.NeedsAcceptance && !options.AcceptOverwriteWarnings)
            yield return "On the command line that is: --accept-overwrite-warnings.";
        if (projectModified && !options.AllowUnsaved)
            yield return "On the command line that is: --allow-unsaved.";
        if (options.AllowChangedSource && plan.Targets.SelectMany(t => t.Operations).Any(o => o.Same))
            yield return "On the command line: leave out --allow-changed-source, or make the plan again with --skip-same.";
    }
}

/// <summary>Restores PLCs from the backups of a sync. Without --yes it only shows what would be restored.</summary>
internal sealed class RollbackCommand
{
    private static readonly string[] Flags = { "help", "h", "yes", "force", "all" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        commandLine.Require(Flags, "config", "plan", "plc");
        var config = context.Config!;
        var store = new PlanStore(context.StateDir);
        var plan = PlanCommands.ReadPlan(commandLine, context, store, allowId: true);
        PlanCommands.CheckProject(config, plan);

        var plcs = Plcs(commandLine, plan);
        var force = commandLine.Flag("force");
        if (!commandLine.Flag("yes"))
        {
            context.Print("Rollback of plan " + plan.PlanId + " (" + plan.SourcePlc + " -> " + string.Join(", ", plan.TargetPlcs) + ")");
            var record = store.ListSyncs().FirstOrDefault(s => string.Equals(s.PlanId, plan.PlanId, StringComparison.OrdinalIgnoreCase));
            foreach (var plc in plcs)
            {
                var journal = record?.Plc(plc);
                if (journal == null) context.Print("  " + plc.PadRight(24) + "no backup of a sync: nothing to roll back");
                else context.Print("  " + plc.PadRight(24) + PlanCommands.Summary(journal));
            }
            context.Print();
            context.Print("Nothing was written. Pass --yes to roll back.");
            return ExitCodes.Success;
        }

        SyncReport report;
        try
        {
            using var session = TiaSession.Attach(plan.ProjectPath, context.Log);
            report = Syncer.Rollback(session, plan, plcs, force, store.BackupsDir, context.Log);
        }
        catch (InvalidDataException ex)
        {
            throw new UsageException("A backup journal of plan " + plan.PlanId + " cannot be read: " + ex.Message);
        }
        PlanCommands.Print(report, "Super Tia rollback of plan " + plan.PlanId, context, store, rollback: true);
        // Every PLC is as it should be: restored, or it was rolled back before, or the sync never wrote to it.
        // A PLC that was left alone because it changed after the sync is not.
        return report.NothingLeftToFix ? ExitCodes.Success : ExitCodes.Failed;
    }

    /// <summary>--plc with PLC names or cell codes of the plan's targets, or --all for every target of the plan.</summary>
    private static List<string> Plcs(CommandLine commandLine, SyncPlan plan)
    {
        if (commandLine.Flag("all")) return plan.TargetPlcs.ToList();
        var queries = commandLine.OptionList("plc");
        if (queries.Count == 0) throw new UsageException("rollback needs --plc <plc>[,<plc>...] or --all.");
        var targets = plan.Targets.Select(t => new PlcInfo { Plc = t.Plc, Device = t.Device, Family = plan.Family }).ToList();
        var result = new List<string>();
        foreach (var query in queries)
        {
            var found = PlcNameResolver.Find(query, targets, plan.Family);
            if (found.Count != 1)
                throw new UsageException(found.Count == 0
                    ? "'" + query + "' is not a target of plan " + plan.PlanId + ". Targets: " + string.Join(", ", plan.TargetPlcs) + "."
                    : PlcTargets.NameMessage("PLC", query, found));
            if (!result.Contains(found[0].Plc, StringComparer.OrdinalIgnoreCase)) result.Add(found[0].Plc);
        }
        return result;
    }
}

/// <summary>What the sync and rollback commands share.</summary>
internal static class PlanCommands
{
    /// <summary>
    /// Reads the plan file. --plan is a file for sync; for rollback it may also be the id of a plan, which is
    /// the file state\plans\&lt;id&gt;.json.
    /// </summary>
    public static SyncPlan ReadPlan(CommandLine commandLine, RunContext context, PlanStore store, bool allowId)
    {
        var given = commandLine.Option("plan") ?? throw new UsageException(allowId
            ? "rollback needs --plan <id or file>: the id the plan command printed, or the plan file."
            : "sync needs --plan <file>: the file the plan command wrote.");
        try
        {
            return store.LoadPlan(given);
        }
        catch (FileNotFoundException)
        {
            throw new UsageException("No plan file found for --plan '" + given + "'. Expected: " + ExpectedPath(context, store, given));
        }
        catch (InvalidDataException ex)
        {
            throw new UsageException("The plan file cannot be used: " + ex.Message);
        }
    }

    private static string ExpectedPath(RunContext context, PlanStore store, string given) =>
        System.Text.RegularExpressions.Regex.IsMatch(given, @"^\d{8}-\d{6}(-\d+)?$") ? store.PlanFilePath(given) : Path.GetFullPath(given);

    /// <summary>
    /// The plan says which project it belongs to. Doing it in another project than tiamerge.json is for would
    /// be a surprise, so that is refused: pass the configuration of that project.
    /// </summary>
    public static void CheckProject(TiaMergeConfig config, SyncPlan plan)
    {
        if (!PathUtil.SamePath(config.ProjectPath, plan.ProjectPath))
            throw new UsageException("The plan belongs to project " + plan.ProjectPath + ", but tiamerge.json is for " + config.ProjectPath
                + ". Pass --config with the configuration of the plan's project.");
    }

    public static void Print(SyncReport report, string title, RunContext context, PlanStore store, bool rollback)
    {
        foreach (var line in SyncReportText.ToConsoleLines(report, title)) context.Print(line);
        var file = store.SaveReport(report, rollback);
        context.Print();
        context.Print("Report:    " + file);
        context.Print("Backups:   " + Path.Combine(store.BackupsDir, report.PlanId));
    }

    /// <summary>One line about what a backup journal holds, for the preview of a rollback.</summary>
    public static string Summary(SyncRecordPlc plc)
    {
        if (!plc.CanRollback) return "already rolled back at " + plc.RolledBackUtc;
        var state = plc.SyncedUtc.Length > 0 ? "synced at " + plc.SyncedUtc : "sync interrupted";
        if (plc.RollbackInterrupted) state += "; a rollback started at " + plc.RollbackStartedUtc + " and did not finish (it will be continued)";
        return state + "; " + Count(plc.Operations, "operation") + "; backup from " + plc.BackupDir;
    }

    private static string Count(int count, string thing) => count + " " + thing + (count == 1 ? "" : "s");
}
