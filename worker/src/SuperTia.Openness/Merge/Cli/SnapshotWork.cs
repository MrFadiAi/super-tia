using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Model;

namespace SuperTia.Openness.Merge;

/// <summary>The snapshot step shared by the snapshot, diff and plan commands.</summary>
internal static class SnapshotWork
{
    /// <summary>
    /// The snapshot a command works on: the one given with --snapshot, else a new one. A path that is not a
    /// snapshot folder is a usage error, so that a forgotten --snapshot value never starts a live export.
    /// </summary>
    public static Snapshot LoadOrTake(CommandLine commandLine, RunContext context)
    {
        if (commandLine.Option("snapshot") is string given)
        {
            try
            {
                return Snapshot.Load(given);
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException || ex is InvalidDataException)
            {
                throw new UsageException("--snapshot: " + ex.Message);
            }
        }
        // A new snapshot always goes to state\snapshots; --out is the report or plan file.
        return Take(commandLine, context).Snapshot;
    }

    /// <summary>
    /// The families of the snapshot as tiamerge.json defines them. A snapshot with a family the configuration
    /// does not know is refused: protected objects of that family would not be protected.
    /// </summary>
    public static IReadOnlyList<string> CheckFamilies(Snapshot snapshot, TiaMergeConfig config)
    {
        var known = snapshot.Families.Where(name => config.GetFamily(name) != null).ToList();
        var unknown = snapshot.Families.Where(name => config.GetFamily(name) == null).ToList();
        if (unknown.Count > 0)
            throw new UsageException("The snapshot contains the family '" + unknown[0] + "', which tiamerge.json does not define."
                + (known.Count > 0 ? " Use --family to use one of: " + string.Join(", ", known) + "." : " Add it to tiamerge.json or pass --config."));
        return known;
    }

    /// <summary>Attaches to TIA Portal and writes a new snapshot of the configured families (or one family).</summary>
    public static SnapshotRunResult Take(CommandLine commandLine, RunContext context, string? snapshotOutDir = null, bool full = false)
    {
        var config = context.Config ?? throw new UsageException("A configuration is needed to take a snapshot.");
        // --family takes the family as the configuration spells it, in any letter case.
        var wantedFamily = config.GetFamily(commandLine.Option("family") ?? "")?.Name;
        if (wantedFamily == null && commandLine.Option("family") != null)
            throw new UsageException("Unknown family '" + commandLine.Option("family") + "'. Configured families: "
                + string.Join(", ", config.Families.Select(f => f.Name)) + ".");
        var outDir = snapshotOutDir ?? Path.Combine(context.StateDir, "snapshots", DateTime.Now.ToString("yyyyMMdd-HHmmss"));

        using var session = TiaSession.Attach(config.ProjectPath, context.Log);
        var plcs = Inventory.FindPlcSoftware(session);
        foreach (var plc in plcs) plc.Family = config.FamilyOf(plc.PlcName);
        plcs = plcs.Where(p => p.Family.Length > 0 && (wantedFamily == null || p.Family == wantedFamily)).ToList();
        if (plcs.Count == 0)
            throw new UsageException("No PLC of the project belongs to the " + (wantedFamily ?? "configured") + " family. Check the plcNamePattern values in tiamerge.json.");

        // --plc limits the snapshot to some PLCs, for a quick look at a few of them.
        var wantedPlcs = commandLine.OptionList("plc");
        if (wantedPlcs.Count > 0)
        {
            var infos = plcs.Select(p => new PlcInfo { Plc = p.PlcName, Device = p.DeviceName, Family = p.Family }).ToList();
            var selected = new List<PlcSoftwareHandle>();
            foreach (var query in wantedPlcs)
            {
                var found = PlcNameResolver.Find(query, infos, wantedFamily);
                if (found.Count != 1)
                    throw new UsageException(found.Count == 0
                        ? "No PLC of the " + (wantedFamily ?? "configured") + " family matches --plc '" + query + "'."
                        : PlcTargets.NameMessage("PLC", query, found));
                selected.Add(plcs.First(h => string.Equals(h.PlcName, found[0].Plc, StringComparison.OrdinalIgnoreCase)));
            }
            plcs = selected;
        }

        var printedBucket = -1;
        var readings = Path.Combine(context.StateDir, "snapshots");
        var names = plcs.Select(p => p.PlcName).ToList();
        // The newest earlier reading may be one of a few PLCs: the newest one with every PLC of this reading gives the most.
        var baseline = BaselineReuse.Covering(full ? null : BaselineReuse.NewestSnapshot(context.StateDir, session.ProjectPath, outDir),
            readings, session.ProjectPath, outDir, names);
        return Snapshotter.Run(session.ProjectPath, outDir, plcs, p =>
        {
            var bucket = p.Done / 200;
            if (bucket == printedBucket && p.Done != p.Total) return;
            printedBucket = bucket;
            context.Log("exporting " + p.Plc + "  " + p.Done + "/" + p.Total);
        }, baseline, BaselineReuse.EarlierSnapshots(readings, session.ProjectPath, outDir));
    }
}
