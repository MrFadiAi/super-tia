using System.Text;
using System.Text.Json;
using SuperTia.Merge;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Reports;

namespace SuperTia.Openness.Merge;

internal sealed class DiffCommand
{
    private static readonly string[] Flags = { "help", "h" };

    public int Run(CommandLine commandLine, RunContext context)
    {
        // Unknown or valueless options are refused here: a forgotten --snapshot path must never start a live export.
        commandLine.Require(Flags, "config", "snapshot", "source", "family", "targets", "out");
        var config = context.Config!;
        // Unknown or valueless options are refused here: a forgotten --snapshot path must never start a live export.
        var snapshot = SnapshotWork.LoadOrTake(commandLine, context);
        context.Print("Snapshot: " + snapshot.Dir);
        context.Print();
        if (snapshot.Entries.Count == 0)
            throw new UsageException("The snapshot " + snapshot.Dir + " contains no objects.");
        var knownFamilies = SnapshotWork.CheckFamilies(snapshot, config);

        var reportBase = ReportPath(commandLine.Option("out")
            ?? Path.Combine(context.StateDir, "reports", "diff-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")));
        var markdown = new StringBuilder();
        var json = new List<object>();
        var differences = false;

        var source = commandLine.Option("source");
        if (source == null)
        {
            // Matrix mode: every PLC against the majority of its family.
            var names = commandLine.Option("family") is string only
                ? new List<string> { config.RequiredFamily(only).Name }
                : knownFamilies;
            foreach (var name in names)
            {
                var matrix = Matrix.Compute(config.RequiredFamily(name), snapshot);
                foreach (var line in DiffReport.ToConsoleLines(matrix)) context.Print(line);
                context.Print();
                markdown.Append(DiffReport.ToMarkdown(matrix, snapshot)).AppendLine();
                json.Add(matrix);
                if (matrix.HasDifferences) differences = true;
            }
        }
        else
        {
            var familyFilter = commandLine.Option("family") is string f ? config.RequiredFamily(f).Name : null;
            var found = PlcNameResolver.Find(source, snapshot.Plcs, familyFilter);
            if (found.Count != 1) throw new UsageException(PlcTargets.NameMessage("source", source, found));
            var sourcePlc = found[0];
            var family = config.RequiredFamily(sourcePlc.Family);
            var targets = PlcTargets.Resolve(commandLine.Option("targets") ?? "all", snapshot, family.Name, sourcePlc);
            if (targets.Count == 0)
                context.Print("The family '" + family.Name + "' has no other PLC to compare with " + sourcePlc.Plc + ".");
            foreach (var target in targets)
            {
                var diff = Differ.Compare(sourcePlc.Plc, target.Plc, snapshot, family);
                foreach (var line in DiffReport.ToConsoleLines(diff)) context.Print(line);
                context.Print();
                markdown.Append(DiffReport.ToMarkdown(diff, snapshot)).AppendLine();
                json.Add(diff);
                if (diff.HasDifferences) differences = true;
            }
        }

        File.WriteAllText(reportBase + ".md", markdown.ToString(), new UTF8Encoding(false));
        File.WriteAllText(reportBase + ".json", JsonSerializer.Serialize(json, new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        }), new UTF8Encoding(false));
        context.Print("Report:   " + reportBase + ".md");
        return differences ? ExitCodes.DifferencesFound : ExitCodes.Success;
    }

    /// <summary>The report file. A folder path or a path that cannot be created is a usage error before any work is done.</summary>
    private static string ReportPath(string path)
    {
        var full = Path.GetFullPath(path);
        var trimmed = full.TrimEnd('\\', '/');
        // A folder path ("C:\reports\rollout\") or a bare drive leaves no file name.
        if (trimmed.Length < full.Length || trimmed == (Path.GetPathRoot(full) ?? "").TrimEnd('\\', '/'))
            throw new UsageException("--out must be a file name for the report, for example --out reports\\rollout.md (got '" + path + "').");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(trimmed)!);
        }
        catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException)
        {
            throw new UsageException("--out '" + path + "' cannot be used: " + ex.Message);
        }
        // "--out report.md" gives report.md and report.json, not report.md.md.
        if (trimmed.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed.Substring(0, trimmed.Length - 3);
        return trimmed;
    }
}
