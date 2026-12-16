using System.Text.Json;
using SuperTia.Merge.Config;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Tests;

/// <summary>
/// A plan made from a warm cache must be the plan made directly, line for line: the window makes a new plan
/// for every tick of the user from what an earlier plan prepared.
/// </summary>
public class PlanCacheTests
{
    private const string PlanId = "20261126-100000";
    private const string Source = "PLF-01A-PLC";

    private static FamilyConfig Family() => new() { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN" } };

    /// <summary>
    /// A source with a protected DB, a changed FC, a new FC in a group, a UDT, a DB and other tags; three
    /// targets with each their own oddity: a later change, an object that is not compiled, a block only it has.
    /// </summary>
    private static string Rich(string dir)
    {
        var root = SnapshotBuilder.Build(dir,
            PlcSpec.Create(Source, "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_c.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
                (ObjectKind.Block, "COMM_LOGGING_CHR", "FC_NEW", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_SAME", "stl_a.xml"),
                (ObjectKind.Block, "", "FB_TIM", "scl_b.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", "db_b.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_b.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_b.xml")),
            PlcSpec.Create("PLF-02A-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_a.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_SAME", "stl_a.xml"),
                (ObjectKind.Block, "", "FC_TARGET_ONLY", "stl_a.xml"),
                (ObjectKind.Block, "", "FB_TIM", "scl_a.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", "db_a.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml")),
            PlcSpec.Create("PLF-02B-PLC", "platform",
                (ObjectKind.Block, "", "DB_LIJN", "db_b.xml"),
                (ObjectKind.Block, "", "FC_TEST", "stl_b.xml"),
                (ObjectKind.Block, "", "FC_SAME", "stl_a.xml"),
                (ObjectKind.Block, "", "FB_TIM", "scl_a.xml"),
                (ObjectKind.Block, "", "FC_NOT_COMPILED", "stl_a.xml"),
                (ObjectKind.Block, "", "DB_SETTINGS", "db_a.xml"),
                (ObjectKind.Type, "", "UDT_TEST", "udt_a.xml"),
                (ObjectKind.TagTable, "", "Default tag table", "tags_a.xml")));
        SnapshotBuilder.SetNumber(root, Source, "FC_NEW", 11);
        SnapshotBuilder.SetModified(root, Source, "FC_TEST", "2026-11-02 09:45:09");
        SnapshotBuilder.SetModified(root, "PLF-02A-PLC", "FC_TEST", "2026-11-03 08:59:11");
        // On 02B a block is not compiled, and its UDT cannot be exported either: a problem for the plan.
        SnapshotBuilder.SetStatus(root, "PLF-02B-PLC", "FC_NOT_COMPILED", ExportStatus.Inconsistent, "not compiled (inconsistent)");
        SnapshotBuilder.SetStatus(root, "PLF-02B-PLC", "UDT_TEST", ExportStatus.Unsupported, "know-how protected (unsupported)");
        return root;
    }

    private static string Json(SyncPlan plan) => JsonSerializer.Serialize(plan.Targets);

    [Fact]
    public void A_plan_from_a_warm_cache_is_the_plan_made_directly_whatever_the_filter()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Rich(dir.Path));
        var targets = snapshot.Plcs.Where(p => p.Plc != Source).ToList();
        var everything = PlanBuilder.Build(snapshot, Source, targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId);
        var names = everything.Targets.SelectMany(t => t.Operations.Select(o => o.Name).Concat(t.NotInScope))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        Assert.True(names.Count >= 8, "the fixture should have enough objects to filter: " + names.Count);

        var filters = new List<IReadOnlyList<string>> { Array.Empty<string>(), new[] { "FC_*" }, new[] { "DB_*", "START" }, new[] { "UDT_TEST" } };
        // Every set of ticked objects: for each object "in" or "out".
        for (var mask = 0; mask < (1 << names.Count) && names.Count <= 12; mask++)
            filters.Add(names.Where((n, i) => (mask & (1 << i)) != 0).ToList());

        var cache = new PlanCache();
        // Warm the cache with other plans for the same source: everything, then one target with another filter.
        PlanBuilder.Build(snapshot, Source, targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", "x", null, cache);
        PlanBuilder.Build(snapshot, Source, targets.Take(1).ToList(), Family(), new[] { "FC_TEST" }, @"D:\Proj\Test.ap18", "x", null, cache);

        foreach (var only in filters)
        {
            var direct = PlanBuilder.Build(snapshot, Source, targets, Family(), only, @"D:\Proj\Test.ap18", PlanId);
            var cached = PlanBuilder.Build(snapshot, Source, targets, Family(), only, @"D:\Proj\Test.ap18", PlanId, null, cache);
            Assert.True(Json(direct) == Json(cached), "another plan from the cache than directly, filter: " + string.Join(",", only)
                + "\ndirect:\n" + Json(direct) + "\ncached:\n" + Json(cached));
        }
    }

