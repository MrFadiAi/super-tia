using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Window;

namespace SuperTia.Merge.Tests;

/// <summary>The window keeps the state folder within bounds: the newest readings stay, and what a plan needs.</summary>
public class SnapshotPruningTests
{
    private static string Snapshots(string state) => Path.Combine(state, "snapshots");

    /// <summary>A folder that holds a snapshot, or only looks like one.</summary>
    private static void SnapshotFolder(string root, string name, bool real = true)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(folder, "objects"));
        if (real) File.WriteAllText(Path.Combine(folder, Snapshot.InfoFileName), "{}");
    }

    [Fact]
    public void The_newest_readings_stay_and_the_older_ones_of_tiamerge_go()
    {
        var state = Path.Combine(Path.GetTempPath(), "tiamerge-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var root = Snapshots(state);
            Directory.CreateDirectory(root);
            for (var day = 20; day <= 26; day++) SnapshotFolder(root, "202611" + day + "-080000");

            var removable = SnapshotPruning.Removable(state);

            Assert.Equal(new[] { "20261120-080000", "20261121-080000" }, removable.Select(Path.GetFileName).OrderBy(name => name));
            Assert.Empty(SnapshotPruning.Removable(state, keep: 10));
            Assert.Equal(new[] { "20261120-080000", "20261121-080000" }, SnapshotPruning.Prune(state).OrderBy(name => name));
            Assert.Equal(new[] { "20261122-080000", "20261123-080000", "20261124-080000", "20261125-080000", "20261126-080000" },
                Directory.GetDirectories(root).Select(Path.GetFileName));
        }
        finally { Directory.Delete(state, true); }
    }

    [Fact]
    public void What_a_plan_was_made_from_stays_and_what_is_not_tiamerges_is_not_touched()
    {
        var state = Path.Combine(Path.GetTempPath(), "tiamerge-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var root = Snapshots(state);
            Directory.CreateDirectory(root);
            for (var day = 20; day <= 26; day++) SnapshotFolder(root, "202611" + day + "-080000");
            // With milliseconds, as the window names them.
            SnapshotFolder(root, "20261126-090101-123");
            // A baseline somebody keeps on purpose, and a folder that only looks like a snapshot.
            SnapshotFolder(root, "s1");
            SnapshotFolder(root, "20261119-080000", real: false);
            SnapshotFolder(root, "s7", real: false);
            File.WriteAllText(Path.Combine(root, "notes.txt"), "not a folder");
            // A plan made from the oldest reading, and a plan file that is not a plan.
            var plan = new SyncPlan
            {
                PlanId = "20261120-080001", SourcePlc = "PLF-01A-PLC", ProjectPath = @"D:\Proj\Test.ap18",
                SnapshotDir = Path.Combine(root, "20261120-080000"), SourceFingerprint = new string('a', 64)
            };
            plan.Targets.Add(new PlanTarget { Plc = "PLF-02A-PLC", Fingerprint = new string('b', 64) });
            new PlanStore(state).Save(plan, null);
            File.WriteAllText(Path.Combine(state, "plans", "broken.json"), "{ not a plan");

            var removed = SnapshotPruning.Prune(state);

            // Newest five: the one with milliseconds, and 26 down to 23. The oldest is needed by the plan; so 22 and 21 go.
            Assert.Equal(new[] { "20261121-080000", "20261122-080000" }, removed.OrderBy(name => name));
            Assert.True(Directory.Exists(Path.Combine(root, "20261120-080000")));
            Assert.True(Directory.Exists(Path.Combine(root, "s1")));
            Assert.True(Directory.Exists(Path.Combine(root, "20261119-080000")));
            Assert.True(Directory.Exists(Path.Combine(root, "s7")));
            Assert.True(File.Exists(Path.Combine(root, "notes.txt")));
        }
        finally { Directory.Delete(state, true); }
    }

    [Fact]
    public void Without_snapshots_or_plans_nothing_is_removed()
    {
        var state = Path.Combine(Path.GetTempPath(), "tiamerge-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Empty(SnapshotPruning.Removable(state));
            Assert.Empty(SnapshotPruning.Prune(state));
        }
        finally { try { Directory.Delete(state, true); } catch (DirectoryNotFoundException) { } }
    }
}
