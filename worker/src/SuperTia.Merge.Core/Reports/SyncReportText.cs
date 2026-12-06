using System.Text;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Reports;

/// <summary>What a sync or a rollback did, for the console and as a Markdown file next to the plan.</summary>
public static class SyncReportText
{
    /// <summary>Compile errors and differences printed per PLC on the console; the report file has all of them.</summary>
    public const int ConsoleDetailLines = 8;

    public static IReadOnlyList<string> ToConsoleLines(SyncReport report, string title) => Lines(report, title, ConsoleDetailLines).ToList();

    public static string ToMarkdown(SyncReport report, string title)
    {
        var text = new StringBuilder();
        text.AppendLine("# " + title);
        text.AppendLine();
        text.AppendLine("```");
        foreach (var line in Lines(report, title, int.MaxValue)) text.AppendLine(line);
        text.AppendLine("```");
        return text.ToString();
    }

    private static IEnumerable<string> Lines(SyncReport report, string title, int detailLimit)
    {
        yield return title;
        yield return "Project: " + report.ProjectPath;
        yield return "";

        foreach (var plc in report.Plcs)
        {
            yield return plc.Plc + ": " + Heading(plc);
            if (plc.Done.Count > 0) yield return "  operations: " + string.Join(", ", plc.Done);
            if (plc.State == PlcSyncState.Succeeded && plc.ErrorsBefore > 0)
                yield return "  the target had " + plc.ErrorsBefore + " compile error(s) before the change, in objects that were not compiled; they are not the change's";
            if (plc.State == PlcSyncState.Succeeded && plc.Warnings > 0)
                yield return "  compile warnings (" + plc.Warnings + ") are the ones TIA Portal shows when compiling this PLC";
            if (plc.NewErrors.Count > 0)
            {
                yield return "  compile errors the change added (" + plc.NewErrors.Count + "):";
                foreach (var line in plc.NewErrors.Take(detailLimit)) yield return "    " + line;
                if (plc.NewErrors.Count > detailLimit) yield return "    ... (" + (plc.NewErrors.Count - detailLimit) + " more in the report file)";
            }
            if (plc.Differences.Count > 0)
            {
                yield return "  not as the source (" + plc.Differences.Count + "):";
                foreach (var line in plc.Differences.Take(detailLimit)) yield return "    " + line;
            }
            if (plc.InstanceDbsUpdated.Count > 0)
                yield return "  instance DBs updated by the compile: " + string.Join(", ", plc.InstanceDbsUpdated);
            if (plc.BackupDir.Length > 0) yield return "  backup: " + plc.BackupDir;
            yield return "";
        }

        if (report.StoppedReason.Length > 0)
        {
            yield return "STOPPED: " + report.StoppedReason;
            yield return "";
        }
        yield return "The project is NOT saved. Check the PLCs in TIA Portal and save there;"
            + " or close the project without saving, which undoes everything.";
    }

    private static string Heading(SyncPlcResult plc)
    {
        switch (plc.State)
        {
            case PlcSyncState.Succeeded:
                return "synced. " + plc.Done.Count + " operation(s), " + plc.ErrorsAfter + " compile error(s), " + plc.Warnings + " warning(s)"
                    + (plc.Verified ? "; every object is as its source." : "; not verified against the source (compile is switched off).");
            case PlcSyncState.RolledBack:
                return "rolled back. " + plc.Message;
            case PlcSyncState.RollbackFailed:
                return "ROLLBACK FAILED. " + plc.Message;
            case PlcSyncState.Stopped:
                return "stopped. " + plc.Message;
            case PlcSyncState.Skipped:
                return "skipped. " + plc.Message;
            default:
                return "failed. " + plc.Message;
        }
    }
}
