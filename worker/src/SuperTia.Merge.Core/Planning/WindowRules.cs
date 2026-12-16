using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>A PLC that differs from the others of its group, and so may be the PLC with the change.</summary>
public sealed class SourceCandidate
{
    public string Plc { get; set; } = "";
    public string Device { get; set; } = "";
    public string Family { get; set; } = "";

    /// <summary>How many objects this PLC has that the others of its group do not have in this form.</summary>
    public int DifferingObjects { get; set; }

    /// <summary>How many other PLCs of the group were compared.</summary>
    public int Others { get; set; }

    /// <summary>The newest modification date among those objects, as "yyyy-MM-dd HH:mm:ss"; empty when unknown.</summary>
    public string LastModified { get; set; } = "";

    /// <summary>What differs, as lines for a person: the object name and, where it helps, why it is different.</summary>
    public IReadOnlyList<string> Objects { get; set; } = Array.Empty<string>();

    /// <summary>How many objects of this PLC could not be read because they are not compiled or protected.</summary>
    public int NotCompiled { get; set; }

    /// <summary>Such a PLC cannot be the PLC with the change: what differs on it cannot be known.</summary>
    public bool CannotBeSource => NotCompiled > 0;
}

/// <summary>Finds the PLCs that differ from the others, and the one with the newest change.</summary>
public static class SourceCandidates
{
    public static IReadOnlyList<SourceCandidate> Find(FamilyConfig family, Snapshot snapshot)
    {
        var matrix = Matrix.Compute(family, snapshot);
        var found = new Dictionary<string, Builder>(StringComparer.OrdinalIgnoreCase);
        foreach (var plc in matrix.Plcs)
            found[plc] = new Builder { Candidate = { Plc = plc, Family = family.Name } };
        foreach (var info in snapshot.Plcs.Where(p => p.Family == family.Name && found.ContainsKey(p.Plc)))
            found[info.Plc].Candidate.Device = info.Device;

        foreach (var o in matrix.Objects)
        {
            // An object every PLC has its own version of (DB_LIJN) is never written, so it is not a difference that
            // can be copied: counting it would list every PLC of the group as "different from the others".
            if (o.Protected) continue;
            if (o.HasDifferences)
            {
                // With a majority, the PLCs that deviate from it differ; without one (two versions, equally many)
                // every PLC that has the object differs from the others.
                var differing = o.MajorityHash.Length > 0 ? o.DeviatingPlcs : o.Versions.SelectMany(v => v.Plcs).Distinct(StringComparer.OrdinalIgnoreCase);
                foreach (var plc in differing)
                {
                    if (!found.TryGetValue(plc, out var builder)) continue;
                    builder.Candidate.DifferingObjects++;
                    builder.Objects.Add(new Item(Rank(snapshot, o), DisplayName(o), DisplayName(o) + Why(o, plc)));
                    var version = o.Versions.FirstOrDefault(v => v.Plcs.Contains(plc));
                    if (version != null && string.CompareOrdinal(version.ModifiedLatest, builder.Candidate.LastModified) > 0)
                        builder.Candidate.LastModified = version.ModifiedLatest;
                }
            }
            foreach (var pair in o.Unexportable)
            {
                if (found.TryGetValue(pair.Key, out var unexportable)) unexportable.Candidate.NotCompiled++;
            }
        }
        var others = found.Count - 1;
        return found.Values.Where(b => b.Candidate.DifferingObjects > 0)
            .Select(b => { b.Candidate.Objects = Order(b.Objects); b.Candidate.Others = others; return b.Candidate; })
            .OrderByDescending(c => c.LastModified, StringComparer.Ordinal).ThenBy(c => c.Plc, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>In the order a copy applies them: types, FBs, FCs, OBs, DBs, then tags and constants.</summary>
    private static List<string> Order(List<Item> items) =>
        items.OrderBy(i => i.Rank).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Select(i => i.Text).ToList();

    /// <summary>The place of the object in the order of a copy: types, FBs, FCs, OBs, DBs, then tags and constants.</summary>
    private static int Rank(Snapshot snapshot, ObjectVersions o)
    {
        if (o.Ref.Equals(TagSummary.Ref)) return TargetPlanner.Rank(PlanOperationKind.UpsertTag, "");
        var entry = snapshot.Entries.FirstOrDefault(e => e.Ref.Equals(o.Ref));
        return TargetPlanner.Rank(o.Ref.Kind == ObjectKind.Type ? PlanOperationKind.ImportType : PlanOperationKind.ImportBlock, entry?.BlockType ?? "");
    }

    private readonly struct Item
    {
        public Item(int rank, string name, string text)
        {
            Rank = rank;
            Name = name;
            Text = text;
        }

        public int Rank { get; }
        public string Name { get; }
        public string Text { get; }
    }

    /// <summary>The PLC with the newest change; null when there is none.</summary>
    public static SourceCandidate? Newest(IReadOnlyList<SourceCandidate> candidates) =>
        candidates.Where(c => !c.CannotBeSource).OrderByDescending(c => c.LastModified, StringComparer.Ordinal).FirstOrDefault();

    private static string DisplayName(ObjectVersions o) => o.Ref.Equals(TagSummary.Ref) ? "Tags and constants" : o.Ref.Name;

    private static string Why(ObjectVersions o, string plc)
    {
        if (o.MajorityHash.Length == 0) return "";
        var version = o.Versions.FirstOrDefault(v => v.Plcs.Contains(plc));
        if (version == null) return o.MissingPlcs.Contains(plc) ? " (missing on this PLC)" : "";
        if (o.Versions.Count == 1 && o.MissingPlcs.Count > 0) return " (only on this PLC)";
        if (o.Versions.Count > 1 && version.Plcs.Count > 1) return " (on " + version.Plcs.Count + " PLCs, the others have another version)";
        return "";
    }

    private sealed class Builder
    {
        public SourceCandidate Candidate { get; set; } = new();
        public List<Item> Objects { get; } = new();
    }
}

/// <summary>A target PLC that has a later version of an object than the PLC with the change.</summary>
public sealed class BehindInfo
{
    public string Plc { get; set; } = "";
    public IReadOnlyList<string> Objects { get; set; } = Array.Empty<string>();
}

/// <summary>
/// What the window shows on "What will change": the plan for the chosen PLCs and objects, with the targets
/// split into those that can be copied to, those that need a decision, and those that are already the same.
/// </summary>
public sealed class CopyOverview
{
    public SyncPlan Plan { get; set; } = new();
    public string SourcePlc { get; set; } = "";

    /// <summary>Targets that get the copy unless they are unticked: they have operations and nothing that needs a decision.</summary>
    public IReadOnlyList<PlanTarget> Ready { get; set; } = Array.Empty<PlanTarget>();

    /// <summary>Targets that have operations and a warning that needs the user's decision (their own version, or a later one). Not ticked.</summary>
    public IReadOnlyList<PlanTarget> NeedsDecision { get; set; } = Array.Empty<PlanTarget>();

    /// <summary>Targets that have operations and a problem: they cannot get the copy until it is solved. Not ticked.</summary>
    public IReadOnlyList<PlanTarget> WithProblems { get; set; } = Array.Empty<PlanTarget>();

    /// <summary>Targets that already have everything; they are not listed.</summary>
    public IReadOnlyList<string> AlreadyTheSame { get; set; } = Array.Empty<string>();

    /// <summary>Why nothing can be copied yet; empty when the copy can go on.</summary>
    public IReadOnlyList<string> Problems { get; set; } = Array.Empty<string>();

    /// <summary>
    /// Copied objects that need an object the copy leaves out. The PLC will not compile, so the copy is kept off
    /// until the object is ticked or the object that uses it is unticked.
    /// </summary>
    public IReadOnlyList<string> MissingDependencies { get; set; } = Array.Empty<string>();

    /// <summary>Start values and tag addresses that change, one line each.</summary>
    public IReadOnlyList<string> ValueChanges { get; set; } = Array.Empty<string>();

    /// <summary>Notes on objects that are copied: an object they need is not copied.</summary>
    public IReadOnlyList<string> Notes { get; set; } = Array.Empty<string>();

    /// <summary>Objects that differ on the PLC with the change but are left out by the object filter.</summary>
    public IReadOnlyList<string> LeftOut { get; set; } = Array.Empty<string>();

    /// <summary>Targets with a later version of an object than the PLC with the change.</summary>
    public IReadOnlyList<BehindInfo> Behind { get; set; } = Array.Empty<BehindInfo>();

    /// <summary>Targets with objects that are not compiled, and how many; the sync compiles them first.</summary>
    public IReadOnlyList<CountInfo> NotCompiled { get; set; } = Array.Empty<CountInfo>();

    /// <summary>Protected objects that differ between the PLC with the change and a target; they are never written.</summary>
    public IReadOnlyList<string> ProtectedNames { get; set; } = Array.Empty<string>();

    public bool Blocked => Problems.Count > 0 || MissingDependencies.Count > 0;
    public bool NeedsValueCheck => ValueChanges.Count > 0;

    /// <summary>The number of PLCs that would get the copy (ready and needing a decision).</summary>
    public int TargetCount => Ready.Count + NeedsDecision.Count;

    public IReadOnlyList<PlanTarget> AllTargets => Ready.Concat(NeedsDecision).Concat(WithProblems).ToList();

    /// <summary>
    /// Makes the overview. targets are the PLCs that were offered (every other PLC of the group); onlyGlobs
    /// is the object filter, empty for everything that differs. notAgain: objects that are not copied again
    /// although they use a PLC data type the plan replaces (the ones the user unticked).
    /// </summary>
    public static CopyOverview Make(Snapshot snapshot, string sourcePlc, IReadOnlyList<PlcInfo> targets, FamilyConfig family,
        IReadOnlyList<string>? onlyGlobs, string projectPath, string planId, IImportHistory? history, PlanCache? cache = null,
        IReadOnlyList<string>? notAgain = null, bool acceptUnreadableSource = false)
    {
        var plan = PlanBuilder.Build(snapshot, sourcePlc, targets, family, onlyGlobs ?? Array.Empty<string>(), projectPath, planId, history, cache, notAgain: notAgain, acceptUnreadableSource: acceptUnreadableSource);
        var ready = new List<PlanTarget>();
        var decision = new List<PlanTarget>();
        var withProblems = new List<PlanTarget>();
        var same = new List<string>();
        var valueChanges = new List<string>();
        foreach (var target in plan.Targets)
        {
            if (target.Operations.Count == 0)
            {
                same.Add(target.Plc);
                continue;
            }
            if (target.Problems.Count > 0) withProblems.Add(target);
            else if (target.Warnings.Any(w => w.NeedsAcceptance)) decision.Add(target);
            else ready.Add(target);
            foreach (var op in target.Operations)
                foreach (var line in op.Changes.Where(IsValueChange))
                    if (!valueChanges.Contains(line)) valueChanges.Add(line);
        }

        var problems = new List<string>();
        var missing = new List<string>();
        var notes = new List<string>();
        var behind = new List<BehindInfo>();
        var notCompiled = new List<CountInfo>();
        foreach (var target in plan.Targets)
        {
            foreach (var problem in target.Problems.Select(p => p.Message).Distinct())
                if (!problems.Contains(problem)) problems.Add("CANNOT COPY YET: " + problem);
            foreach (var warning in target.Warnings.Where(w => w.Kind == PlanWarningKind.DependencyNotInPlan))
            {
                notes.Add(warning.ObjectName + " uses " + warning.RelatedName + ", which is not copied. The PLC will not compile; it is put back.");
                var line = warning.ObjectName + " uses " + warning.RelatedName + ", which is not copied.";
                if (!missing.Contains(line)) missing.Add(line);
            }
            var later = target.Warnings.Where(w => w.Kind == PlanWarningKind.TargetNewer).Select(w => w.ObjectName).Distinct().ToList();
            if (later.Count > 0) behind.Add(new BehindInfo { Plc = target.Plc, Objects = later });
            var count = snapshot.EntriesOf(target.Plc).Count(e => e.Status == ExportStatus.Inconsistent);
            if (target.Operations.Count > 0 && count > 0) notCompiled.Add(new CountInfo { Plc = target.Plc, Count = count });
        }

        return new CopyOverview
        {
            Plan = plan, SourcePlc = sourcePlc, Ready = ready, NeedsDecision = decision, WithProblems = withProblems, AlreadyTheSame = same,
            Problems = problems, MissingDependencies = missing, ValueChanges = valueChanges, Notes = notes, Behind = behind,
            LeftOut = plan.Targets.SelectMany(t => t.NotInScope).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            NotCompiled = notCompiled,
            ProtectedNames = plan.Targets.SelectMany(t => t.Protected).Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    /// <summary>A line that tells a start value or a tag address changed: "x : start value 1 -> 5", "tag START : address %I0.0 -> %I0.1".</summary>
    internal static bool IsValueChange(string line) => line.Contains(" : start value ") || line.Contains(" : address ");
}

/// <summary>How many of something a PLC has.</summary>
public sealed class CountInfo
{
    public string Plc { get; set; } = "";
    public int Count { get; set; }
}

/// <summary>One object on "What will change": what it is, where it is new or replaced, and what changes in it.</summary>
public sealed class CopyObject
{
    public string Name { get; set; } = "";

    /// <summary>What it is: "STL FC 10", "SCL FB 20", "GlobalDB 5", "UDT", "Bool %I0.2", "Int := 2000".</summary>
    public string What { get; set; } = "";

    /// <summary>Targets that get the object as new.</summary>
    public int NewOn { get; set; }

    /// <summary>Targets that get another version of it.</summary>
    public int ReplacedOn { get; set; }

    /// <summary>
    /// How many PLCs of the group have the version of the PLC with the change, and how many have the version
    /// a target has. A source version that is on a few PLCs, while most have another one, replaces that one
    /// on all the others.
    /// </summary>
    public int SourceVersionPlcs { get; set; }
    public int TargetVersionPlcs { get; set; }

    /// <summary>What changes in it, as lines; empty where it is only new. A line that is the same on every target counts once.</summary>
    public IReadOnlyList<string> Changes { get; set; } = Array.Empty<string>();

    /// <summary>Start values and tag addresses that change, as lines.</summary>
    public IReadOnlyList<string> ValueChanges { get; set; } = Array.Empty<string>();

    /// <summary>
    /// True when the PLCs already have this object in exactly this form and it is only copied again so that TIA
    /// Portal's compare shows it as identical: TiaMerge wrote it by an import, or it uses a PLC data type that is
    /// replaced (<see cref="SameBecause"/>).
    /// </summary>
    public bool Same { get; set; } = true;

    /// <summary>The PLC data type the object uses that the plan replaces, when that is why it is copied again; else empty.</summary>
    public string SameBecause { get; set; } = "";
}

/// <summary>Collects the operations of a plan per object: what the user sees on "What will change".</summary>
public static class CopyObjects
{
    /// <summary>In the order of the plan (types, FBs, FCs, OBs, DBs, then tags and constants), each object once.</summary>
    public static IReadOnlyList<CopyObject> Of(SyncPlan plan)
    {
        var result = new List<CopyObject>();
        var lines = new Dictionary<string, (List<string> Changes, List<string> Values)>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, CopyObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in plan.Targets)
        {
            foreach (var op in target.Operations)
            {
                if (!byName.TryGetValue(op.Name, out var item))
                {
                    byName[op.Name] = item = new CopyObject { Name = op.Name, What = op.Description };
                    lines[op.Name] = (new List<string>(), new List<string>());
                    result.Add(item);
                }
                item.Same &= op.Same;
                if (op.SameBecause.Length > 0) item.SameBecause = op.SameBecause;
                if (op.Create) item.NewOn++;
                else
                {
                    item.ReplacedOn++;
                    item.SourceVersionPlcs = Math.Max(item.SourceVersionPlcs, op.SourceVersionPlcs);
                    item.TargetVersionPlcs = Math.Max(item.TargetVersionPlcs, op.TargetVersionPlcs);
                }
                var own = lines[op.Name];
                foreach (var line in op.Changes)
                {
                    var list = CopyOverview.IsValueChange(line) ? own.Values : own.Changes;
                    if (!list.Contains(line)) list.Add(line);
                }
            }
        }
        foreach (var item in result)
        {
            item.Changes = lines[item.Name].Changes;
            item.ValueChanges = lines[item.Name].Values;
        }
        return result;
    }
}

/// <summary>The result of a copy or of an undo, in a few lines a person reads from a distance.</summary>
public sealed class CopySummary
{
    public const string NotSavedLine = "The project is NOT saved yet, and nothing is downloaded to a PLC.";

    public string Title { get; set; } = "";
    public int Updated { get; set; }
    public int PutBack { get; set; }
    public int Failed { get; set; }
    public int NotDone { get; set; }

    /// <summary>PLCs the copy did not get to because it was stopped after a PLC; nothing was written to them.</summary>
    public IReadOnlyList<string> NotTouched { get; set; } = Array.Empty<string>();

    /// <summary>Why a PLC was put back or could not be done; empty when all went well.</summary>
    public IReadOnlyList<string> Reasons { get; set; } = Array.Empty<string>();

    /// <summary>Red lines: a PLC is partly changed, or TIA Portal stopped answering. The project must then not be saved.</summary>
    public IReadOnlyList<string> Alarms { get; set; } = Array.Empty<string>();

    public bool HasAlarm => Alarms.Count > 0;

    public static CopySummary Of(SyncReport report) => Make(report, "updated and checked", undone: false);

    public static CopySummary OfUndo(SyncReport report) => Make(report, "put back as they were", undone: true);

    private static CopySummary Make(SyncReport report, string what, bool undone)
    {
        var done = report.Plcs.Where(p => undone ? p.State == PlcSyncState.RolledBack : p.State == PlcSyncState.Succeeded).ToList();
        var reasons = new List<string>();
        var alarms = new List<string>();
        var notTouched = new List<string>();
        var failed = 0;
        var notDone = 0;
        foreach (var plc in report.Plcs)
        {
            if (done.Contains(plc)) continue;
            switch (plc.State)
            {
                case PlcSyncState.Failed:
                    failed++;
                    reasons.Add(plc.Plc + " was not changed: " + Strip(plc.Message));
                    break;
                case PlcSyncState.RolledBack:
                    reasons.Add("1 PLC could not take the change and was put back as it was: " + plc.Plc + ". Reason: "
                        + Strip(plc.Message));
                    break;
                case PlcSyncState.RollbackFailed:
                    alarms.Add("! " + plc.Plc + " is partly changed and could not be put back. Do NOT save the project. Close it in TIA Portal without saving, or click Undo this copy. The PLCs after it were not touched.");
                    break;
                case PlcSyncState.Stopped:
                    if (plc.Message.StartsWith("stopped on request", StringComparison.Ordinal))
                        notTouched.Add(plc.Plc);
                    else if (plc.Message.StartsWith("not rolled back", StringComparison.Ordinal))
                        reasons.Add(plc.Plc + " was changed in TIA Portal after the copy and is left alone.");
                    else
                    {
                        notDone++;
                        alarms.Add("! The connection to TIA Portal was lost while working on " + plc.Plc + ". " + done.Count + (done.Count == 1 ? " PLC is " : " PLCs are ") + (undone ? "put back" : "updated") + "; " + plc.Plc
                            + " may be partly changed. Do NOT save the project. Close it in TIA Portal without saving (that undoes everything).");
                    }
                    break;
            }
        }
        return new CopySummary
        {
            Title = done.Count + (done.Count == 1 ? " PLC " : " PLCs ") + what,
            Updated = undone ? 0 : done.Count, PutBack = undone ? done.Count : report.Plcs.Count(p => p.State == PlcSyncState.RolledBack),
            Failed = failed, NotDone = notDone, NotTouched = notTouched, Reasons = reasons, Alarms = alarms
        };
    }

    private static string Strip(string message)
    {
        const string prefix = "the change was undone, because ";
        return message.StartsWith(prefix, StringComparison.Ordinal) ? message.Substring(prefix.Length).TrimEnd('.') + "." : message;
    }
}