    [Fact]
    public void The_filter_still_decides_what_the_plan_does_with_a_cache()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Rich(dir.Path));
        var targets = snapshot.Plcs.Where(p => p.Plc != Source).ToList();
        var cache = new PlanCache();

        var complete = PlanBuilder.Build(snapshot, Source, targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, null, cache);
        var partial = PlanBuilder.Build(snapshot, Source, targets, Family(), new[] { "FC_TEST" }, @"D:\Proj\Test.ap18", PlanId, null, cache);

        // 02A: everything it can get; 02B: it has problems, which are solved for the UDT when that is left out.
        Assert.Contains(complete.Targets[0].Operations, o => o.Name == "UDT_TEST");
        Assert.Contains(complete.Targets[1].Problems, p => p.ObjectName == "UDT_TEST");
        var target = partial.Targets[0];
        Assert.Equal(new[] { "FC_TEST" }, target.Operations.Select(o => o.Name));
        Assert.Contains("DB_SETTINGS", target.NotInScope);
        Assert.Contains(target.Warnings, w => w.Kind == PlanWarningKind.DependencyNotInPlan && w.RelatedName == "FB_TIM");
        Assert.DoesNotContain(partial.Targets[1].Problems, p => p.ObjectName == "UDT_TEST");
        Assert.Equal(new[] { "FC_*" }, PlanBuilder.Build(snapshot, Source, targets, Family(), new[] { "FC_*" }, @"D:\Proj\Test.ap18", PlanId).Only);
    }

    [Fact]
    public void A_cache_belongs_to_one_source_and_family()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Rich(dir.Path));
        var cache = new PlanCache();
        var targets = snapshot.Plcs.Where(p => p.Plc != Source).ToList();
        PlanBuilder.Build(snapshot, Source, targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, null, cache);

        // Another source with the same cache.
        var fromOther = snapshot.Plcs.Where(p => p.Plc != "PLF-02A-PLC").ToList();
        var cached = PlanBuilder.Build(snapshot, "PLF-02A-PLC", fromOther, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, null, cache);
        var direct = PlanBuilder.Build(snapshot, "PLF-02A-PLC", fromOther, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId);
        Assert.Equal(Json(direct), Json(cached));
        Assert.Equal("PLF-02A-PLC", cached.SourcePlc);

        // The same source, a family that protects another object.
        var stricter = new FamilyConfig { Name = "platform", PlcNamePattern = "^PLF", Protected = { "DB_LIJN", "DB_SETTINGS" } };
        var protectedToo = PlanBuilder.Build(snapshot, Source, targets, stricter, Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, null, cache);
        Assert.Equal(Json(PlanBuilder.Build(snapshot, Source, targets, stricter, Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId)), Json(protectedToo));
        Assert.Contains(protectedToo.Targets[0].Protected, p => p.Name == "DB_SETTINGS");
        Assert.DoesNotContain(protectedToo.Targets[0].Operations, o => o.Name == "DB_SETTINGS");
    }

    [Fact]
    public void A_cache_reuses_what_it_prepared_for_the_same_targets()
    {
        using var dir = new TempDir();
        var snapshot = Snapshot.Load(Rich(dir.Path));
        var targets = snapshot.Plcs.Where(p => p.Plc != Source).ToList();
        var cache = new PlanCache();
        PlanBuilder.Build(snapshot, Source, targets, Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, null, cache);

        // The prepared planners are reused: a second plan asks for the diff of no target again.
        var again = PlanBuilder.Build(snapshot, Source, targets, Family(), new[] { "FC_TEST" }, @"D:\Proj\Test.ap18", PlanId, null, cache);
        var third = PlanBuilder.Build(snapshot, Source, Enumerable.Reverse(targets).ToList(), Family(), Array.Empty<string>(), @"D:\Proj\Test.ap18", PlanId, null, cache);

        Assert.Equal(new[] { "PLF-02A-PLC", "PLF-02B-PLC" }, again.Targets.Select(t => t.Plc));
        Assert.Equal(new[] { "PLF-02B-PLC", "PLF-02A-PLC" }, third.Targets.Select(t => t.Plc));
        Assert.Equal(again.Targets[0].Fingerprint, third.Targets[1].Fingerprint);
    }
}
