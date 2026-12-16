using System.Xml;
using System.Xml.Linq;
using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>Turns the diff of a source PLC against its targets into the operations of a sync, with every risk it can detect.</summary>
public static class PlanBuilder
{
    /// <summary>
    /// Makes the plan. only is the object filter (the --only globs), empty for everything that differs. With a
    /// <see cref="PlanCache"/> the work that the filter does not change is kept from an earlier plan for the same
    /// snapshot, source PLC, family and import history, so that a plan with another filter takes milliseconds.
    ///
    /// copyAgain: objects that are already the same on a target but were written there by an import are put in the
    /// plan too (<see cref="PlanOperation.Same"/>): the sync copies them again the way TIA Portal copies, so that
    /// TIA Portal's compare shows them as identical. The import history says which ones those are.
    ///
    /// notAgain: objects that are not copied again although they use a PLC data type the plan replaces (the ones
    /// the user unticked in the window). They come with their data type otherwise, whatever the object filter says.
    /// </summary>
    public static SyncPlan Build(Snapshot snapshot, string sourcePlc, IReadOnlyList<PlcInfo> targets, FamilyConfig family,
        IReadOnlyList<string> only, string projectPath, string? planId = null, IImportHistory? history = null, PlanCache? cache = null,
        bool copyAgain = true, IReadOnlyList<string>? notAgain = null, bool acceptUnreadableSource = false)
    {
        var plan = new SyncPlan
        {
            PlanId = planId ?? DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            ProjectPath = projectPath,
            SnapshotDir = snapshot.Dir,
            SnapshotCreatedUtc = snapshot.CreatedUtc,
            SourcePlc = sourcePlc,
            Family = family.Name,
            Only = only.ToList(),
            FamilyPlcsInSnapshot = snapshot.PlcsOfFamily(family.Name).Count,
            SourceFingerprint = PlcFingerprint.Compute(snapshot, sourcePlc)
        };
        history ??= new NoImportHistory();
        var versions = cache != null ? cache.Versions(snapshot, sourcePlc, family, history) : new FamilyVersions(snapshot, family);
        foreach (var target in targets)
        {
            var planner = cache != null
                ? cache.Planner(snapshot, sourcePlc, target, family, versions, history, acceptUnreadableSource)
                : new TargetPlanner(snapshot, sourcePlc, target, family, versions, history, acceptUnreadableSource);
            plan.Targets.Add(planner.Build(only, copyAgain, notAgain ?? Array.Empty<string>()));
        }
        return plan;
    }
}

/// <summary>
/// Keeps what a plan needs per target PLC that the object filter does not change: the diff with its details,
/// every operation with its warnings. The window makes a new plan for every tick of the user; with the cache
/// that takes milliseconds instead of reading every export again. A cache belongs to one snapshot, source PLC,
/// family and import history; a plan for another one empties it.
/// </summary>
public sealed class PlanCache
{
    private readonly Dictionary<string, TargetPlanner> _planners = new(StringComparer.OrdinalIgnoreCase);
    private string _owner = "";
    private IImportHistory? _history;
    private FamilyVersions? _versions;

    /// <summary>How many PLCs of the family have each version of an object; read once per snapshot and family.</summary>
    internal FamilyVersions Versions(Snapshot snapshot, string sourcePlc, FamilyConfig family, IImportHistory history)
    {
        var owner = Owner(snapshot, sourcePlc, family);
        if (_owner != owner || !SameHistory(_history, history))
        {
            _planners.Clear();
            _owner = owner;
            _history = history;
            _versions = null;
        }
        return _versions ??= new FamilyVersions(snapshot, family);
    }

    internal TargetPlanner Planner(Snapshot snapshot, string sourcePlc, PlcInfo target, FamilyConfig family, FamilyVersions versions, IImportHistory history,
        bool acceptUnreadableSource = false)
    {
        Versions(snapshot, sourcePlc, family, history);
        // The acceptance changes what a planner of the same target says (the unreadable objects of the source), so it is part of the key.
        var key = target.Plc + "\n" + target.Device + "\n" + acceptUnreadableSource;
        if (!_planners.TryGetValue(key, out var planner))
            _planners[key] = planner = new TargetPlanner(snapshot, sourcePlc, target, family, versions, history, acceptUnreadableSource);
        return planner;
    }

    private static string Owner(Snapshot snapshot, string sourcePlc, FamilyConfig family) =>
        snapshot.Dir + "\n" + snapshot.CreatedUtc + "\n" + sourcePlc + "\n" + family.Name + "\n" + family.PlcNamePattern + "\n"
        + string.Join("\n", family.Protected) + "\n" + string.Join("\n", family.Exclude);

    /// <summary>Two "no history" objects tell the same; any other history must be the same object, because its answer may change.</summary>
    private static bool SameHistory(IImportHistory? a, IImportHistory? b) =>
        ReferenceEquals(a, b) || (a is NoImportHistory && b is NoImportHistory);
}

/// <summary>
/// Which versions of an object the PLCs of a family have. A version is a logical hash, so a block that came
/// from an import is the same version as its source.
/// </summary>
internal sealed class FamilyVersions
{
    // "kind|NAME" -> logical hash -> PLCs
    private readonly Dictionary<string, Dictionary<string, HashSet<string>>> _objects = new(StringComparer.OrdinalIgnoreCase);

    public FamilyVersions(Snapshot snapshot, FamilyConfig family)
    {
        foreach (var plc in snapshot.PlcsOfFamily(family.Name))
        {
            foreach (var e in snapshot.EntriesOf(plc.Plc))
            {
                if (!e.IsExported || e.Kind == ObjectKind.TagTable || family.IsExcluded(e.Name)) continue;
                var key = Key(e.Kind, e.Name);
                if (!_objects.TryGetValue(key, out var versionsByHash))
                    _objects[key] = versionsByHash = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
                if (!versionsByHash.TryGetValue(e.EqualityHash, out var plcs))
                    versionsByHash[e.EqualityHash] = plcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                plcs.Add(plc.Plc);
            }
        }
    }

    /// <summary>How many PLCs of the family have this version of the object.</summary>
    public int Count(ObjectKind kind, string name, string hash) =>
        _objects.TryGetValue(Key(kind, name), out var versions) && versions.TryGetValue(hash, out var plcs) ? plcs.Count : 0;

    public IReadOnlyList<string> PlcsWith(ObjectKind kind, string name, string hash) =>
        _objects.TryGetValue(Key(kind, name), out var versions) && versions.TryGetValue(hash, out var plcs)
            ? plcs.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();

    /// <summary>
    /// The version that outnumbers every other one and is on at least half of the PLCs that have the object;
    /// empty when there is none.
    /// </summary>
    public string Majority(ObjectKind kind, string name)
    {
        if (!_objects.TryGetValue(Key(kind, name), out var versions) || versions.Count == 0) return "";
        var ordered = versions.OrderByDescending(v => v.Value.Count).ThenBy(v => v.Key, StringComparer.Ordinal).ToList();
        if (ordered.Count > 1 && ordered[0].Value.Count == ordered[1].Value.Count) return "";
        var present = versions.Values.SelectMany(p => p).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        return ordered[0].Value.Count * 2 >= present ? ordered[0].Key : "";
    }

    /// <summary>The PLCs of the family that have the object, whichever version.</summary>
    public int PlcsWith(ObjectKind kind, string name) =>
        _objects.TryGetValue(Key(kind, name), out var versions) ? versions.Values.SelectMany(p => p).Distinct(StringComparer.OrdinalIgnoreCase).Count() : 0;

    private static string Key(ObjectKind kind, string name) => kind + "|" + name;
}
