using SuperTia.Merge;
using SuperTia.Merge.Model;

namespace SuperTia.Openness.Merge;

internal sealed class SnapshotCommand
{
    private static readonly string[] Flags = { "help", "h", "full" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        commandLine.Require(Flags, "config", "family", "plc", "out");
        var result = SnapshotWork.Take(commandLine, context, commandLine.Option("out"), full: commandLine.Flag("full"));
        var snapshot = result.Snapshot;

        context.Print("Snapshot: " + snapshot.Dir);
        context.Print("Project:  " + snapshot.ProjectPath);
        context.Print("Duration: " + result.Duration.ToString(@"mm\:ss"));
        if (result.Reused > 0)
            context.Print("          " + result.Reused + " of " + snapshot.Entries.Count + " objects were the same as in the earlier reading and were not exported again");
        if (result.Completed > 0)
            context.Print("          " + result.Completed + " block(s) came without their AutoNumber and MemoryLayout lines; completed with the same block elsewhere");
        context.Print();
        context.Print("Family           PLCs    objects    exported   not exported");
        foreach (var family in snapshot.Families)
        {
            var entries = snapshot.Entries.Where(e => e.Family == family).ToList();
            context.Print(family.PadRight(17) + entries.Select(e => e.Plc).Distinct().Count().ToString().PadLeft(5)
                + entries.Count.ToString().PadLeft(11) + entries.Count(e => e.IsExported).ToString().PadLeft(12)
                + entries.Count(e => !e.IsExported).ToString().PadLeft(17));
        }
        var notExported = snapshot.Entries.Where(e => !e.IsExported).ToList();
        if (notExported.Count == 0) return ExitCodes.Success;

        context.Print();
        context.Print("Not exported (" + notExported.Count + ") - the diff cannot compare these objects until they are compiled:");
        foreach (var group in notExported.GroupBy(e => e.Status + ": " + e.Message)
                     .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
        {
            var perPlc = group.GroupBy(e => e.Plc).Select(g => g.Count()).ToList();
            context.Print("  " + group.Count().ToString().PadLeft(5) + "  " + group.Key
                + "  (" + perPlc.Count + " PLCs, " + perPlc.Min() + " to " + perPlc.Max() + " each; names in the manifest)");
        }
        return ExitCodes.Success;
    }
}
