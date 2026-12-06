using System.Text.RegularExpressions;

namespace SuperTia.Merge.Hmi;

/// <summary>Where the readings of the HMIs lie: state\hmi-readings\<time>\hmi.json. The five newest are kept.</summary>
public static class HmiReadingStore
{
    /// <summary>How many readings are kept.</summary>
    public const int Keep = 5;

    private static readonly Regex NamedByTiaMerge = new(@"^\d{8}-\d{6}(-\d+)?$", RegexOptions.Compiled);

    public static string Root(string stateDir) => Path.Combine(Path.GetFullPath(stateDir), "hmi-readings");

    /// <summary>A new folder for a reading, named after the time now.</summary>
    public static string NewFolder(string stateDir)
    {
        var root = Root(stateDir);
        Directory.CreateDirectory(root);
        string folder;
        do { folder = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")); } while (Directory.Exists(folder));
        return folder;
    }

    /// <summary>The newest reading of the state folder, with its folder; null when there is none.</summary>
    public static HmiReading? Newest(string stateDir)
    {
        var root = Root(stateDir);
        if (!Directory.Exists(root)) return null;
        foreach (var folder in Directory.GetDirectories(root).OrderBy(folder => Path.GetFileName(folder), StringComparer.Ordinal).Reverse())
        {
            if (!NamedByTiaMerge.IsMatch(Path.GetFileName(folder))) continue;
            try
            {
                var reading = HmiReading.Load(folder);
                reading.Dir = folder;
                return reading;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                // Not a complete reading: the next one may be.
            }
        }
        return null;
    }

    /// <summary>The readings that may be removed: every reading but the newest "keep".</summary>
    public static IReadOnlyList<string> Removable(string stateDir, int keep = Keep)
    {
        var root = Root(stateDir);
        if (!Directory.Exists(root)) return Array.Empty<string>();
        return Directory.GetDirectories(root)
            .Where(folder => NamedByTiaMerge.IsMatch(Path.GetFileName(folder)) && File.Exists(Path.Combine(folder, HmiReading.FileName)))
            .OrderByDescending(folder => Path.GetFileName(folder), StringComparer.Ordinal)
            .Skip(Math.Max(0, keep)).ToList();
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
}
