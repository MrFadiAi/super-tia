namespace SuperTia.Merge.Config;

/// <summary>
/// The settings files of projects: where the window writes the file of a project it sets up, and how it finds that
/// file again. The settings of the first project are tiamerge.json; a project set up in the window gets
/// tiamerge-&lt;project&gt;.json next to it and a state folder of its own (design of 1 December 2026, rule 3.5).
/// </summary>
public static class SettingsFiles
{
    public const string DefaultName = "tiamerge.json";
    private const string ProjectPrefix = "tiamerge-";

    /// <summary>The part of a file name that stands for a project: "PACKER" for "PACKER.ap18". Characters a file name cannot hold become "_".</summary>
    public static string PartOf(string? projectFileName)
    {
        var part = Path.GetFileNameWithoutExtension(projectFileName ?? "");
        var invalid = Path.GetInvalidFileNameChars();
        var text = new string(part.Select(c => c != '_' && invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return text.Length > 0 ? text : "project";
    }

    /// <summary>tiamerge-PACKER.json in the folder.</summary>
    public static string ForProject(string folder, string? projectFileName) =>
        Path.Combine(folder, ProjectPrefix + PartOf(projectFileName) + ".json");

    /// <summary>The state folder of a project, next to its settings file: state-PACKER.</summary>
    public static string StateFolderOf(string? projectFileName) => "state-" + PartOf(projectFileName);

    /// <summary>The settings files of a folder: tiamerge.json first, then tiamerge-*.json by name.</summary>
    public static IReadOnlyList<string> InFolder(string? folder)
    {
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return Array.Empty<string>();
            var result = new List<string>();
            var standard = Path.Combine(folder, DefaultName);
            if (File.Exists(standard)) result.Add(standard);
            result.AddRange(Directory.GetFiles(folder, ProjectPrefix + "*.json")
                .Where(file => file.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => Path.GetFileName(file), StringComparer.OrdinalIgnoreCase));
            return result;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>
    /// The first settings file in the folders (each as <see cref="InFolder"/> gives them) whose project has the
    /// given project file name; null when there is none. A file that cannot be used as settings is skipped.
    /// </summary>
    public static string? FindFor(string? projectFileName, IEnumerable<string?> folders)
    {
        var wanted = Path.GetFileName(projectFileName ?? "");
        if (wanted.Length == 0) return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            string full;
            try { full = Path.GetFullPath(folder ?? ""); }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException) { continue; }
            if (!seen.Add(full)) continue;
            // The file with exactly the name of the project comes first: a copy somebody made by hand ("... - Copy")
            // sorts before it by name and says the same project inside.
            var exact = Path.GetFullPath(ForProject(full, wanted));
            foreach (var file in InFolder(full).OrderBy(file => string.Equals(file, exact, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                TiaMergeConfig config;
                try { config = TiaMergeConfig.Load(file); }
                catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException) { continue; }
                if (string.Equals(Path.GetFileName(config.ProjectPath ?? ""), wanted, StringComparison.OrdinalIgnoreCase)) return file;
            }
        }
        return null;
    }
}
