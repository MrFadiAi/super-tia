using System.Text.RegularExpressions;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Window;

/// <summary>
/// Keeps the state folder within bounds. Every reading leaves a snapshot (about 14 MB for 24 PLCs), and the window
/// reads each time it is used. The newest few are kept, and every snapshot a plan was made from (a sync imports
/// the objects from it, and an undo may still need it); the other snapshots TiaMerge named are removed.
/// The command line never removes a snapshot: there `diff --snapshot` is a way of working.
/// </summary>
public static class SnapshotPruning
{
    /// <summary>How many readings are kept.</summary>
    public const int Keep = 5;

    private static readonly Regex NamedByTiaMerge = new(@"^\d{8}-\d{6}(-\d+)?$", RegexOptions.Compiled);

    /// <summary>
    /// The snapshots that may be removed. Only folders directly under state\snapshots that TiaMerge named (a time)
    /// and that hold a snapshot; the newest "keep" of them stay, and those a plan under state\plans was made from.
    /// </summary>
    public static IReadOnlyList<string> Removable(string stateDir, int keep = Keep)
    {
        var root = Path.Combine(Path.GetFullPath(stateDir), "snapshots");
        if (!Directory.Exists(root)) return Array.Empty<string>();
        var mine = new List<string>();
        foreach (var folder in Directory.GetDirectories(root))
        {
            if (!NamedByTiaMerge.IsMatch(Path.GetFileName(folder))) continue;
            if (!File.Exists(Path.Combine(folder, Snapshot.InfoFileName))) continue;
            mine.Add(folder);
        }
        var referenced = Referenced(stateDir);
        return mine.OrderByDescending(folder => Path.GetFileName(folder), StringComparer.Ordinal)
            .Skip(Math.Max(0, keep))
            .Where(folder => !referenced.Contains(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
            .ToList();
    }

    /// <summary>Removes what <see cref="Removable"/> names; returns the names of the folders that are gone.</summary>
    public static IReadOnlyList<string> Prune(string stateDir, int keep = Keep)
    {
        var removed = new List<string>();
        foreach (var folder in Removable(stateDir, keep))
        {
            try
            {
                Directory.Delete(folder, true);
                removed.Add(Path.GetFileName(folder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // In use, or not allowed: it stays. The next reading tries again.
            }
        }
        return removed;
    }

    /// <summary>The snapshot folders the plans under state\plans were made from. A plan that cannot be read names nothing.</summary>
    private static HashSet<string> Referenced(string stateDir)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var plans = Path.Combine(Path.GetFullPath(stateDir), "plans");
        if (!Directory.Exists(plans)) return result;
        foreach (var file in Directory.GetFiles(plans, "*.json"))
        {
            try
            {
                var folder = PlanFile.Read(file).SnapshotDir;
                if (folder.Length > 0) result.Add(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                // Not a plan, or not readable: it cannot be known whether it needs a snapshot.
            }
        }
        return result;
    }
}
