using System.Text;
using SuperTia.Merge;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Reports;

namespace SuperTia.Openness.Merge;

/// <summary>Turns the diff of a source PLC against its targets into a plan file. Reads TIA Portal; never writes it.</summary>
internal sealed class PlanCommand
{
    private static readonly string[] Flags = { "help", "h", "skip-same" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        commandLine.Require(Flags, "config", "snapshot", "source", "family", "targets", "only", "out");
        var config = context.Config!;
        var snapshot = SnapshotWork.LoadOrTake(commandLine, context);
        context.Print("Snapshot: " + snapshot.Dir);
        context.Print();
        if (snapshot.Entries.Count == 0) throw new UsageException("The snapshot " + snapshot.Dir + " contains no objects.");
        SnapshotWork.CheckFamilies(snapshot, config);

        var query = commandLine.Option("source")
            ?? throw new UsageException("plan needs --source <plc>: the PLC whose objects are rolled out to the others.");
        var familyFilter = commandLine.Option("family") is string f ? config.RequiredFamily(f).Name : null;
        var found = PlcNameResolver.Find(query, snapshot.Plcs, familyFilter);
        if (found.Count != 1) throw new UsageException(PlcTargets.NameMessage("source", query, found));
        var source = found[0];
        var family = config.RequiredFamily(source.Family);
        var targets = PlcTargets.Resolve(commandLine.Option("targets") ?? "all", snapshot, family.Name, source);
        if (targets.Count == 0)
            throw new UsageException("The family '" + family.Name + "' has no other PLC than " + source.Plc + " to roll out to.");

        // Every plan has its file under state\plans, named after its id (the id is also the name of the backup
        // folder); --out is an extra copy.
        var store = new PlanStore(context.StateDir);
        var copy = commandLine.Option("out") is string given ? PlanPath(given) : null;
        // What earlier syncs and rollbacks wrote is known from the backups: their dates must not count as changes, and
        // what an import wrote is copied again so that TIA Portal's compare shows it as identical (--skip-same leaves that out).
        var plan = PlanBuilder.Build(snapshot, source.Plc, targets, family, commandLine.OptionList("only"), snapshot.ProjectPath, store.NewPlanId(),
            new JournalImportHistory(store.BackupsDir), copyAgain: !commandLine.Flag("skip-same"));
        var files = store.Save(plan, copy);

        foreach (var line in PlanReport.ToConsoleLines(plan)) context.Print(line);
        context.Print();
        context.Print("Plan file: " + files.PlanFile + (files.CopyFile.Length > 0 ? "  (copy: " + files.CopyFile + ")" : ""));
        context.Print("Report:    " + files.ReportFile);
        context.Print("Next:      tiamerge sync --plan \"" + files.PlanFile + "\" --yes");
        return plan.HasProblems ? ExitCodes.PlanProblem : ExitCodes.Success;
    }

    private static string PlanPath(string given)
    {
        var full = Path.GetFullPath(given);
        if (full.TrimEnd('\\', '/').Length < full.Length)
            throw new UsageException("--out must be a file name for the plan, for example --out plans\\rollout.json (got '" + given + "').");
        return full;
    }
}
