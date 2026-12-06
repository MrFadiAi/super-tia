using System.Text;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Reports;

/// <summary>What a plan will do, for the console and as a Markdown file next to it.</summary>
public static class PlanReport
{
    /// <summary>Change lines printed per operation on the console; the report file has all of them.</summary>
    public const int ConsoleDetailLines = 6;

    public static IReadOnlyList<string> ToConsoleLines(SyncPlan plan) => Lines(plan, ConsoleDetailLines).ToList();

    public static string ToMarkdown(SyncPlan plan)
    {
        var text = new StringBuilder();
        text.AppendLine("# Super Tia plan " + plan.PlanId);
        text.AppendLine();
        text.AppendLine("```");
        foreach (var line in Lines(plan, int.MaxValue)) text.AppendLine(line);
        text.AppendLine("```");
        return text.ToString();
    }

    private static IEnumerable<string> Lines(SyncPlan plan, int detailLimit)
    {
        var targets = plan.Targets.Count;
        yield return "Plan " + plan.PlanId + ": source " + plan.SourcePlc + " -> " + targets + " target" + (targets == 1 ? "" : "s")
            + " (family " + plan.Family + ")";
        yield return "Project:  " + plan.ProjectPath;
        yield return "Snapshot: " + plan.SnapshotDir + " (taken " + plan.SnapshotCreatedUtc + " UTC)";
        // A snapshot of a few PLCs does not know the whole family, so "a version of its own" is judged among these.
        yield return "Versions are compared among the " + Count(plan.FamilyPlcsInSnapshot, "PLC") + " of the family that the snapshot holds.";
        if (plan.Only.Count > 0) yield return "Only:     " + string.Join(", ", plan.Only);
        yield return "";

        var operations = plan.Targets.Sum(t => t.Operations.Count);
        var needingAcceptance = plan.Targets.Sum(t => t.Warnings.Count(w => w.NeedsAcceptance));
        var warnings = plan.Targets.Sum(t => t.Warnings.Count) - needingAcceptance;
        var problems = plan.Targets.Sum(t => t.Problems.Count);
        yield return operations == 0
            ? "Nothing to do: the targets already have the objects of " + plan.SourcePlc + "."
            : Count(operations, "operation") + " on " + Count(plan.Targets.Count(t => t.Operations.Count > 0), "PLC")
              + "; " + Count(problems, "problem") + ", " + Count(warnings, "warning")
              + (needingAcceptance > 0 ? ", " + Count(needingAcceptance, "warning") + " that need your acceptance" : "")
              + (problems > 0 ? "  (sync refuses this plan until the problems are solved)" : "");
        var again = plan.Targets.Sum(t => t.Operations.Count(o => o.Same));
        if (again > 0) yield return Count(again, "operation") + " of them copy an object again that is already the same, so that TIA Portal's compare shows it as identical.";

        foreach (var target in plan.Targets)
        {
            yield return "";
            var name = target.Plc + (target.Device.Length > 0 && !string.Equals(target.Device, target.Plc, StringComparison.OrdinalIgnoreCase)
                ? " (device " + target.Device + ")" : "");
            yield return target.Operations.Count == 0 ? name + ": nothing to do" : name + ": " + Count(target.Operations.Count, "operation");
            foreach (var op in target.Operations)
            {
                yield return "  " + Verb(op).PadRight(11) + op.Name + " (" + op.Description + ")" + Where(op)
                    + (op.Same ? (op.SameBecause.Length > 0
                        ? "  (already the same; it uses the PLC data type " + op.SameBecause + " that is replaced: copied again so that TIA Portal's compare shows it as identical)"
                        : "  (already the same; TIA Portal's compare will show it as identical)") : "");
                foreach (var line in op.Changes.Take(detailLimit)) yield return "            " + line;
                if (op.Changes.Count > detailLimit) yield return "            ... (" + (op.Changes.Count - detailLimit) + " more lines in the plan file)";
            }
            foreach (var warning in target.Warnings)
                yield return "  warning: " + (warning.ObjectName.Length > 0 ? warning.ObjectName + ": " : "") + warning.Message
                    + (warning.NeedsAcceptance ? "  [needs your acceptance]" : "");
            foreach (var problem in target.Problems)
                yield return "  problem: " + (problem.ObjectName.Length > 0 && problem.ObjectName != TagSummary.Name ? problem.ObjectName + ": " : "") + problem.Message;
            foreach (var o in target.Protected)
            {
                yield return "  protected, never written: " + o.Name;
                foreach (var line in o.Changes.Take(detailLimit)) yield return "            " + line;
            }
            if (target.LeftUntouched.Count > 0) yield return "  left untouched: " + string.Join(", ", target.LeftUntouched);
            if (target.NotInScope.Count > 0) yield return "  not in the plan (left out): " + string.Join(", ", target.NotInScope);
        }

        yield return "";
        yield return "Objects only in the target are left untouched; nothing is deleted. "
            + "The project is not saved by sync: review it in TIA Portal and save it there.";
    }

    private static string Verb(PlanOperation op) =>
        op.Same ? "copy again" : op.Create ? "create"
        : op.Kind == PlanOperationKind.UpsertTag || op.Kind == PlanOperationKind.UpsertConstant ? "update" : "replace";

    private static string Where(PlanOperation op)
    {
        if (op.Kind == PlanOperationKind.UpsertTag || op.Kind == PlanOperationKind.UpsertConstant)
            return "  in table " + op.TargetGroupPath;
        return op.Create
            ? "  in group " + (op.TargetGroupPath.Length > 0 ? op.TargetGroupPath : "(root)")
            : op.TargetGroupPath != op.SourceGroupPath ? "  in its group " + (op.TargetGroupPath.Length > 0 ? op.TargetGroupPath : "(root)") : "";
    }

    private static string Count(int count, string thing) =>
        count + " " + thing + (count == 1 ? "" : "s");
}
